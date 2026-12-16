using Kurrent.Agent.Schema.Events;
using Xunit;

namespace Kurrent.Agent.Schema.Tests;

public class ToolOperationTests {
    [Fact]
    public void Native_and_shell_calls_share_a_read_target_and_keep_the_actual_invocation() {
        var evt = SchemaJsonOptions.FromJson<AssistantToolCallsGenerated>("""
            {"tool_calls":[
              {"call_id":"1","tool_name":"Read","tool_kind":"read","arguments":{"file_path":"a.cs"},
               "invocation":{"via":"native"},"operations":[{"tool_kind":"read","file_read":{"path":"a.cs"}}]},
              {"call_id":"2","tool_name":"Bash","tool_kind":"read","arguments":{"command":"cat a.cs"},
               "operations":[{"tool_kind":"read","file_read":{"path":"a.cs"}}],
               "invocation":{"via":"shell",
                            "inputs":[{"role":"command","argument_pointer":"/command"}]}},
              {"call_id":"3","tool_name":"Bash","tool_kind":"execute","arguments":{"command":"cat a.cs | tee copy"},
               "operations":[{"tool_kind":"read","file_read":{"path":"a.cs"}},
                             {"tool_kind":"edit","file_change":{"op":"write","path":"copy"}}],
               "invocation":{"via":"shell","inputs":[{"role":"command","argument_pointer":"/command"}]}}
            ]}
            """);
        var calls = SchemaJsonOptions.FromJson<AssistantToolCallsGenerated>(SchemaJsonOptions.ToJson(evt)).ToolCalls;
        Assert.Equal("a.cs", calls[0].Operations.Single().FileRead.Path);
        Assert.Equal(calls[0].Operations.Single().FileRead, calls[1].Operations.Single().FileRead);
        Assert.Equal("shell", calls[1].Invocation.Via);
        Assert.Equal("/command", calls[1].Invocation.Inputs.Single().ArgumentPointer);
        Assert.Equal("cat a.cs", calls[1].Arguments.Fields["command"].StringValue);
        Assert.Equal("execute", calls[2].ToolKind);
        Assert.Equal(new[] { "read", "edit" }, calls[2].Operations.Select(op => op.ToolKind));
        Assert.Equal("a.cs", calls[2].Operations[0].FileRead.Path);
        Assert.Equal("copy", calls[2].Operations[1].FileChange.Path);
        Assert.Equal("write", calls[2].Operations[1].FileChange.Op);
    }

    [Fact]
    public void Legacy_calls_retain_their_recorded_classification() {
        var call = SchemaJsonOptions.FromJson<ToolCallInfo>("""{"tool_name":"Bash","tool_kind":"execute"}""");
        Assert.Null(call.Invocation);
        Assert.Empty(call.Operations);
        Assert.Equal("execute", call.ToolKind);
        Assert.DoesNotContain("operation", SchemaJsonOptions.ToJson(call));
    }

    [Fact]
    public void Unknown_changes_and_confirmed_no_changes_remain_distinct() {
        var result = SchemaJsonOptions.FromJson<ToolResultReceived>("""
            {"call_id":"c","outcome":"denied","details":{"duration_ms":0}}
            """);
        Assert.Null(result.Details.AppliedChanges);
        Assert.True(result.Details.HasDurationMs);
        var amendment = SchemaJsonOptions.FromJson<ToolResultAmended>("""
            {"target_event_id":"e","details":{"applied_changes":{},"exit_code":0}}
            """);
        var details = SchemaJsonOptions.FromJson<ToolResultAmended>(SchemaJsonOptions.ToJson(amendment)).Details;
        Assert.Empty(details.AppliedChanges.Items);
        Assert.True(details.HasExitCode);
        Assert.Equal(0, details.ExitCode);
    }

    [Fact]
    public void A_partial_failure_can_report_just_one_of_two_requested_writes() {
        var call = SchemaJsonOptions.FromJson<ToolCallInfo>("""
            {"call_id":"e","tool_name":"edit","tool_kind":"edit",
             "operations":[{"tool_kind":"edit","file_change":{"op":"write","path":"a"}},
                           {"tool_kind":"edit","file_change":{"op":"write","path":"b"}}]}
            """);
        var result = SchemaJsonOptions.FromJson<ToolResultReceived>("""
            {"call_id":"e","outcome":"failed","details":{"applied_changes":{"items":[{"op":"write","path":"a"}]}}}
            """);

        var requested = SchemaJsonOptions.FromJson<ToolCallInfo>(SchemaJsonOptions.ToJson(call));
        var observed = SchemaJsonOptions.FromJson<ToolResultReceived>(SchemaJsonOptions.ToJson(result));
        Assert.Equal(new[] { "a", "b" }, requested.Operations.Select(op => op.FileChange.Path));
        Assert.Equal("failed", observed.Outcome);
        Assert.Equal("a", Assert.Single(observed.Details.AppliedChanges.Items).Path);
    }

    [Fact]
    public void Nested_call_keeps_a_zero_parent_slot_and_separate_request_types() {
        var call = SchemaJsonOptions.FromJson<ToolCallInfo>("""
            {"invocation":{"via":"native","parent_call":{"call_event_id":"script","call_index":0}},
             "operations":[
               {"tool_kind":"other","agent":{"action":"message","agent_ids":["child"]}},
               {"tool_kind":"other","plan_update":{"action":"update","task_id":"task"}},
               {"tool_kind":"other","user_question":{"question_count":2}},
               {"tool_kind":"read","media_path":"view.png"}]}
            """);
        var copy = SchemaJsonOptions.FromJson<ToolCallInfo>(SchemaJsonOptions.ToJson(call));
        Assert.True(copy.Invocation.ParentCall.HasCallIndex);
        Assert.Equal(0u, copy.Invocation.ParentCall.CallIndex);
        Assert.Equal("child", copy.Operations[0].Agent.AgentIds.Single());
        Assert.Equal("task", copy.Operations[1].PlanUpdate.TaskId);
        Assert.Equal(2u, copy.Operations[2].UserQuestion.QuestionCount);
        Assert.Equal("view.png", copy.Operations[3].MediaPath);
    }
}
