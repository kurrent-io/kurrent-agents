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
        var amendments = new List<ToolResultAmended>();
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
                    case ToolResultAmended amendment:
                        amendments.Add(amendment);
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

        foreach (var amendment in amendments) {
            if (results.TryGetValue(amendment.TargetEventId, out var result)) Apply(result, amendment);
            else Trace.TraceWarning("Tool amendment has no matching result in this session");
        }
        return history;
    }

    static void Apply(ToolResultReceived result, ToolResultAmended amendment) {
        if (amendment.HasOutcome) result.Outcome = amendment.Outcome;
        foreach (var (key, value) in amendment.Extensions) result.Extensions[key] = value;
        if (amendment.Details is not { } patch) return;
        var details = result.Details ??= new ToolResultDetails();
        if (patch.HasExitCode) details.ExitCode = patch.ExitCode;
        if (patch.HasDurationMs) details.DurationMs = patch.DurationMs;
        if (patch.HasLines) details.Lines = patch.Lines;
        if (patch.HasMatches) details.Matches = patch.Matches;
        if (patch.HasOutputTruncated) details.OutputTruncated = patch.OutputTruncated;
        if (patch.HasPartial) details.Partial = patch.Partial;
        if (patch.AppliedChanges is not null) details.AppliedChanges = patch.AppliedChanges;
        if (patch.Mcp is not null) details.Mcp = patch.Mcp;
        if (patch.McpResult is not null) details.McpResult = patch.McpResult;
    }

    public static bool IsError(ToolResultReceived result) => result.Outcome is "failed" or "denied" or "cancelled";
}
