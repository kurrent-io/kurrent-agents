using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Google.Protobuf.Collections;
using Google.Protobuf.WellKnownTypes;
using Kurrent.Agent.Schema.Events;
using Microsoft.Extensions.AI;

namespace Kurrent.AgentFramework.Serialization;

/// <summary>
/// Converts between Microsoft.Extensions.AI.ChatMessage and KurrentDB events.
/// Decomposes messages into rich typed events on write, reconstructs on read.
/// </summary>
public static class ChatMessageConverter {
    /// <summary>
    /// Decompose a ChatMessage into one or more typed domain events.
    /// </summary>
    public static IEnumerable<object> ToEvents(ChatMessage message, int messageIndex, DateTimeOffset timestamp) {
        if (message.Role == ChatRole.User) return ToUserEvents(message, messageIndex, timestamp);
        if (message.Role == ChatRole.Assistant) return ToAssistantEvents(message, messageIndex, timestamp);
        if (message.Role == ChatRole.Tool) return ToToolEvents(message, messageIndex, timestamp);

        return [];
    }

    static IEnumerable<object> ToUserEvents(ChatMessage message, int messageIndex, DateTimeOffset timestamp) {
        var msgId   = message.MessageId;
        var author  = message.AuthorName;
        var created = message.CreatedAt;
        var text    = message.Text;

        var responses = message.Contents.OfType<ToolApprovalResponseContent>().ToList();

        if (text is { Length: > 0 } || responses.Count > 0) {
            // Emit UserMessageReceived as the message_index carrier, even when text is empty
            // and only approval responses are present — InterruptResolved has no message_index
            // field, so we still need a chat-shaped event to anchor the index for stream
            // rehydration.
            var evt = new UserMessageReceived {
                MessageIndex = messageIndex,
                Timestamp    = Timestamp.FromDateTimeOffset(timestamp),
            };
            if (text is { Length: > 0 } t) evt.Content = t;
            if (msgId is not null) evt.MessageId       = msgId;
            if (author is not null) evt.AuthorName     = author;
            if (created is { } c) evt.CreatedAt        = Timestamp.FromDateTimeOffset(c);

            yield return evt;
        }

        foreach (var response in responses) {
            yield return BuildInterruptResolved(response, message, timestamp);
        }
    }

    static IEnumerable<object> ToAssistantEvents(ChatMessage message, int messageIndex, DateTimeOffset timestamp) {
        var msgId   = message.MessageId;
        var author  = message.AuthorName;
        var created = message.CreatedAt;
        var text    = message.Text;

        var functionCalls = message.Contents.OfType<FunctionCallContent>().ToList();
        var approvals     = message.Contents.OfType<ToolApprovalRequestContent>().ToList();

        if (functionCalls.Count > 0) {
            var evt = new AssistantToolCallsGenerated {
                MessageIndex = messageIndex,
                Timestamp    = Timestamp.FromDateTimeOffset(timestamp),
            };
            evt.ToolCalls.AddRange(functionCalls.Select(BuildToolCallInfo));
            if (text is { Length: > 0 }) evt.Content = text;
            if (msgId is not null) evt.MessageId     = msgId;
            if (author is not null) evt.AuthorName   = author;
            if (created is { } c) evt.CreatedAt      = Timestamp.FromDateTimeOffset(c);

            yield return evt;
        } else if (text is { Length: > 0 } || approvals.Count > 0) {
            // Emit AssistantTextGenerated as the message_index carrier, even when text is empty
            // and only approvals are present — InterruptIssued has no message_index field, so we
            // still need a chat-shaped event to anchor the index for stream rehydration.
            var evt = new AssistantTextGenerated {
                MessageIndex = messageIndex,
                Timestamp    = Timestamp.FromDateTimeOffset(timestamp),
            };
            if (text is { Length: > 0 }) evt.Content = text;
            if (msgId is not null) evt.MessageId     = msgId;
            if (author is not null) evt.AuthorName   = author;
            if (created is { } c) evt.CreatedAt      = Timestamp.FromDateTimeOffset(c);

            yield return evt;
        }

        foreach (var approval in approvals) {
            yield return BuildInterruptIssued(approval, message, timestamp);
        }
    }

