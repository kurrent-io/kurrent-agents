"""Canonical session history should survive an extension-blind replay."""

import json

from kurrent_agent_schema import (
    EVENT_TYPE_BY_NAME,
    InterruptIssued,
    InterruptResolved,
    ToolResultReceived,
    TokenUsage,
    UsageApplied,
    UsageAttributionTarget,
    from_json,
    to_json,
)


def test_legacy_pair_preserves_missing_attribution_and_call_reference():
    request = from_json(InterruptIssued, '{"request_id":"r1","kind":"permission"}')
    decision = from_json(InterruptResolved, '{"request_id":"r1","outcome":"allow"}')

    assert not request.HasField("call_id")
    assert not request.HasField("call_index")
    assert not decision.HasField("responder_id")
    assert not decision.HasField("decision_source")
    assert not decision.HasField("updated_arguments")
    assert json.loads(to_json(decision)) == {"request_id": "r1", "outcome": "allow"}


def test_elicitation_round_trips_multiple_selections_and_free_text():
    request = from_json(InterruptIssued, """{
        "request_id":"r2","kind":"input","agent_id":"child",
        "questions":[
            {"id":"q","prompt":"Where?","multi_select":true,
             "options":[{"id":"a","label":"Here"},{"id":"b","label":"There"}]},
            {"id":"why","prompt":"Why?"}
        ]
    }""")
    decision = from_json(InterruptResolved, """{
        "request_id":"r2","outcome":"answered","agent_id":"child",
        "answers":[{"question_id":"q","option_ids":["b","a"]},{"question_id":"why","text":"Both"}],
        "decision_source":"local_user"
    }""")

    question = from_json(InterruptIssued, to_json(request)).questions[0]
    response = from_json(InterruptResolved, to_json(decision))
    assert question.multi_select
    assert response.answers[0].question_id == question.id
    assert list(response.answers[0].option_ids) == ["b", "a"]
    assert response.answers[1].text == "Both"
    assert response.agent_id == request.agent_id == "child"
    assert not response.HasField("responder_id")


def test_only_a_result_settles_a_call():
    assert EVENT_TYPE_BY_NAME["ToolProgressReported"] is not ToolResultReceived
    assert EVENT_TYPE_BY_NAME["ToolResultAmended"] is not ToolResultReceived
    result = from_json(ToolResultReceived, '{"call_id":"c","result":"done"}')
    assert not result.HasField("outcome")
    assert not result.HasField("origin")


def test_edit_and_approve_survives_without_runtime_or_vendor_data():
    issued = from_json(InterruptIssued, """{
        "request_id":"r3","kind":"permission","call_id":"c7","tool_name":"build",
        "call_event_id":"e1","call_index":0,"proposed_arguments":{"publish":true}
    }""")
    resolved = from_json(InterruptResolved, """{
        "request_id":"r3","outcome":"allow_once","responder_id":"org/user-17",
        "decision_source":"remote_user","updated_arguments":{}
    }""")
    request = json.loads(to_json(issued))
    decision = json.loads(to_json(resolved))
    assert request["request_id"] == decision["request_id"] != request["call_id"]
    assert request["call_index"] == 0
    assert request["proposed_arguments"] == {"publish": True}
    assert decision["updated_arguments"] == {}
    assert decision["responder_id"] == "org/user-17"


def test_usage_anchor_need_not_be_the_charged_target():
    charge = UsageApplied(
        anchor_event_id="a",
        usage=TokenUsage(total_tokens=1710),
        targets=[
            UsageAttributionTarget(event_id="a", is_echo=True),
            UsageAttributionTarget(event_id="b", is_echo=False),
        ],
    )
    data = json.loads(to_json(charge))
    assert data["usage"]["total_tokens"] == "1710"
    assert data["targets"][0] == {"event_id": data["anchor_event_id"], "is_echo": True}
    assert data["targets"][1] == {"event_id": "b", "is_echo": False}
