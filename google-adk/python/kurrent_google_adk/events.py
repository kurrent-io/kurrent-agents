"""ADK-specific event types and re-exports of the shared canonical schema.

Five event types live here because they describe ADK-specific session
mechanics (agent handoff, rewind boundary, event-range compaction,
session-scoped state delta, tool credential persistence) and are not
canonical across frameworks. The remaining canonical types are re-exported
from ``kurrent_agent_schema`` so internal callers have a single
import path.
"""

from __future__ import annotations

import json
import math
from datetime import UTC, datetime
from typing import Any

from google.protobuf.json_format import MessageToDict
from google.protobuf.message import Message
from google.protobuf.struct_pb2 import Struct
from google.protobuf.timestamp_pb2 import Timestamp
from kurrent_agent_schema import (
    AgentConfig,
    ArtifactVersionCreated,
    AssistantTextGenerated,
    AssistantThinkingGenerated,
    AssistantToolCallsGenerated,
    EvalRunCompleted,
    EvalRunStarted,
    FactRetained,
    InterruptIssued,
    InterruptResolved,
    SessionContinuedAs,
    SessionEnded,
    SessionStarted,
    SubagentCompleted,
    SubagentStarted,
    ToolCallInfo,
    ToolResultReceived,
    TurnScored,
    UserMessageReceived,
)
from pydantic import BaseModel, ConfigDict, Field

ADK_EXTENSION_KEY: str = "adk"
"""Slug used in ``extensions.<slug>`` for ADK-specific fields. Per
SCHEMA_v2 §5.3 each integration owns one slug; this is ours."""


# --- ADK-specific event types (registered in _serialization alongside canonical) ---


class _EventBase(BaseModel):
    model_config = ConfigDict(extra="ignore", frozen=True, populate_by_name=True)
    extensions: dict[str, dict[str, Any]] | None = None


CanonicalEvent = Message | _EventBase


def _check_json(value: Any) -> bool:
    """Validate a JSON tree and report whether any number has integer type."""
    has_integer = type(value) is int
    if type(value) is dict:
        for key, item in value.items():
            if not isinstance(key, str):
                raise ValueError("ADK JSON keys must be strings")
            has_integer |= _check_json(item)
    elif type(value) is list:
        for item in value:
            has_integer |= _check_json(item)
    elif type(value) is float and not math.isfinite(value):
        raise ValueError("ADK JSON numbers must be finite")
    elif value is not None and type(value) not in (str, int, float, bool):
        raise ValueError("ADK state and metadata require JSON values")
    return has_integer


def _map_state(fields: dict[str, Any], *, encode: bool) -> dict[str, Any]:
    # Protobuf Struct converts every number to double, including integer IDs.
    out = fields.copy()
    if isinstance(out.get("actions"), dict):
        out["actions"] = out["actions"].copy()
    for obj, keys in (
        (out, ("custom_metadata", "source_metadata")),
        (out.get("actions", {}), ("state_delta", "agent_state", "artifact_delta")),
    ):
        if not isinstance(obj, dict):
            raise ValueError("Invalid ADK actions")
        for key in keys:
            encoded = key + "_json"
            if key in obj and encoded in obj:
                raise ValueError("Ambiguous ADK state representation")
            if encode and key in obj:
                value = obj.pop(key)
                if not isinstance(value, dict):
                    raise ValueError("Expected an ADK JSON object")
                _check_json(value)
                obj[encoded] = json.dumps(value, allow_nan=False, separators=(",", ":"))
            elif not encode and encoded in obj:
                raw = obj.pop(encoded)
                if not isinstance(raw, str) or not isinstance(value := json.loads(raw), dict):
                    raise ValueError("Invalid ADK JSON object")
                _check_json(value)
                obj[key] = value
    return out


def proto_extensions(fields: dict[str, Any]) -> dict[str, Struct]:
    value = Struct()
    value.update(_map_state(fields, encode=True))
    return {ADK_EXTENSION_KEY: value}


def adk_extensions(event: CanonicalEvent) -> dict[str, Any]:
    value = (getattr(event, "extensions", None) or {}).get(ADK_EXTENSION_KEY)
    return _map_state(MessageToDict(value), encode=False) if isinstance(value, Struct) else value or {}


EXACT_MAP_KEY = "_adk_exact_map"


def retain_map(message: Message, field: str, value: dict[str, Any]) -> None:
    # Private to the in-memory conversion. Only the original object is written to the stream.
    if _check_json(value):
        message.extensions[EXACT_MAP_KEY][field] = json.dumps(value, allow_nan=False)
        message.ClearField(field)


def exact_map(message: Message, field: str) -> dict[str, Any] | None:
    retained = message.extensions.get(EXACT_MAP_KEY)
    if retained is not None and field in retained:
        return json.loads(retained[field])
    return MessageToDict(getattr(message, field)) if message.HasField(field) else None


def event_timestamp(value: datetime | Timestamp) -> float:
    if isinstance(value, Timestamp):
        value = value.ToDatetime(tzinfo=UTC)
    return value.timestamp()


class AgentTransferred(_EventBase):
    """LLM-driven handoff within an ADK agent tree."""

    from_agent: str | None = None
    to_agent: str
    timestamp: datetime


class Rewind(_EventBase):
    """ADK rewind boundary; readers folding state must special-case."""

    rewind_before_invocation_id: str
    state_delta: dict[str, Any] = Field(default_factory=dict)
    timestamp: datetime


class Compaction(_EventBase):
    """Inline summary of an event range produced by ADK event compaction."""

    start_timestamp: datetime
    end_timestamp: datetime
    compacted_content: dict[str, Any]
    timestamp: datetime


class StateDelta(_EventBase):
    """Session-scoped state change (non-app, non-user keys)."""

    delta: dict[str, Any] = Field(default_factory=dict)
    invocation_id: str | None = None
    timestamp: datetime


class CredentialSaved(_EventBase):
    """ADK-specific event recording a tool OAuth credential.

    The ``credential`` field is a base64-encoded, cipher-self-describing
    wire blob. Format and AAD binding are defined in
    ``docs/superpowers/specs/2026-04-27-adk-credential-service-design.md``.
    """

    credential_key: str
    credential: str
    timestamp: datetime


__all__ = [  # noqa: RUF022
    "ADK_EXTENSION_KEY",
    # ADK-specific
    "AgentTransferred",
    "Rewind",
    "Compaction",
    "StateDelta",
    "CredentialSaved",
    # Re-exported canonical types
    "_EventBase",
    "AgentConfig",
    "ArtifactVersionCreated",
    "AssistantTextGenerated",
    "AssistantThinkingGenerated",
    "AssistantToolCallsGenerated",
    "EvalRunCompleted",
    "EvalRunStarted",
    "FactRetained",
    "InterruptIssued",
    "InterruptResolved",
    "SessionContinuedAs",
    "SessionEnded",
    "SessionStarted",
    "SubagentCompleted",
    "SubagentStarted",
    "ToolCallInfo",
    "ToolResultReceived",
    "TurnScored",
    "UserMessageReceived",
]