    static IEnumerable<object> ToToolEvents(ChatMessage message, int messageIndex, DateTimeOffset timestamp) {
        var msgId   = message.MessageId;
        var author  = message.AuthorName;
        var created = message.CreatedAt;

        foreach (var result in message.Contents.OfType<FunctionResultContent>()) {
            var evt = new ToolResultReceived {
                CallId       = result.CallId ?? "",
                MessageIndex = messageIndex,
                Timestamp    = Timestamp.FromDateTimeOffset(timestamp),
            };
            if (result.Result?.ToString() is { } r) evt.Result = r;
            if (msgId is not null) evt.MessageId               = msgId;
            if (author is not null) evt.AuthorName             = author;
            if (created is { } c) evt.CreatedAt                = Timestamp.FromDateTimeOffset(c);

            yield return evt;
        }
    }

    static InterruptIssued BuildInterruptIssued(ToolApprovalRequestContent ta, ChatMessage carrier, DateTimeOffset ts) {
        // MAF's approval flow only fires for ApprovalRequiredAIFunction, which always
        // wraps a FunctionCallContent. If a future MAF version emits a different
        // ToolCallContent subtype here, fail loudly rather than silently emit a
        // schema-invalid event with an empty extensions.afw struct.
        var fc = (FunctionCallContent)ta.ToolCall;
        var identity = ApprovalIdentity(ta.RequestId, fc.CallId ?? "");

        var evt = new InterruptIssued {
            RequestId = identity.Request,
            Kind      = "approval",
            Prompt    = BuildApprovalPrompt(fc),
            Timestamp = Timestamp.FromDateTimeOffset(ts),
        };
        if (!string.IsNullOrEmpty(fc.Name)) evt.ToolName = fc.Name;
        if (carrier.MessageId is { } mid) evt.MessageId  = mid;
        if (identity.Agent.Length > 0) evt.AgentId = identity.Agent;
        evt.Extensions["afw"] = BuildAfwInterruptExtension(fc, identity.Pair, identity.Request);

        return evt;
    }

    static InterruptResolved BuildInterruptResolved(ToolApprovalResponseContent tr, ChatMessage carrier, DateTimeOffset ts) {
        // Hard cast: MAF's approval flow always wraps a FunctionCallContent here. See BuildInterruptIssued for rationale.
        var fc = (FunctionCallContent)tr.ToolCall;
        var identity = ApprovalIdentity(tr.RequestId, fc.CallId ?? "");

        var evt = new InterruptResolved {
            RequestId = identity.Request,
            Outcome   = tr.Approved ? "allow" : "deny",
            Timestamp = Timestamp.FromDateTimeOffset(ts),
        };
        if (carrier.MessageId is { } mid) evt.MessageId         = mid;
        if (!string.IsNullOrWhiteSpace(tr.Reason)) evt.Response = tr.Reason;
        if (tr.Approved && fc.Arguments is not null) {
            var current = JsonElementToStruct(JsonSerializer.SerializeToElement(fc.Arguments));
            if (tr.AdditionalProperties?.GetValueOrDefault("inherited_arguments_sha256") is not string baseline
                || ArgumentDigest(current) != baseline)
                evt.UpdatedArguments = current;
        }
        if (identity.Agent.Length > 0) evt.AgentId = identity.Agent;
        evt.Extensions["afw"] = BuildAfwInterruptExtension(fc, identity.Pair, identity.Request);

        return evt;
    }

