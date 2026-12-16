using System.Diagnostics;
using System.Text.Json;
using Kurrent.Agent.Schema.Events;
using KurrentDB.Client;

namespace Kurrent.AgentFramework.Eval;

internal sealed class SessionUsage {
    readonly Dictionary<string, int> members = [];
    readonly Dictionary<Uuid, UsageApplied> charges = [];
    readonly Dictionary<int, (long? Input, long? Output)> totals = [];

    public void Observe(ResolvedEvent resolved, object evt, int turn) {
        var record = resolved.Event;
        if (evt is UsageApplied charge) {
            if (!charges.TryAdd(record.EventId, charge) && !charges[record.EventId].Equals(charge))
                throw new InvalidDataException("Conflicting usage attribution for one event ID");
            return;
        }

        if (evt is not (AssistantThinkingGenerated or AssistantTextGenerated or AssistantToolCallsGenerated)) return;
        if (!members.TryAdd(record.EventId.ToString(), turn)) return;
        if (record.Metadata.IsEmpty) return;

        try {
            using var meta = JsonDocument.Parse(record.Metadata);
            if (meta.RootElement.ValueKind == JsonValueKind.Object &&
                meta.RootElement.TryGetProperty("$usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
                Add(turn, Count(usage, "input_tokens"), Count(usage, "output_tokens"));
        } catch (JsonException) { }
    }

    // Resolve against the whole stream because a charge may precede its owner or follow a later turn.
    public Dictionary<int, (long? Input, long? Output)> Finish() {
        foreach (var charge in charges.Values) {
            var targets = charge.Targets.Select(t => t.EventId).ToHashSet();
            var owners = charge.Targets.Where(t => !t.IsEcho).ToList();
            if (charge.Usage is null || owners.Count != 1 || charge.Targets.Any(t => !t.HasIsEcho)
                || targets.Count != charge.Targets.Count || !targets.Contains(charge.AnchorEventId)
                || !targets.All(members.ContainsKey)) {
                Trace.TraceWarning("Incomplete usage attribution, withholding token totals");
                return [];
            }

            var usage = charge.Usage;
            Add(members[owners[0].EventId], usage.HasInputTokens ? usage.InputTokens : null,
                usage.HasOutputTokens ? usage.OutputTokens : null);
        }

        return totals;
    }

    void Add(int turn, long? input, long? output) {
        var (i, o) = totals.GetValueOrDefault(turn);
        totals[turn] = (input.HasValue ? (i ?? 0) + input : i, output.HasValue ? (o ?? 0) + output : o);
    }

    static long? Count(JsonElement usage, string name) =>
        usage.TryGetProperty(name, out var value) && long.TryParse(value.ToString(), out var count) ? count : null;
}
