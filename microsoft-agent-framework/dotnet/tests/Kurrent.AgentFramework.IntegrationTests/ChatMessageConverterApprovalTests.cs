using System.Text.Json;
using Kurrent.Agent.Schema.Events;
using Kurrent.AgentFramework.ChatHistory;
using Kurrent.AgentFramework.Serialization;
using Microsoft.Extensions.AI;

namespace Kurrent.AgentFramework.IntegrationTests;

public class ChatMessageConverterApprovalTests {
    static readonly DateTimeOffset Ts = new(2026, 4, 29, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task Scoped_approval_preserves_the_proposal_and_an_explicit_empty_edit() {
        var child = new InterruptIssued {
            AgentId = "child", RequestId = "r", CallId = "c", Kind = "approval", ToolName = "send",
            ProposedArguments = new() { Fields = { ["to"] = Google.Protobuf.WellKnownTypes.Value.ForString("original") } }
        };
        child.Extensions["afw"] = Google.Protobuf.WellKnownTypes.Struct.Parser.ParseJson(
            """{"interrupt":{"proposed_call":{"id":"c","name":"send","arguments":{"to":"conflicting"}}}}""");
        var root = new InterruptIssued { RequestId = "r", Kind = "approval", ToolName = "other" };
        var reply = new InterruptResolved { RequestId = "r", AgentId = "child", Outcome = "allow_once", UpdatedArguments = new() };
        var index = new[] { child, root }.ToDictionary(x => (x.AgentId, x.RequestId));

        var answer = ChatMessageConverter.MergeScoped([reply], index)!.Contents.OfType<ToolApprovalResponseContent>().Single();
        var request = ChatMessageConverter.MergeScoped([child], index)!.Contents.OfType<ToolApprovalRequestContent>().Single();
        var other = ChatMessageConverter.MergeScoped([root], index)!.Contents.OfType<ToolApprovalRequestContent>().Single();
        await Assert.That(request.RequestId).IsNotEqualTo(other.RequestId);
        await Assert.That(answer.RequestId).IsEqualTo(request.RequestId);
        await Assert.That(request.AdditionalProperties!["agent_id"]).IsEqualTo("child");
        await Assert.That(answer.AdditionalProperties!["proposal_conflict"] is true).IsTrue();
        var call = (FunctionCallContent)answer.ToolCall;
        await Assert.That(answer.Approved).IsTrue();
        await Assert.That(call.CallId).IsEqualTo("c");
        await Assert.That(call.Name).IsEqualTo("send");
        await Assert.That(call.Arguments).IsNotNull();
        await Assert.That(call.Arguments!.Count).IsEqualTo(0);
        var saved = ChatMessageConverter.ToEvents(new ChatMessage(ChatRole.User, [answer]), 1, Ts).OfType<InterruptResolved>().Single();
        await Assert.That(saved.UpdatedArguments).IsNotNull();
        var replay = ChatMessageConverter.MergeScoped([saved], index)!.Contents.OfType<ToolApprovalResponseContent>().Single();
        await Assert.That(((FunctionCallContent)replay.ToolCall).Arguments!.Count).IsEqualTo(0);
        await Assert.That(((FunctionCallContent)request.ToolCall).Arguments!["to"]?.ToString()).IsEqualTo("original");
    }

    [Test]
    public async Task Scoped_pair_survives_a_new_response_and_a_carrier_message() {
        var child = new InterruptIssued { AgentId = "child", RequestId = "r", CallId = "c", Kind = "approval", ToolName = "send", MessageId = "m" };
        var index = new[] { child }.ToDictionary(x => (x.AgentId, x.RequestId));
        var carrier = new AssistantTextGenerated { Content = "please confirm", MessageId = "m" };
        var root = new InterruptIssued { RequestId = "r", Kind = "approval", MessageId = "m" };
        await Assert.That(KurrentDBChatHistoryProvider.GroupMessages([carrier, child, root]).Count).IsEqualTo(3);
        var group = KurrentDBChatHistoryProvider.GroupMessages([carrier, child]).Single();
        var message = ChatMessageConverter.MergeScoped(group, index)!;
        var request = message.Contents.OfType<ToolApprovalRequestContent>().Single();
        await Assert.That(message.Text).IsEqualTo("please confirm");
        var reply = new ToolApprovalResponseContent(request.RequestId, true, request.ToolCall);
        var saved = ChatMessageConverter.ToEvents(new ChatMessage(ChatRole.User, [reply]), 1, Ts).OfType<InterruptResolved>().Single();
        await Assert.That(saved.AgentId).IsEqualTo("child");
        await Assert.That(saved.RequestId).IsEqualTo("r");
        var replay = ChatMessageConverter.MergeScoped([saved], index)!.Contents.OfType<ToolApprovalResponseContent>().Single();
        await Assert.That(replay.RequestId).IsEqualTo(request.RequestId);
        var savedRequest = ChatMessageConverter.ToEvents(message, 0, Ts).OfType<InterruptIssued>().Single();
        await Assert.That(savedRequest.AgentId).IsEqualTo("child");
        await Assert.That(savedRequest.RequestId).IsEqualTo("r");
    }

    [Test]
    public async Task Approved_edits_do_not_conflict_with_matching_proposals() {
        var request = new InterruptIssued {
            RequestId = "r", ToolName = "send", Kind = "approval", CallId = "c",
            ProposedArguments = Google.Protobuf.WellKnownTypes.Struct.Parser.ParseJson("""{"to":"original"}""")
        };
        request.Extensions["afw"] = Google.Protobuf.WellKnownTypes.Struct.Parser.ParseJson(
            """{"interrupt":{"proposed_call":{"id":"c","name":"send","arguments":{"to":"original"}}}}""");
        var reply = new InterruptResolved {
            RequestId = "r", Outcome = "allow",
            UpdatedArguments = Google.Protobuf.WellKnownTypes.Struct.Parser.ParseJson("""{"to":"edited"}""")
        };
        var index = new Dictionary<string, InterruptIssued> { ["r"] = request };
        var answer = ChatMessageConverter.MergeIntoChatMessage([reply], index)!.Contents.OfType<ToolApprovalResponseContent>().Single();
        await Assert.That(answer.AdditionalProperties!.ContainsKey("proposal_conflict")).IsFalse();
        await Assert.That(((FunctionCallContent)answer.ToolCall).Arguments!["to"]?.ToString()).IsEqualTo("edited");
        var saved = ChatMessageConverter.ToEvents(new ChatMessage(ChatRole.User, [answer]), 1, Ts).OfType<InterruptResolved>().Single();
        var replay = ChatMessageConverter.MergeIntoChatMessage([saved], index)!.Contents.OfType<ToolApprovalResponseContent>().Single();
        await Assert.That(((FunctionCallContent)replay.ToolCall).Arguments!["to"]?.ToString()).IsEqualTo("edited");
        await Assert.That(request.ProposedArguments.Fields["to"].StringValue).IsEqualTo("original");
    }

    [Test]
    [Arguments("unchanged")]
    [Arguments("edit")]
    [Arguments("clear")]
    public async Task Saving_an_inherited_approval_preserves_subsequent_edits(string change) {
        var request = new InterruptIssued {
            RequestId = "r", Kind = "approval", ToolName = "send", CallId = "c",
            ProposedArguments = Google.Protobuf.WellKnownTypes.Struct.Parser.ParseJson("""{"to":"team","options":{"notify":true}}""")
        };
        var index = new Dictionary<string, InterruptIssued> { ["r"] = request };
        var reply = new InterruptResolved { RequestId = "r", Outcome = "allow" };
        var inherited = ChatMessageConverter.MergeIntoChatMessage([reply], index)!;
        var response = inherited.Contents.OfType<ToolApprovalResponseContent>().Single();
        var args = ((FunctionCallContent)response.ToolCall).Arguments!;
        if (change == "clear") args.Clear();
        if (change == "edit") ((IDictionary<string, object?>)args["options"]!)["notify"] = 1;
        var expected = JsonSerializer.SerializeToElement(args);

        var saved = ChatMessageConverter.ToEvents(inherited, 1, Ts).OfType<InterruptResolved>().Single();
        await Assert.That(saved.UpdatedArguments is not null).IsEqualTo(change != "unchanged");

        var replay = ChatMessageConverter.MergeIntoChatMessage([saved], index)!.Contents.OfType<ToolApprovalResponseContent>().Single();
        var actual = ((FunctionCallContent)replay.ToolCall).Arguments;
        await Assert.That(JsonElement.DeepEquals(expected, JsonSerializer.SerializeToElement(actual))).IsTrue();
        await Assert.That(request.ProposedArguments.Fields["options"].StructValue.Fields["notify"].BoolValue).IsTrue();
    }

    [Test]
    public async Task BuildApprovalPrompt_SimpleArgs_RendersArgpacked() {
        var fc = new FunctionCallContent(
            "call-1",
            "send_email",
            new Dictionary<string, object?> { ["to"] = "alice@x.com", ["subject"] = "hi" }
        );

        var prompt = ChatMessageConverter.BuildApprovalPrompt(fc);

        await Assert.That(prompt).IsEqualTo("Approve calling send_email(to=\"alice@x.com\", subject=\"hi\")?");
    }

    [Test]
    public async Task BuildApprovalPrompt_NoArgs_OmitsParentheses() {
        var fc = new FunctionCallContent("call-1", "ping", arguments: null);

        var prompt = ChatMessageConverter.BuildApprovalPrompt(fc);

        await Assert.That(prompt).IsEqualTo("Approve calling ping?");
    }

    [Test]
    public async Task BuildApprovalPrompt_LongArgs_TruncatesWithEllipsis() {
        var bigValue = new string('x', 500);

        var fc = new FunctionCallContent(
            "call-1",
            "huge",
            new Dictionary<string, object?> { ["payload"] = bigValue }
        );

        var prompt = ChatMessageConverter.BuildApprovalPrompt(fc);

        await Assert.That(prompt.Length).IsEqualTo(ChatMessageConverter.ApprovalPromptMaxLength);
        await Assert.That(prompt.EndsWith("…)?")).IsTrue();
        await Assert.That(prompt.StartsWith("Approve calling huge(payload=\"")).IsTrue();
    }

    [Test]
    public async Task BuildApprovalPrompt_NameLongerThanCap_HardCapsFallback() {
        var name = new string('n', 250);
        var fc   = new FunctionCallContent("call-1", name, arguments: null);

        var prompt = ChatMessageConverter.BuildApprovalPrompt(fc);

        await Assert.That(prompt.Length).IsEqualTo(ChatMessageConverter.ApprovalPromptMaxLength);
        await Assert.That(prompt.StartsWith("Approve calling n")).IsTrue();
    }

    [Test]
    public async Task BuildAfwInterruptExtension_CallIdEqualsPairId_OmitsPairId() {
        var fc = new FunctionCallContent(
            "call-1",
            "ping",
            new Dictionary<string, object?> { ["x"] = 1 }
        );

        var ext = ChatMessageConverter.BuildAfwInterruptExtension(fc, approvalPairId: "call-1");

        var interrupt = ext.Fields["interrupt"].StructValue;
        await Assert.That(interrupt.Fields.ContainsKey("approval_pair_id")).IsFalse();

        var proposed = interrupt.Fields["proposed_call"].StructValue;
        await Assert.That(proposed.Fields["id"].StringValue).IsEqualTo("call-1");
        await Assert.That(proposed.Fields["name"].StringValue).IsEqualTo("ping");
        await Assert.That(proposed.Fields["arguments"].StructValue.Fields["x"].NumberValue).IsEqualTo(1);
    }

    [Test]
    public async Task BuildAfwInterruptExtension_DifferingPairId_IncludesPairId() {
        var fc = new FunctionCallContent("call-1", "ping", arguments: null);

        var ext = ChatMessageConverter.BuildAfwInterruptExtension(fc, approvalPairId: "approval-pair-9");

        var interrupt = ext.Fields["interrupt"].StructValue;
        await Assert.That(interrupt.Fields["approval_pair_id"].StringValue).IsEqualTo("approval-pair-9");

        var proposed = interrupt.Fields["proposed_call"].StructValue;
        await Assert.That(proposed.Fields["id"].StringValue).IsEqualTo("call-1");
        await Assert.That(proposed.Fields["name"].StringValue).IsEqualTo("ping");
        await Assert.That(proposed.Fields["arguments"].StructValue.Fields.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ToEvents_AssistantTextAndApproval_EmitsTextAndInterrupt() {
        var fc = new FunctionCallContent(
            "call-1",
            "send_email",
            new Dictionary<string, object?> { ["to"] = "alice" }
        );

        var msg = new ChatMessage(
            ChatRole.Assistant,
            [
                new TextContent("Drafting an email — needs your approval."),
                new ToolApprovalRequestContent(requestId: "call-1", toolCall: fc),
            ]
        ) { MessageId = "asst-msg-1" };

        var events = ChatMessageConverter.ToEvents(msg, messageIndex: 0, timestamp: Ts).ToList();

        await Assert.That(events.Count).IsEqualTo(2);

        var text = await Assert.That(events[0]).IsTypeOf<AssistantTextGenerated>();
        await Assert.That(text!.Content).IsEqualTo("Drafting an email — needs your approval.");
        await Assert.That(text.MessageId).IsEqualTo("asst-msg-1");

        var ii = await Assert.That(events[1]).IsTypeOf<InterruptIssued>();
        await Assert.That(ii!.RequestId).IsEqualTo("call-1");
        await Assert.That(ii.Kind).IsEqualTo("approval");
        await Assert.That(ii.ToolName).IsEqualTo("send_email");
        await Assert.That(ii.MessageId).IsEqualTo("asst-msg-1");
        await Assert.That(ii.Prompt.StartsWith("Approve calling send_email(")).IsTrue();

        await Assert.That(
                ii.Extensions["afw"]
                    .Fields["interrupt"]
                    .StructValue
                    .Fields["proposed_call"]
                    .StructValue.Fields["name"].StringValue
            )
            .IsEqualTo("send_email");
    }

    [Test]
    public async Task ToEvents_AssistantApprovalOnly_EmitsMarkerAndInterrupt() {
        var fc = new FunctionCallContent("call-1", "ping", arguments: null);

        var msg = new ChatMessage(
            ChatRole.Assistant,
            [
                new ToolApprovalRequestContent(requestId: "call-1", toolCall: fc),
            ]
        ) { MessageId = "asst-msg-2" };

        var events = ChatMessageConverter.ToEvents(msg, messageIndex: 0, timestamp: Ts).ToList();

        await Assert.That(events.Count).IsEqualTo(2);
        var marker = await Assert.That(events[0]).IsTypeOf<AssistantTextGenerated>();
        await Assert.That(marker!.HasContent).IsFalse();
        await Assert.That(marker.MessageId).IsEqualTo("asst-msg-2");
        await Assert.That(events[1]).IsTypeOf<InterruptIssued>();
    }

    [Test]
    public async Task ToEvents_AssistantMixedToolsAndApprovals_BothEmitted() {
        var fc = new FunctionCallContent("call-1", "lookup", arguments: null);

        var approval = new ToolApprovalRequestContent(
            requestId: "call-2",
            toolCall: new FunctionCallContent("call-2", "delete", arguments: null)
        );

        var msg = new ChatMessage(
            ChatRole.Assistant,
            [
                new TextContent("Looking up; will need approval to delete."),
                fc,
                approval,
            ]
        ) { MessageId = "asst-msg-3" };

        var events = ChatMessageConverter.ToEvents(msg, messageIndex: 0, timestamp: Ts).ToList();

        await Assert.That(events.Count).IsEqualTo(2);
        var tools = await Assert.That(events[0]).IsTypeOf<AssistantToolCallsGenerated>();
        await Assert.That(tools!.ToolCalls.Count).IsEqualTo(1);
        await Assert.That(tools.ToolCalls[0].CallId).IsEqualTo("call-1");

        var ii = await Assert.That(events[1]).IsTypeOf<InterruptIssued>();
        await Assert.That(ii!.RequestId).IsEqualTo("call-2");
    }

    [Test]
    public async Task ToEvents_ApprovalPairIdDifferent_StashedInExtensions() {
        var fc = new FunctionCallContent("call-1", "ping", arguments: null);

        var msg = new ChatMessage(
            ChatRole.Assistant,
            [
                new ToolApprovalRequestContent(requestId: "approval-pair-9", toolCall: fc),
            ]
        ) { MessageId = "asst-msg-4" };

        var events = ChatMessageConverter.ToEvents(msg, messageIndex: 0, timestamp: Ts).ToList();

        var ii        = (InterruptIssued)events.Last();
        var interrupt = ii.Extensions["afw"].Fields["interrupt"].StructValue;
        await Assert.That(interrupt.Fields["approval_pair_id"].StringValue).IsEqualTo("approval-pair-9");
    }

    [Test]
    public async Task ToEvents_UserApprovalResponse_EmitsMarkerAndResolved() {
        var fc = new FunctionCallContent(
            "call-1",
            "send_email",
            new Dictionary<string, object?> { ["to"] = "alice" }
        );

        var response = new ToolApprovalResponseContent(requestId: "call-1", approved: true, toolCall: fc) {
            Reason = "Looks good.",
        };
        var msg = new ChatMessage(ChatRole.User, [response]) { MessageId = "user-msg-1" };

        var events = ChatMessageConverter.ToEvents(msg, messageIndex: 1, timestamp: Ts).ToList();

        await Assert.That(events.Count).IsEqualTo(2);
        var marker = await Assert.That(events[0]).IsTypeOf<UserMessageReceived>();
        await Assert.That(marker!.HasContent).IsFalse();
        var ir = await Assert.That(events[1]).IsTypeOf<InterruptResolved>();
        await Assert.That(ir!.RequestId).IsEqualTo("call-1");
        await Assert.That(ir.Outcome).IsEqualTo("allow");
        await Assert.That(ir.Response).IsEqualTo("Looks good.");
        await Assert.That(ir.UpdatedArguments.Fields["to"].StringValue).IsEqualTo("alice");
        await Assert.That(ir.MessageId).IsEqualTo("user-msg-1");

        await Assert.That(
                ir.Extensions["afw"]
                    .Fields["interrupt"]
                    .StructValue
                    .Fields["proposed_call"]
                    .StructValue.Fields["name"].StringValue
            )
            .IsEqualTo("send_email");
    }

    [Test]
    public async Task ToEvents_UserApprovalResponseDenied_EmitsDenyOutcome() {
        var fc       = new FunctionCallContent("call-1", "send_email", arguments: null);
        var response = new ToolApprovalResponseContent(requestId: "call-1", approved: false, toolCall: fc);
        var msg      = new ChatMessage(ChatRole.User, [response]);

        var events = ChatMessageConverter.ToEvents(msg, messageIndex: 0, timestamp: Ts).ToList();

        var ir = (InterruptResolved)events.Last();
        await Assert.That(ir.Outcome).IsEqualTo("deny");
        await Assert.That(ir.HasResponse).IsFalse();
    }

    [Test]
    public async Task ToEvents_UserApprovalResponseWithText_EmitsBothEvents() {
        var fc       = new FunctionCallContent("call-1", "ping", arguments: null);
        var response = new ToolApprovalResponseContent(requestId: "call-1", approved: true, toolCall: fc);

        var msg = new ChatMessage(
            ChatRole.User,
            [
                new TextContent("OK go ahead."),
                response,
            ]
        ) { MessageId = "user-msg-2" };

        var events = ChatMessageConverter.ToEvents(msg, messageIndex: 0, timestamp: Ts).ToList();

        await Assert.That(events.Count).IsEqualTo(2);
        await Assert.That(events[0]).IsTypeOf<UserMessageReceived>();
        await Assert.That(events[1]).IsTypeOf<InterruptResolved>();
    }

    [Test]
    public async Task MergeIntoChatMessage_AssistantTextAndInterrupt_RebuildsContents() {
        var fc = new FunctionCallContent(
            "call-1",
            "send_email",
            new Dictionary<string, object?> { ["to"] = "alice" }
        );

        var original = new ChatMessage(
            ChatRole.Assistant,
            [
                new TextContent("Drafting…"),
                new ToolApprovalRequestContent(requestId: "call-1", toolCall: fc),
            ]
        ) { MessageId = "asst-msg-1" };

        var events = ChatMessageConverter.ToEvents(original, messageIndex: 0, timestamp: Ts).ToList();
        var issued = events.OfType<InterruptIssued>().ToDictionary(e => e.RequestId);

        var rebuilt = ChatMessageConverter.MergeIntoChatMessage(events, issued);

        await Assert.That(rebuilt).IsNotNull();
        await Assert.That(rebuilt!.Role).IsEqualTo(ChatRole.Assistant);
        await Assert.That(rebuilt.MessageId).IsEqualTo("asst-msg-1");
        await Assert.That(rebuilt.Contents.OfType<TextContent>().Single().Text).IsEqualTo("Drafting…");
        var fa = rebuilt.Contents.OfType<ToolApprovalRequestContent>().Single();
        await Assert.That(fa.RequestId).IsEqualTo("call-1");
        var rebuiltFc = (FunctionCallContent)fa.ToolCall;
        await Assert.That(rebuiltFc.CallId).IsEqualTo("call-1");
        await Assert.That(rebuiltFc.Name).IsEqualTo("send_email");
        await Assert.That(rebuiltFc.Arguments!["to"]?.ToString()).IsEqualTo("alice");
    }

    [Test]
    public async Task MergeIntoChatMessage_UserResponse_RebuildsContentsViaCrossEventLookup() {
        var fc = new FunctionCallContent(
            "call-1",
            "send_email",
            new Dictionary<string, object?> { ["to"] = "alice" }
        );

        var assistantMsg = new ChatMessage(
            ChatRole.Assistant,
            [
                new ToolApprovalRequestContent(requestId: "call-1", toolCall: fc),
            ]
        ) { MessageId = "asst-msg-1" };

        var userMsg = new ChatMessage(
            ChatRole.User,
            [
                new ToolApprovalResponseContent(requestId: "call-1", approved: true, toolCall: fc),
            ]
        ) { MessageId = "user-msg-2" };

        var assistantEvents = ChatMessageConverter.ToEvents(assistantMsg, 0, Ts).ToList();
        var userEvents      = ChatMessageConverter.ToEvents(userMsg, 1, Ts).ToList();
        var issued          = assistantEvents.OfType<InterruptIssued>().ToDictionary(e => e.RequestId);

        var rebuilt = ChatMessageConverter.MergeIntoChatMessage(userEvents, issued);

        await Assert.That(rebuilt).IsNotNull();
        await Assert.That(rebuilt!.Role).IsEqualTo(ChatRole.User);
        var resp = rebuilt.Contents.OfType<ToolApprovalResponseContent>().Single();
        await Assert.That(resp.Approved).IsTrue();
        var rebuiltFc = (FunctionCallContent)resp.ToolCall;
        await Assert.That(rebuiltFc.Name).IsEqualTo("send_email");
        await Assert.That(rebuiltFc.Arguments!["to"]?.ToString()).IsEqualTo("alice");
    }

    [Test]
    public async Task MergeIntoChatMessage_ResolvedWithoutIssued_FallsBackToOwnProposedCall() {
        var fc       = new FunctionCallContent("call-1", "send_email", arguments: null);
        var response = new ToolApprovalResponseContent(requestId: "call-1", approved: false, toolCall: fc);
        var userMsg  = new ChatMessage(ChatRole.User, [response]) { MessageId = "user-msg-2" };

        var userEvents = ChatMessageConverter.ToEvents(userMsg, 0, Ts).ToList();
        var emptyIndex = new Dictionary<string, InterruptIssued>();

        var rebuilt = ChatMessageConverter.MergeIntoChatMessage(userEvents, emptyIndex);

        await Assert.That(rebuilt).IsNotNull();
        var resp = rebuilt!.Contents.OfType<ToolApprovalResponseContent>().Single();
        await Assert.That(resp.Approved).IsFalse();
        var rebuiltFc = (FunctionCallContent)resp.ToolCall;
        await Assert.That(rebuiltFc.CallId).IsEqualTo("call-1");
        await Assert.That(rebuiltFc.Name).IsEqualTo("send_email");
    }
}