    /// <summary>
    /// Build a single <see cref="ChatMessage"/> from a group of events that share a <c>message_id</c>.
    /// Returns null when the group contains no chat-shaped events.
    /// </summary>
    public static ChatMessage? MergeIntoChatMessage(
            IReadOnlyList<object>                        events,
            IReadOnlyDictionary<string, InterruptIssued> issuedByRequestId
        ) => Merge(events, response =>
            issuedByRequestId.TryGetValue(response.RequestId, out var request) && request.AgentId == response.AgentId
                ? request
                : null);

    internal static ChatMessage? MergeScoped(
            IReadOnlyList<object> events,
            IReadOnlyDictionary<(string Agent, string Request), InterruptIssued> issued
        ) => Merge(events, response => issued.GetValueOrDefault((response.AgentId, response.RequestId)));

    static ChatMessage? Merge(IReadOnlyList<object> events, Func<InterruptResolved, InterruptIssued?> findRequest) {
        if (events.Count == 0) return null;

        var role = DetermineRole(events);

        if (role is null) return null;

        var             contents = new List<AIContent>();
        string?         msgId    = null;
        string?         author   = null;
        DateTimeOffset? created  = null;

        foreach (var ev in events) {
            switch (ev) {
                case UserMessageReceived u:
                    if (u.HasContent && !string.IsNullOrEmpty(u.Content)) contents.Add(new TextContent(u.Content));
                    msgId   ??= u.HasMessageId ? u.MessageId : null;
                    author  ??= u.HasAuthorName ? u.AuthorName : null;
                    created ??= u.CreatedAt?.ToDateTimeOffset();

                    break;

                case AssistantTextGenerated at:
                    if (at.HasContent && !string.IsNullOrEmpty(at.Content)) contents.Add(new TextContent(at.Content));
                    msgId   ??= at.HasMessageId ? at.MessageId : null;
                    author  ??= at.HasAuthorName ? at.AuthorName : null;
                    created ??= at.CreatedAt?.ToDateTimeOffset();

                    break;

                case AssistantToolCallsGenerated ac:
                    if (ac.HasContent && !string.IsNullOrEmpty(ac.Content)) contents.Add(new TextContent(ac.Content));

                    contents.AddRange(
                        from tc in ac.ToolCalls
                        let args = StructToArguments(tc.Arguments)
                        select new FunctionCallContent(tc.CallId, tc.ToolName, args)
                    );
                    msgId   ??= ac.HasMessageId ? ac.MessageId : null;
                    author  ??= ac.HasAuthorName ? ac.AuthorName : null;
                    created ??= ac.CreatedAt?.ToDateTimeOffset();

                    break;

                case ToolResultReceived tr:
                    contents.Add(new FunctionResultContent(tr.CallId, tr.HasResult ? tr.Result : null));
                    msgId   ??= tr.HasMessageId ? tr.MessageId : null;
                    author  ??= tr.HasAuthorName ? tr.AuthorName : null;
                    created ??= tr.CreatedAt?.ToDateTimeOffset();

                    break;

                case InterruptIssued ii:
                    contents.Add(BuildApprovalRequestContent(ii));
                    msgId ??= ii.HasMessageId ? ii.MessageId : null;

                    break;

                case InterruptResolved ir:
                    if (BuildApprovalResponseContent(ir, findRequest(ir)) is { } far) contents.Add(far);
                    msgId ??= ir.HasMessageId ? ir.MessageId : null;

                    break;
            }
        }

        if (contents.Count == 0) return null;

        return new ChatMessage(role.Value, contents) {
            MessageId  = msgId,
            AuthorName = author,
            CreatedAt  = created,
        };
    }

    static ChatRole? DetermineRole(IReadOnlyList<object> events) {
        foreach (var ev in events) {
            switch (ev) {
                case UserMessageReceived:
                case InterruptResolved:
                    return ChatRole.User;
                case AssistantTextGenerated:
                case AssistantToolCallsGenerated:
                case InterruptIssued:
                    return ChatRole.Assistant;
                case ToolResultReceived:
                    return ChatRole.Tool;
            }
        }

        return null;
    }

