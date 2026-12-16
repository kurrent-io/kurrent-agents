"""Sanctioned JSON entry point for canonical events.

Direct calls to ``google.protobuf.json_format`` are forbidden outside this
module. This is the only place the ``preserving_proto_field_name=True``
flag is set, so the snake_case wire format cannot be drifted by accident.
"""

from __future__ import annotations

import hashlib
import re
from typing import TypeVar

from google.protobuf import json_format
from google.protobuf.message import Message

from ._generated.kurrent.agent.v2.events_pb2 import ArtifactVersionCreated

T = TypeVar("T", bound=Message)


def to_json(message: Message) -> str:
    """Serialise a canonical event to its JSON wire form (snake_case keys)."""
    if isinstance(message, ArtifactVersionCreated):
        _validate_artifact(message)
    return json_format.MessageToJson(
        message,
        preserving_proto_field_name=True,
        always_print_fields_with_no_presence=False,
        sort_keys=False,
        indent=None,
    )


def from_json(message_type: type[T], src: str) -> T:
    """Parse a JSON string into the given canonical event message type."""
    msg = message_type()
    json_format.Parse(src, msg, ignore_unknown_fields=True)
    return msg


def _validate_artifact(event: ArtifactVersionCreated) -> None:
    if not event.HasField("version") or event.version < 0 or not event.HasField("created_at"):
        raise ValueError("An artifact needs a nonnegative version and created_at")
    if event.HasField("artifact_id") and not re.fullmatch(r"[0-9a-f]{32}", event.artifact_id):
        raise ValueError("Expected a compact lowercase artifact UUID")
    if event.HasField("inline_bytes") == event.HasField("canonical_uri"):
        raise ValueError("Supply exactly one of inline_bytes or canonical_uri")
    if event.HasField("canonical_uri") and not event.canonical_uri.strip():
        raise ValueError("An artifact reference cannot be blank")
    if event.HasField("sha256") and not re.fullmatch(r"[0-9a-f]{64}", event.sha256):
        raise ValueError("Expected a lowercase hexadecimal SHA-256 digest")
    if event.HasField("inline_bytes"):
        if event.HasField("size_bytes") and event.size_bytes != len(event.inline_bytes):
            raise ValueError("Artifact size differs from inline content")
        if event.HasField("sha256") and event.sha256 != hashlib.sha256(event.inline_bytes).hexdigest():
            raise ValueError("Artifact SHA-256 differs from inline content")
