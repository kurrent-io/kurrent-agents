import json

from kurrent_agent_schema import (
    AssistantToolCallsGenerated,
    ToolCallInfo,
    ToolResultAmended,
    ToolResultReceived,
    from_json,
    to_json,
)


def test_native_and_shell_reads_have_the_same_target_without_vendor_extensions():
    payload = {
        "tool_calls": [
            {
                "call_id": identifier, "tool_name": name, "tool_kind": "read",
                "arguments": {key: value},
                "invocation": {"via": via, **extra},
                "operations": [{"tool_kind": "read", "file_read": {"path": "a.cs"}}],
            }
            for identifier, name, key, value, via, extra in [
                ("1", "Read", "file_path", "a.cs", "native", {}),
                ("2", "read", "filePath", "a.cs", "native", {}),
                ("3", "Bash", "command", "cat a.cs", "shell",
                 {"inputs": [{"role": "command", "argument_pointer": "/command"}]}),
                ("4", "exec_command", "cmd", "cat a.cs", "shell",
                 {"inputs": [{"role": "command", "argument_pointer": "/cmd"}]}),
            ]
        ]
    }
    event = from_json(AssistantToolCallsGenerated, json.dumps(payload))
    assert json.loads(to_json(event)) == payload
    assert all(c.operations == event.tool_calls[0].operations for c in event.tool_calls)
    assert all(c.operations[0].WhichOneof("target") == "file_read" for c in event.tool_calls)


def test_unknown_call_and_legacy_kind_survive_without_synthesising_an_operation():
    for body in [{"tool_name": "x"}, {"tool_name": "x", "tool_kind": "other"},
                 {"tool_name": "Bash", "tool_kind": "execute", "arguments": {"command": "cat a.cs"}}]:
        call = from_json(ToolCallInfo, json.dumps(body))
        assert not call.operations
        assert not call.HasField("invocation")
        assert json.loads(to_json(call)) == body


def test_applied_changes_preserve_unknown_and_explicitly_empty():
    result = from_json(ToolResultReceived, '{"call_id":"c","outcome":"denied","details":{"duration_ms":0}}')
    assert not result.details.HasField("applied_changes")
    amendment = from_json(ToolResultAmended, '{"target_event_id":"e","details":{"applied_changes":{},"exit_code":0}}')
    assert amendment.details.HasField("applied_changes")
    assert json.loads(to_json(amendment))["details"] == {"applied_changes": {}, "exit_code": 0}


def test_pipeline_has_ordered_targets_under_one_call():
    call = from_json(ToolCallInfo, """{
        "call_id":"c","tool_name":"Bash","tool_kind":"execute","arguments":{"command":"cat a.cs | tee copy"},
        "invocation":{"via":"shell","inputs":[{"role":"command","argument_pointer":"/command"}]},
        "operations":[{"tool_kind":"read","file_read":{"path":"a.cs"}},
                      {"tool_kind":"edit","file_change":{"op":"write","path":"copy"}}]
    }""")
    recorded = from_json(ToolCallInfo, to_json(call))
    assert recorded.tool_kind == "execute"
    assert [op.tool_kind for op in recorded.operations] == ["read", "edit"]
    assert recorded.operations[0].file_read.path == "a.cs"
    assert recorded.operations[1].file_change.path == "copy"
    assert recorded.operations[1].file_change.op == "write"


def test_repeated_kinds_keep_each_occurrence_and_its_input():
    payload = {
        "call_id": "e", "tool_name": "edit", "tool_kind": "edit",
        "invocation": {"inputs": [
            {"role": "before", "argument_pointer": "/edits/0/old", "operation_index": 0},
            {"role": "after", "argument_pointer": "/edits/1/new", "operation_index": 1},
        ]},
        "arguments": {"edits": [{"old": "one"}, {"new": "two"}]},
        "operations": [
            {"tool_kind": "edit", "file_change": {"op": "edit", "path": "a.cs"}},
            {"tool_kind": "edit", "file_change": {"op": "edit", "path": "b.cs"}},
        ],
    }
    assert json.loads(to_json(from_json(ToolCallInfo, json.dumps(payload)))) == payload

    result = from_json(ToolResultReceived, """{
        "call_id":"e","outcome":"failed",
        "details":{"applied_changes":{"items":[{"op":"edit","path":"a.cs"}]}}
    }""")
    assert json.loads(to_json(result))["details"]["applied_changes"]["items"] == [
        {"op": "edit", "path": "a.cs"}
    ]


def test_target_variants_round_trip_without_extra_calls():
    operations = [
        {"tool_kind": "delete", "file_change": {"op": "delete", "path": "b.cs"}},
        {"tool_kind": "move", "file_change": {"op": "move", "path": "a.cs", "to": "src/a.cs"}},
        {"tool_kind": "search", "file_search": {"query": "public", "path": "src", "pattern": "*.cs"}},
        {"tool_kind": "search", "file_list": {"pattern": "*.cs"}},
        {"tool_kind": "search", "web_search_query": "Oslo"},
        {"tool_kind": "search", "tool_search_query": "calendar"},
        {"tool_kind": "fetch", "web_fetch_url": "https://example.org"},
        {"tool_kind": "other", "skill_name": "review"},
        {"tool_kind": "switch_mode", "target_mode": "plan"},
        {"tool_kind": "think"},
    ]
    for op in operations:
        call = {"call_id": "c", "tool_name": "example", "tool_kind": op["tool_kind"], "operations": [op]}
        assert json.loads(to_json(from_json(ToolCallInfo, json.dumps(call)))) == call


def test_mcp_endpoint_and_vendor_data_belong_to_one_call():
    payload = {"tool_calls": [
        {"call_id": "a", "tool_name": "unmapped"},
        {"call_id": "b", "tool_name": "docs_search", "tool_kind": "search",
         "invocation": {"via": "mcp", "mcp": {"server": "docs", "tool": "search"}},
         "operations": [{"tool_kind": "search", "web_search_query": "tool kinds"}],
         "extensions": {"example": {"native_id": "v-1"}}},
    ]}
    event = from_json(AssistantToolCallsGenerated, json.dumps(payload))
    assert json.loads(to_json(event)) == payload


def test_nested_invocation_keeps_the_parent_slot_and_distinct_requests():
    payload = {
        "invocation": {"via": "native", "parent_call": {"call_event_id": "script", "call_index": 0}},
        "operations": [
            {"tool_kind": "other", "agent": {"action": "message", "agent_ids": ["child"]}},
            {"tool_kind": "other", "plan_update": {"action": "update", "task_id": "task"}},
            {"tool_kind": "other", "user_question": {"question_count": 2}},
            {"tool_kind": "read", "media_path": "view.png"},
        ],
    }
    call = from_json(ToolCallInfo, json.dumps(payload))
    assert json.loads(to_json(call)) == payload
    assert [op.WhichOneof("target") for op in call.operations] == [
        "agent", "plan_update", "user_question", "media_path",
    ]