    static ToolApprovalRequestContent BuildApprovalRequestContent(InterruptIssued request) {
        var (call, properties) = ReadProposal(request, null);
        var pair = ReadApprovalPairId(request.Extensions) ?? request.RequestId;
        return new(ScopedPairId(request.AgentId, request.RequestId, pair, call.CallId), call) { AdditionalProperties = properties };
    }

    static ToolApprovalResponseContent? BuildApprovalResponseContent(InterruptResolved reply, InterruptIssued? request) {
        if (request is null && LegacyProposal(reply.Extensions) is null) return null;
        var (call, properties) = ReadProposal(request, reply);
        var pair = (request is null ? null : ReadApprovalPairId(request.Extensions))
            ?? ReadApprovalPairId(reply.Extensions) ?? reply.RequestId;
        var allowed = reply.Outcome is "allow" or "allow_once" or "allow_always";
        var response = new ToolApprovalResponseContent(ScopedPairId(reply.AgentId, reply.RequestId, pair, call.CallId), allowed, call) {
            AdditionalProperties = properties
        };
        if (reply.HasResponse) response.Reason = reply.Response;
        return response;
    }

    // A newly constructed framework response carries only the pair ID and tool call.
    static string ScopedPairId(string agent, string request, string pair, string callId) {
        if (agent.Length == 0 && request == callId && !pair.StartsWith("kcap:", StringComparison.Ordinal)) return pair;
        static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        return $"kcap:{Encode(agent)}:{Encode(request)}:{pair}";
    }

    static (string Agent, string Request, string Pair) ApprovalIdentity(string pair, string callId) {
        if (pair.Split(':', 4) is ["kcap", var agent, var request, var original]) {
            try {
                static string Decode(string encoded) => Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
                return (Decode(agent), Decode(request), original);
            } catch (FormatException) { }
        }
        return ("", callId, pair);
    }

    static (FunctionCallContent Call, AdditionalPropertiesDictionary Properties) ReadProposal(
            InterruptIssued? request, InterruptResolved? reply
        ) {
        var legacy = LegacyProposal(request?.Extensions ?? reply!.Extensions);
        var id = legacy?.Fields.GetValueOrDefault("id")?.StringValue;
        var name = legacy?.Fields.GetValueOrDefault("name")?.StringValue;
        var args = legacy?.Fields.GetValueOrDefault("arguments")?.StructValue;
        var agent = request?.AgentId ?? reply!.AgentId;
        var properties = new AdditionalPropertiesDictionary();
        if (agent.Length > 0) properties["agent_id"] = agent;
        if (request is not null) {
            if (request.HasCallId && id is not null && request.CallId != id
                || request.HasToolName && name is not null && request.ToolName != name
                || request.ProposedArguments is not null && args is not null && !request.ProposedArguments.Equals(args))
                properties["proposal_conflict"] = true;

            if (request.HasCallId) id = request.CallId;
            if (request.HasToolName) name = request.ToolName;
            args = request.ProposedArguments ?? args;
        }

        if (reply?.UpdatedArguments is { } approved) args = approved;
        else if (reply is not null && args is not null) properties["inherited_arguments_sha256"] = ArgumentDigest(args);
        var arguments = args is null ? null : StructToArguments(args) ?? new Dictionary<string, object?>();
        return (new FunctionCallContent(id ?? request?.RequestId ?? reply!.RequestId, name ?? "", arguments), properties);
    }

