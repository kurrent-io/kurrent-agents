using Kurrent.Agent.Schema.Events;
using Xunit;

namespace Kurrent.Agent.Schema.Tests;

public class SessionHistoryTests {
    [Fact]
    public void Legacy_decisions_have_no_implied_responder_or_call() {
        var request = SchemaJsonOptions.FromJson<InterruptIssued>("""{"request_id":"r1","kind":"permission"}""");
        var answer = SchemaJsonOptions.FromJson<InterruptResolved>("""{"request_id":"r1","outcome":"allow"}""");

        Assert.False(request.HasCallId);
        Assert.False(request.HasCallIndex);
        Assert.False(answer.HasResponderId);
        Assert.False(answer.HasDecisionSource);
        Assert.Null(answer.UpdatedArguments);
        Assert.DoesNotContain("responder_id", SchemaJsonOptions.ToJson(answer));
    }

    [Fact]
    public void Questions_and_answers_retain_selection_order_and_free_text() {
        var request = SchemaJsonOptions.FromJson<InterruptIssued>("""
            {"request_id":"r2","kind":"input","agent_id":"child",
             "questions":[
               {"id":"q","prompt":"Where?","multi_select":true,
                "options":[{"id":"a","label":"Here"},{"id":"b","label":"There"}]},
               {"id":"why","prompt":"Why?"}]}
            """);
        var decision = SchemaJsonOptions.FromJson<InterruptResolved>("""
            {"request_id":"r2","outcome":"answered","agent_id":"child","decision_source":"local_user",
             "answers":[{"question_id":"q","option_ids":["b","a"]},{"question_id":"why","text":"Both"}]}
            """);

        var question = SchemaJsonOptions.FromJson<InterruptIssued>(SchemaJsonOptions.ToJson(request)).Questions[0];
        var response = SchemaJsonOptions.FromJson<InterruptResolved>(SchemaJsonOptions.ToJson(decision));
        Assert.True(question.MultiSelect);
        Assert.Equal(question.Id, response.Answers[0].QuestionId);
        Assert.Equal(new[] { "b", "a" }, response.Answers[0].OptionIds);
        Assert.Equal("Both", response.Answers[1].Text);
        Assert.Equal("child", response.AgentId);
        Assert.False(response.HasResponderId);
    }

    [Fact]
    public void Legacy_results_have_no_implied_outcome() {
        var result = SchemaJsonOptions.FromJson<ToolResultReceived>("""{"call_id":"c","result":"done"}""");
        Assert.False(result.HasOutcome);
        Assert.False(result.HasOrigin);
    }

    [Fact]
    public void Edit_and_approve_survives_without_runtime_or_vendor_data() {
        var issued = SchemaJsonOptions.FromJson<InterruptIssued>("""
            {"request_id":"r3","kind":"permission","call_id":"c7","tool_name":"build",
             "call_event_id":"e1","call_index":0,"proposed_arguments":{"publish":true}}
            """);
        var resolved = SchemaJsonOptions.FromJson<InterruptResolved>("""
            {"request_id":"r3","outcome":"allow_once","responder_id":"org/user-17",
             "decision_source":"remote_user","updated_arguments":{}}
            """);
        var request = SchemaJsonOptions.FromJson<InterruptIssued>(SchemaJsonOptions.ToJson(issued));
        var decision = SchemaJsonOptions.FromJson<InterruptResolved>(SchemaJsonOptions.ToJson(resolved));
        Assert.Equal(request.RequestId, decision.RequestId);
        Assert.NotEqual(request.CallId, decision.RequestId);
        Assert.True(request.HasCallIndex);
        Assert.Equal(0u, request.CallIndex);
        Assert.True(request.ProposedArguments.Fields["publish"].BoolValue);
        Assert.Empty(decision.UpdatedArguments.Fields);
        Assert.Equal("org/user-17", decision.ResponderId);
    }

    [Fact]
    public void Usage_anchor_can_be_an_echo() {
        var charge = new UsageApplied {
            AnchorEventId = "a",
            Usage = new TokenUsage { TotalTokens = 1710 },
            Targets = {
                new UsageAttributionTarget { EventId = "a", IsEcho = true },
                new UsageAttributionTarget { EventId = "b", IsEcho = false }
            }
        };

        var recorded = SchemaJsonOptions.FromJson<UsageApplied>(SchemaJsonOptions.ToJson(charge));
        Assert.Equal(1710L, recorded.Usage.TotalTokens);
        Assert.Equal(recorded.AnchorEventId, recorded.Targets[0].EventId);
        Assert.True(recorded.Targets[0].IsEcho);
        Assert.True(recorded.Targets[1].HasIsEcho);
        Assert.False(recorded.Targets[1].IsEcho);
    }
}
