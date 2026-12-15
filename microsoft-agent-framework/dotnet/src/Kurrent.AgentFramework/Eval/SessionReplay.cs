using System.Diagnostics;
using Kurrent.Agent.Schema;
using Kurrent.Agent.Schema.Events;
using Kurrent.AgentFramework.Serialization;
using KurrentDB.Client;

namespace Kurrent.AgentFramework.Eval;

internal static class SessionReplay {
    public static async Task<List<object>> ReadAsync(
            KurrentDBClient client, string sessionId, SessionUsage usage, bool perTurn, CancellationToken ct
        ) {
        var history = new List<object>();
        var seen = new HashSet<Uuid>();
        var results = new Dictionary<string, ToolResultReceived>();
        var amendments = new Dictionary<string, string>();
        var turn = -1;
        try {
            var stream = StreamNames.AgentSession(sessionId);
            var records = client.ReadStreamAsync(Direction.Forwards, stream, StreamPosition.Start, cancellationToken: ct);
            await foreach (var record in records.ConfigureAwait(false)) {
                var id = record.Event.EventId;
                var evt = EventSerializer.Deserialize(record);
                if (evt is null || !seen.Add(id) && evt is not UsageApplied) continue;
                if (evt is UserMessageReceived && perTurn) turn++;
                usage.Observe(record, evt, Math.Max(0, turn));

                switch (evt) {
                    case ToolResultAmended amendment when amendment.HasOutcome:
                        amendments[amendment.TargetEventId] = amendment.Outcome;
                        break;
                    case ToolResultReceived result:
                        results.Add(id.ToString(), result);
                        history.Add(result);
                        break;
                    case UserMessageReceived or AssistantTextGenerated or AssistantToolCallsGenerated:
                        history.Add(evt);
                        break;
                }
            }
        } catch (StreamNotFoundException) { }

        // An amendment may precede its target. Only the last supplied outcome overrides the original.
        foreach (var (id, outcome) in amendments) {
            if (results.TryGetValue(id, out var result)) result.Outcome = outcome;
            else Trace.TraceWarning("Tool amendment has no matching result in this session");
        }
        return history;
    }

    public static bool IsError(ToolResultReceived result) => result.Outcome is "failed" or "denied" or "cancelled";
}