    // Nested arguments can be edited in place. Keep a stable baseline without copying the proposal into metadata.
    static string ArgumentDigest(Struct args) {
        var bytes = new byte[args.CalculateSize()];
        using var output = new Google.Protobuf.CodedOutputStream(bytes) { Deterministic = true };
        args.WriteTo(output);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    static Struct? LegacyProposal(MapField<string, Struct> extensions) =>
        extensions.GetValueOrDefault("afw")?.Fields.GetValueOrDefault("interrupt")?.StructValue
            ?.Fields.GetValueOrDefault("proposed_call")?.StructValue;

    static string? ReadApprovalPairId(Google.Protobuf.Collections.MapField<string, Struct> extensions) {
        if (!extensions.TryGetValue("afw", out var afw)) return null;

        if (!afw.Fields.TryGetValue("interrupt", out var interruptValue)
         || interruptValue.KindCase != Value.KindOneofCase.StructValue) return null;

        var interrupt = interruptValue.StructValue;

        return interrupt.Fields.TryGetValue("approval_pair_id", out var v)
         && v.KindCase == Value.KindOneofCase.StringValue
                ? v.StringValue
                : null;
    }

    /// <summary>
    /// Reconstruct a ChatMessage from a domain event.
    /// Returns null for events that don't map to a ChatMessage (e.g. session lifecycle).
    /// </summary>
    public static ChatMessage? ToChatMessage(object @event) => @event switch {
        UserMessageReceived e         => FromUser(e),
        AssistantTextGenerated e      => FromAssistantText(e),
        AssistantToolCallsGenerated e => FromAssistantToolCalls(e),
        ToolResultReceived e          => FromToolResult(e),
        _                             => null
    };

    static ChatMessage FromUser(UserMessageReceived e) =>
        new(ChatRole.User, e.HasContent ? e.Content : null) {
            MessageId  = e.HasMessageId ? e.MessageId : null,
            AuthorName = e.HasAuthorName ? e.AuthorName : null,
            CreatedAt  = e.CreatedAt?.ToDateTimeOffset(),
        };

    static ChatMessage FromAssistantText(AssistantTextGenerated e) =>
        new(ChatRole.Assistant, e.HasContent ? e.Content : null) {
            MessageId  = e.HasMessageId ? e.MessageId : null,
            AuthorName = e.HasAuthorName ? e.AuthorName : null,
            CreatedAt  = e.CreatedAt?.ToDateTimeOffset(),
        };

    static ChatMessage FromAssistantToolCalls(AssistantToolCallsGenerated e) {
        var contents = new List<AIContent>();

        if (e.HasContent && !string.IsNullOrEmpty(e.Content)) {
            contents.Add(new TextContent(e.Content));
        }

        contents.AddRange(
            from tc in e.ToolCalls
            let args = StructToArguments(tc.Arguments)
            select new FunctionCallContent(tc.CallId, tc.ToolName, args)
        );

        return new(ChatRole.Assistant, contents) {
            MessageId  = e.HasMessageId ? e.MessageId : null,
            AuthorName = e.HasAuthorName ? e.AuthorName : null,
            CreatedAt  = e.CreatedAt?.ToDateTimeOffset(),
        };
    }

    static ChatMessage FromToolResult(ToolResultReceived e) {
        var result = new FunctionResultContent(e.CallId, e.HasResult ? e.Result : null);

        return new(ChatRole.Tool, [result]) {
            MessageId  = e.HasMessageId ? e.MessageId : null,
            AuthorName = e.HasAuthorName ? e.AuthorName : null,
            CreatedAt  = e.CreatedAt?.ToDateTimeOffset(),
        };
    }

    static ToolCallInfo BuildToolCallInfo(FunctionCallContent fc) {
        var info = new ToolCallInfo {
            CallId   = fc.CallId ?? "",
            ToolName = fc.Name   ?? "",
        };

        if (fc.Arguments is { Count: > 0 }) {
            // Free-form JSON arguments fold into the canonical Struct shape.
            info.Arguments = JsonElementToStruct(JsonSerializer.SerializeToElement(fc.Arguments));
        }

        return info;
    }

    static IDictionary<string, object?>? StructToArguments(Struct? args) {
        if (args is null || args.Fields.Count == 0) return null;

        return args.Fields.ToDictionary(
            kv => kv.Key,
            kv => (object?)ValueToObject(kv.Value)
        );
    }

    static object? ValueToObject(Value value) => value.KindCase switch {
        Value.KindOneofCase.NullValue   => null,
        Value.KindOneofCase.BoolValue   => value.BoolValue,
        Value.KindOneofCase.NumberValue => value.NumberValue,
        Value.KindOneofCase.StringValue => value.StringValue,
        Value.KindOneofCase.StructValue => value.StructValue.Fields.ToDictionary(kv => kv.Key, kv => ValueToObject(kv.Value)),
        Value.KindOneofCase.ListValue   => value.ListValue.Values.Select(ValueToObject).ToList(),
        _                               => null,
    };

    internal static Struct JsonElementToStruct(JsonElement element) {
        var s = new Struct();

        if (element.ValueKind != JsonValueKind.Object) return s;

        foreach (var prop in element.EnumerateObject())
            s.Fields[prop.Name] = JsonElementToValue(prop.Value);

        return s;
    }

    static Value JsonElementToValue(JsonElement element) => element.ValueKind switch {
        JsonValueKind.Object => Value.ForStruct(JsonElementToStruct(element)),
        JsonValueKind.Array  => Value.ForList(element.EnumerateArray().Select(JsonElementToValue).ToArray()),
        JsonValueKind.String => Value.ForString(element.GetString() ?? ""),
        JsonValueKind.Number => Value.ForNumber(element.GetDouble()),
        JsonValueKind.True   => Value.ForBool(true),
        JsonValueKind.False  => Value.ForBool(false),
        _                    => Value.ForNull(),
    };

    internal static Struct BuildAfwInterruptExtension(FunctionCallContent fc, string? approvalPairId, string? requestId = null) {
        var proposed = new Struct();
        proposed.Fields["id"]   = Value.ForString(fc.CallId ?? "");
        proposed.Fields["name"] = Value.ForString(fc.Name   ?? "");

        if (fc.Arguments is { Count: > 0 }) {
            proposed.Fields["arguments"] = Value.ForStruct(JsonElementToStruct(JsonSerializer.SerializeToElement(fc.Arguments)));
        } else {
            proposed.Fields["arguments"] = Value.ForStruct(new Struct());
        }

        var interrupt = new Struct {
            Fields = {
                ["proposed_call"] = Value.ForStruct(proposed)
            }
        };

        if (!string.IsNullOrEmpty(approvalPairId) && approvalPairId != (requestId ?? fc.CallId)) {
            interrupt.Fields["approval_pair_id"] = Value.ForString(approvalPairId);
        }

        var afw = new Struct {
            Fields = {
                ["interrupt"] = Value.ForStruct(interrupt)
            }
        };

        return afw;
    }

    internal const int ApprovalPromptMaxLength = 200;

    internal static string BuildApprovalPrompt(FunctionCallContent fc) {
        var name = fc.Name ?? "";
        var head = $"Approve calling {name}";

        var withoutArgs = $"{head}?";

        if (fc.Arguments is not { Count: > 0 }) {
            return withoutArgs.Length > ApprovalPromptMaxLength ? withoutArgs[..ApprovalPromptMaxLength] : withoutArgs;
        }

        var argsRendered = string.Join(
            ", ",
            fc.Arguments.Select(kv => $"{kv.Key}={JsonSerializer.Serialize(kv.Value)}")
        );

        var full = $"{head}({argsRendered})?";

        if (full.Length <= ApprovalPromptMaxLength) return full;

        if (withoutArgs.Length >= ApprovalPromptMaxLength) return withoutArgs[..ApprovalPromptMaxLength];

        // Truncate args, append … then close.
        var available = ApprovalPromptMaxLength - $"{head}(…)?".Length;

        return available <= 0 ? withoutArgs : $"{head}({argsRendered[..available]}…)?";
    }
}
