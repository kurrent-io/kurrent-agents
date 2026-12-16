import hashlib
import json

import pytest

from kurrent_agent_schema import (
    ArtifactVersionCreated,
    agent_artifact_stream,
    agent_artifact_stream_by_id,
    from_json,
    to_json,
)

ARTIFACT = "eb1a6d01674e49ccb3720bf8af561399"


def version(**fields):
    event = ArtifactVersionCreated(version=0, **fields)
    event.created_at.FromJsonString("2026-12-16T00:00:00Z")
    return event


def test_address_survives_rename_and_keeps_legacy_keys():
    assert agent_artifact_stream_by_id("EB1A6D01-674E-49CC-B372-0BF8AF561399") == "AgentArtifact-" + ARTIFACT
    assert agent_artifact_stream_by_id(ARTIFACT) == "AgentArtifact-" + ARTIFACT
    assert agent_artifact_stream("app-user", "a.txt") == "AgentArtifact-app-user-a.txt"
    with pytest.raises(ValueError):
        agent_artifact_stream_by_id("app-user-a.txt")


def test_empty_inline_payload_is_present():
    event = version(inline_bytes=b"", size_bytes=0, sha256=hashlib.sha256(b"").hexdigest())
    assert from_json(ArtifactVersionCreated, to_json(event)) == event


@pytest.mark.parametrize("fields", [
    {}, {"canonical_uri": "  "}, {"inline_bytes": b"", "canonical_uri": "s3://bucket/object"},
    {"inline_bytes": b"abc", "size_bytes": 2}, {"inline_bytes": b"abc", "sha256": "0" * 64},
    {"canonical_uri": "s3://bucket/object", "sha256": "xyz"}, {"inline_bytes": b"", "artifact_id": "file"},
])
def test_invalid_writes_are_rejected(fields):
    with pytest.raises(ValueError):
        to_json(version(**fields))


def test_legacy_dual_source_remains_readable():
    raw = {"version": 0, "inline_bytes": "YQ==", "canonical_uri": "kurrentdb+stream://AgentArtifact-s-a/0"}
    event = from_json(ArtifactVersionCreated, json.dumps(raw))
    assert event.inline_bytes == b"a"
    assert event.canonical_uri == raw["canonical_uri"]
