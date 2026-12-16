using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Kurrent.Agent.Schema.Events;
using KurrentDB.Client;

namespace Kurrent.AgentFramework.Eval;

/// <summary>Reads an agent session stream and groups events into conversation turns.</summary>
public static class SessionTurnReader {
    public static async Task<IReadOnlyList<Turn>> ReadTurnsAsync(KurrentDBClient client, string sessionId, CancellationToken ct = default) {
        var turns = new List<Turn>();
        var usage = new SessionUsage();
        var history = await SessionReplay.ReadAsync(client, sessionId, usage, perTurn: true, ct).ConfigureAwait(false);
        var open = new Dictionary<string, (List<ToolCall> Calls, int Index)?>();
        var early = new Dictionary<string, ToolResultReceived?>();
        var tools = new List<ToolCall>();
        foreach (var evt in history) {
            switch (evt) {
                case UserMessageReceived user:
                    if (turns.Count > 0) tools = [];
                    turns.Add(new Turn(turns.Count, user.HasContent ? user.Content : null, null, tools, null, null));
                    break;
                case AssistantToolCallsGenerated calls:
                    foreach (var call in calls.ToolCalls) {
                        var slot = (tools, tools.Count);
                        tools.Add(new ToolCall(call.ToolName, StructToJson(call.Arguments), null, false));
                        if (call.CallId.Length > 0 && !open.TryAdd(call.CallId, slot)) open[call.CallId] = null;
                    }

                    // A later slot in this event can make an earlier match ambiguous.
                    if (early.Count == 0) break;
                    foreach (var call in calls.ToolCalls) {
                        if (!early.Remove(call.CallId, out var result)) continue;
                        if (result is null) open[call.CallId] = null;
                        else Match(call.CallId, result);
                    }
                    break;
                case ToolResultReceived result when result.CallId.Length > 0:
                    Match(result.CallId, result);
                    break;
                case AssistantTextGenerated text when turns.Count > 0:
                    turns[^1] = turns[^1] with { AssistantOutput = text.HasContent ? text.Content : null };
                    break;
            }
        }

        if (turns.Count == 0) return turns;
        foreach (var (index, totals) in usage.Finish()) {
            turns[index] = turns[index] with { InputTokens = totals.Input, OutputTokens = totals.Output };
        }
        return turns;

        void Match(string id, ToolResultReceived result) {
            if (!open.TryGetValue(id, out var slot)) {
                if (!early.TryAdd(id, result)) early[id] = null;
            } else if (slot is { } unique) {
                Attach(unique, result);
                open.Remove(id);
            }
        }
    }

    static void Attach((List<ToolCall> Calls, int Index) slot, ToolResultReceived result) {
        var (calls, index) = slot;
        calls[index] = calls[index] with {
            Result = result.HasResult ? result.Result : null,
            IsError = SessionReplay.IsError(result),
            TerminalResult = result
        };
    }

    static string? StructToJson(Struct? args) =>
        args is null || args.Fields.Count == 0
            ? null
            : JsonFormatter.Default.Format(args);
}
