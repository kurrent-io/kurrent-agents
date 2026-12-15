using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Kurrent.Agent.Schema;
using Kurrent.Agent.Schema.Events;
using Kurrent.AgentFramework.Serialization;
using KurrentDB.Client;

namespace Kurrent.AgentFramework.Eval;

/// <summary>
/// Reads an agent session stream and groups events into conversation turns.
/// Each turn: user input → [tool calls] → assistant output.
/// </summary>
public static class SessionTurnReader {
    public static async Task<IReadOnlyList<Turn>> ReadTurnsAsync(KurrentDBClient client, string sessionId, CancellationToken ct = default) {
        var streamName = StreamNames.AgentSession(sessionId);
        var turns      = new List<Turn>();

        string? currentInput  = null;
        string? currentOutput = null;
        var     currentTools  = new List<ToolCall>();
        var     usage         = new SessionUsage();
        var     turnOpen      = false;

        try {
            var events = client.ReadStreamAsync(Direction.Forwards, streamName, StreamPosition.Start, cancellationToken: ct);

            await foreach (var resolved in events.ConfigureAwait(false)) {
                var domainEvent = EventSerializer.Deserialize(resolved);

                if (domainEvent is null) continue;

                usage.Observe(resolved, domainEvent, turns.Count);
                switch (domainEvent) {
                    case UserMessageReceived userMsg:
                        if (turnOpen) {
                            turns.Add(new Turn(turns.Count, currentInput, currentOutput, currentTools.ToList(), null, null));
                            currentOutput = null;
                            currentTools.Clear();
                        }

                        turnOpen = true;
                        currentInput = userMsg.HasContent ? userMsg.Content : null;

                        break;

                    case AssistantToolCallsGenerated toolCalls:
                        currentTools.AddRange(
                            toolCalls.ToolCalls.Select(tc => new ToolCall(
                                    tc.ToolName,
                                    StructToJson(tc.Arguments),
                                    null,
                                    false
                                )
                            )
                        );

                        break;

                    case ToolResultReceived toolResult:
                        // Find the matching tool call and set its result
                        for (var i = currentTools.Count - 1; i >= 0; i--) {
                            if (currentTools[i].Result is null) {
                                currentTools[i] = currentTools[i] with { Result = toolResult.HasResult ? toolResult.Result : null };

                                break;
                            }
                        }

                        break;

                    case AssistantTextGenerated assistantMsg:
                        currentOutput = assistantMsg.HasContent ? assistantMsg.Content : null;

                        break;
                }
            }

            if (turnOpen) {
                turns.Add(new Turn(turns.Count, currentInput, currentOutput, currentTools.ToList(), null, null));
            }
        } catch (StreamNotFoundException) { }

        if (turns.Count == 0) return turns;
        foreach (var (index, totals) in usage.Finish()) {
            turns[index] = turns[index] with { InputTokens = totals.Input, OutputTokens = totals.Output };
        }

        return turns;
    }

    static string? StructToJson(Struct? args) =>
        args is null || args.Fields.Count == 0
            ? null
            : JsonFormatter.Default.Format(args);
}
