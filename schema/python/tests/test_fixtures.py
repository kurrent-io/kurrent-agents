"""Drift-detection tests for the Python canonical-types package.

For every fixture under ``schema/fixtures/events/``, parse the JSON via the
sanctioned helper, reserialise, and assert structural equality. The matching
.NET package runs an equivalent test against the same fixtures.
"""

from __future__ import annotations

import json
from pathlib import Path

import pytest

from kurrent_agent_schema import TokenUsage, from_json, to_json
from kurrent_agent_schema.registry import EVENT_TYPE_BY_NAME

FIXTURES_ROOT = Path(__file__).resolve().parents[2] / "fixtures"
EVENTS_DIR = FIXTURES_ROOT / "events"
METADATA_DIR = FIXTURES_ROOT / "metadata"


def _load(path: Path) -> dict:
    return json.loads(path.read_text())


def _normalise(obj):
    if isinstance(obj, dict):
        return {k: _normalise(obj[k]) for k in sorted(obj)}
    if isinstance(obj, list):
        return [_normalise(x) for x in obj]
    return obj


def _event_fixture_cases():
    if not EVENTS_DIR.exists():
        return []
    return sorted(EVENTS_DIR.glob("*.json"))


@pytest.mark.parametrize("fixture_path", _event_fixture_cases(), ids=lambda p: p.stem)
def test_event_fixture_round_trip(fixture_path: Path) -> None:
    event_name = fixture_path.stem
    cls = EVENT_TYPE_BY_NAME.get(event_name)
    assert cls is not None, f"No canonical model registered for '{event_name}'"

    original = _load(fixture_path)
    parsed = from_json(cls, fixture_path.read_text())
    serialised = json.loads(to_json(parsed))

    assert _normalise(serialised) == _normalise(original), (
        f"Round-trip drift for {event_name}: serialised form does not match fixture"
    )


def test_every_canonical_event_has_a_fixture() -> None:
    missing = [
        name for name in EVENT_TYPE_BY_NAME
        if not (EVENTS_DIR / f"{name}.json").exists()
    ]
    assert not missing, f"Missing fixtures for canonical events: {missing}"


def test_usage_metadata_round_trip() -> None:
    fixture_path = METADATA_DIR / "usage.json"
    original = _load(fixture_path)
    parsed = from_json(TokenUsage, fixture_path.read_text())
    serialised = json.loads(to_json(parsed))
    assert _normalise(serialised) == _normalise(original)


@pytest.mark.parametrize("path", sorted((FIXTURES_ROOT / "histories").glob("*.json")), ids=lambda p: p.stem)
def test_history_payloads(path: Path) -> None:
    events = [event for item in _load(path)["inputs"] for event in item["events"]]
    types = {event["id"]: event["type"] for event in events}
    assert events and len(types) == len(events)
    for event in events:
        payload = event["payload"]
        cls = EVENT_TYPE_BY_NAME[event["type"]]
        parsed = from_json(cls, json.dumps(payload))
        assert json.loads(to_json(parsed)) == payload, event["id"]
        if event["type"] == "ToolResultAmended":
            assert types[payload["target_event_id"]] == "ToolResultReceived"
        if event["type"] == "UsageApplied":
            targets = payload["targets"]
            assert payload["anchor_event_id"] in {t["event_id"] for t in targets}
            assert sum(not t["is_echo"] for t in targets) == 1
            assert all(types[t["event_id"]].startswith("Assistant") for t in targets)


def test_equal_counters_do_not_establish_response_identity():
    history = _load(FIXTURES_ROOT / "histories" / "claude-equal-counters.json")
    first, second = history["inputs"][:2]
    assert first["record"]["message"]["usage"] == second["record"]["message"]["usage"]
    ids = [item["record"]["uuid"] for item in (first, second)]
    charges = [e for item in (first, second) for e in item["events"] if e["type"] == "UsageApplied"]
    assert [event["payload"]["anchor_event_id"] for event in charges] == ids
    assert sum(int(event["payload"]["usage"]["total_tokens"]) for event in charges) == 40


def test_code_mode_and_direct_call_have_distinct_evidence():
    inputs = _load(FIXTURES_ROOT / "histories" / "codex-code-mode.json")["inputs"]
    events = [event for item in inputs for event in item["events"]]
    calls = [call for event in events for call in event["payload"].get("tool_calls", [])]
    assert [call["call_id"] for call in calls] == ["outer", "exec-inner", "cmd"]
    assert "parent_call" not in calls[1]["invocation"]
    assert calls[1]["invocation"]["mcp"]["server"] == inputs[1]["record"]["payload"]["item"]["server"]
    results = [event["payload"] for event in events if event["type"] == "ToolResultReceived"]
    assert sorted(result["call_id"] for result in results) == ["cmd", "exec-inner", "outer"]
    assert json.loads(results[0]["result"]) == inputs[1]["record"]["payload"]["item"]["result"]
    assert results[-1]["details"]["exit_code"] == inputs[4]["record"]["payload"]["item"]["exit_code"]
