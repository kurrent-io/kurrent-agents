"""Canonical-event ↔ KurrentDB wire serialization.

Thin adapter over the shared :mod:`kurrent_agent_schema` type registry. The
five event types specific to this integration (``AgentTransferred``,
``Rewind``, ``Compaction``, ``StateDelta``, ``CredentialSaved``) live in :mod:`.events` and are
registered locally alongside the canonical set.

``$schema_version`` is stamped on every serialised event's metadata per
``schema/SCHEMA_v2.md §9``. It is stamped last so a caller-supplied value in
``metadata={}`` cannot forge a different wire version.
"""

from __future__ import annotations

import json
import logging
import uuid
from typing import Any

from google.protobuf.json_format import ParseError
from google.protobuf.message import Message
from kurrent_agent_schema import (
    EVENT_TYPE_BY_NAME,
    EVENT_TYPE_NAMES,
    SCHEMA_VERSION,
    from_json,
    to_json,
)
from kurrentdbclient import NewEvent, RecordedEvent

from .events import (
    ADK_EXTENSION_KEY,
    EXACT_MAP_KEY,
    AgentTransferred,
    ArtifactVersionCreated,
    AssistantToolCallsGenerated,
    CanonicalEvent,
    Compaction,
    CredentialSaved,
    Rewind,
    StateDelta,
    UserMessageReceived,
    _check_json,
    _EventBase,
    adk_extensions,
    exact_map,
    proto_extensions,
    retain_map,
)

logger = logging.getLogger("kurrent_google_adk._serialization")

SCHEMA_VERSION_METADATA_KEY: str = "$schema_version"
"""Metadata key stamped on every event. See SCHEMA_v2 §9."""

_ADK_LOCAL_TYPES: dict[type[_EventBase], str] = {
    AgentTransferred: "AgentTransferred",
    Rewind: "Rewind",
    Compaction: "Compaction",
    StateDelta: "StateDelta",
    CredentialSaved: "CredentialSaved",
}

_TYPE_TO_NAME: dict[type[CanonicalEvent], str] = {
    **EVENT_TYPE_NAMES,
    **_ADK_LOCAL_TYPES,
}
_NAME_TO_TYPE: dict[str, type[CanonicalEvent]] = {
    **EVENT_TYPE_BY_NAME,
    **{name: cls for cls, name in _ADK_LOCAL_TYPES.items()},
}


def name_for(event: CanonicalEvent) -> str:
    """Return the wire event-type name for a canonical or ADK-specific event."""
    name = _TYPE_TO_NAME.get(type(event))
    if name is None:
        raise ValueError(f"Unknown event type: {type(event).__name__}")
    return name


def serialize(
    event: CanonicalEvent,
    *,
    event_id: uuid.UUID | None = None,
    metadata: dict[str, Any] | None = None,
) -> NewEvent:
    """Serialize a canonical or ADK-specific event into a ``NewEvent``.

    Caller-supplied metadata is preserved; ``$schema_version`` is always
    stamped last and wins over any caller-supplied value so the wire
    version stays authoritative.
    """
    if isinstance(event, _EventBase):
        for value in vars(event).values():
            if isinstance(value, dict):
                _check_json(value)
    data = (
        _canonical_json(event) if isinstance(event, Message)
        else event.model_dump_json(exclude_none=True, by_alias=True)
    ).encode("utf-8")
    effective: dict[str, Any] = dict(metadata) if metadata else {}
    effective[SCHEMA_VERSION_METADATA_KEY] = SCHEMA_VERSION
    metadata_bytes = json.dumps(effective, separators=(",", ":")).encode("utf-8")
    return NewEvent(
        id=event_id or uuid.uuid4(),
        type=name_for(event),
        data=data,
        metadata=metadata_bytes,
    )


def _object_fields(message: Message, payload: dict[str, Any]):
    if isinstance(message, ArtifactVersionCreated):
        yield message, payload, "custom_metadata"
    elif isinstance(message, AssistantToolCallsGenerated):
        items = payload.get("tool_calls", payload.get("toolCalls", [])) or []
        for call, item in zip(message.tool_calls, items, strict=True):
            yield call, item, "arguments"


def _canonical_json(event: Message) -> str:
    src = to_json(event)
    has_adk = ADK_EXTENSION_KEY in getattr(event, "extensions", {})
    if not has_adk and not isinstance(event, (AssistantToolCallsGenerated, ArtifactVersionCreated)):
        return src
    payload = json.loads(src)
    if has_adk:
        payload["extensions"][ADK_EXTENSION_KEY] = adk_extensions(event)
    for message, item, field in _object_fields(event, payload):
        extensions = item.get("extensions", {})
        if EXACT_MAP_KEY in extensions:
            item[field] = exact_map(message, field)
            del extensions[EXACT_MAP_KEY]
            if not extensions:
                del item["extensions"]
    return json.dumps(payload, allow_nan=False, separators=(",", ":"))


def _canonical_event(cls: type[Message], src: str) -> Message:
    message = from_json(cls, src)
    has_adk = ADK_EXTENSION_KEY in getattr(message, "extensions", {})
    if not has_adk and not isinstance(message, (AssistantToolCallsGenerated, ArtifactVersionCreated)):
        return message
    # Recover the original maps from JSON before using any Struct-converted numbers.
    payload = json.loads(src)
    if has_adk:
        fields = payload["extensions"][ADK_EXTENSION_KEY]
        if not isinstance(fields, dict):
            raise ValueError("Invalid ADK extension")
        message.extensions[ADK_EXTENSION_KEY].CopyFrom(proto_extensions(fields)[ADK_EXTENSION_KEY])
        adk_extensions(message)
    for target, item, field in _object_fields(message, payload):
        if EXACT_MAP_KEY in target.extensions:
            raise ValueError("Reserved ADK extension")
        if target.HasField(field):
            key = field if field in item else target.DESCRIPTOR.fields_by_name[field].json_name
            retain_map(target, field, item[key])
    return message


def deserialize(recorded: RecordedEvent) -> CanonicalEvent | None:
    """Deserialize a ``RecordedEvent`` into a known type, or ``None`` if the
    event type is unregistered *or* the payload cannot be parsed.

    Unknown event types are the reader's "skip" signal: framework-specific
    events from other integrations land here and callers pass them through.
    Parse failures on **known** types (corrupt JSON, schema drift, UTF-8
    errors) are also surfaced as ``None`` + a warning log so a single bad
    event in a long stream cannot crash ``get_session`` and break session
    resume.
    """
    cls = _NAME_TO_TYPE.get(recorded.type)
    if cls is None:
        return None
    try:
        if issubclass(cls, Message):
            src = recorded.data.decode("utf-8") if recorded.data else "{}"
            message = _canonical_event(cls, src)
            if isinstance(message, UserMessageReceived) and not message.HasField("timestamp"):
                raise ValueError("Missing user message timestamp")
            return message
        payload = json.loads(recorded.data) if recorded.data else {}
        return cls.model_validate(payload)
    except (ValueError, ParseError) as exc:
        # Parse errors can contain private event content.
        logger.warning(
            "Skipping unparseable event (type=%r, stream=%r, position=%r, error=%s)",
            recorded.type,
            recorded.stream_name,
            recorded.stream_position,
            type(exc).__name__,
        )
        return None


def read_metadata(recorded: RecordedEvent) -> dict[str, Any] | None:
    """Decode metadata JSON, or ``None`` when absent/empty."""
    if not recorded.metadata:
        return None
    try:
        return json.loads(recorded.metadata)
    except (json.JSONDecodeError, TypeError):
        return None
