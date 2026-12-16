# Schema v2 JSON fixtures

The Python and .NET suites each deserialize the same examples and compare the resulting JSON with the checked-in payloads. Run both suites when changing a field, a default or an example. See [the schema](../SCHEMA_v2.md) for field semantics.

- [events/](events/) contains one independent payload per canonical event type. References in separate files need not resolve to each other.
- [metadata/usage.json](metadata/usage.json) exercises the `$usage` metadata form.
- [histories/](histories/) pairs selected client inputs with **proposed** canonical events in observation order. These examples cover relationships between events, including inputs that produce zero or several events.

Canonical payloads use snake_case, UTC timestamps such as `2026-04-21T10:00:00Z` and decimal strings for 64-bit token counters. Optional fields may be absent. A vendor's JSON can contain nulls. Extensions are optional.

## From client input to shared events

The original seven histories come from the [kcap test suite at ad51b9d](https://github.com/kurrent-io/kcap/tree/ad51b9d5af09c902af3f011084765c50a46b859c/test). They include synthetic transcripts and excerpts of captured test sessions. The CLI suite owns the complete files and the format-1 expectations. The examples here focus on particular observations. They do not claim that the current client emits the proposed payloads or that these fragments reconstruct the whole session.

Three additional [Codex fixtures at fabb419](https://github.com/kurrent-io/kcap/tree/fabb419ef67ec45dafc9f0e13e38fa042157ffeb/test) exercise recording boundaries. The code-mode rollout and skill pair are reduced, synthetic cases based on local Codex 0.177.4 probes with a fixed model and test MCP endpoint. IDs, paths, values and timing are illustrative. The hosted notifications are synthetic. Their params validate against that CLI's generated `v2/ItemStartedNotification.json` and `v2/ItemCompletedNotification.json`. These cases specify expected observations for a future adapter.

| Example | What to check |
| --- | --- |
| [Claude transcript](histories/claude-equal-counters.json) | Equal counts alone cannot establish an echo. Attribute each response independently. A failure in one result block leaves the other result intact. |
| [Codex rollout across resume](histories/codex-search-resume.json) | Save the search ID before emitting anything. The later ID-less record yields two events. Search has its own kind and the synthetic status supplies no hits. |
| [Codex code mode](histories/codex-code-mode.json) | Preserve the dynamic MCP call without inferring its parent. Match the direct command's completion by ID. |
| [Hosted Codex](histories/codex-hosted-items.json) | Keep the root open during a same-ID child completion. Preserve a false hint and the missing error flag. An object-valued change kind belongs to the child. |
| [Codex skill injection](histories/codex-skill-injection.json) | Identical markup appears twice. Only typed injection supplies load evidence. |
| [Codex patch](histories/codex-late-patch.json) | Apply late evidence to the original result, including after upload. |
| [OpenCode v2 tool turn](histories/opencode-write-read.json) | Preserve one native write and one read via shell, along with the charge for each assistant message. |
| [OpenCode v2 error](histories/opencode-missing-file.json) | One tool block carries both the read and the failure. |
| [Kiro transcript](histories/kiro-unmatched-results.json) | Leave results with unrelated IDs unmatched, even when only one call is available. |
| [Antigravity trajectory and snapshot](histories/antigravity-resumed-trajectory.json) | The same response text occurs on both sides of resume. The step boundary decides which responses are new. |

Each input identifies a client test `path`. A `line` is a one-based physical JSONL line, counting any test-only `#batch` markers. Without a line, the input refers to a JSON document. `record` contains the parsed input. `fields` selects reviewed values by JSON Pointer where copying a whole record would include unrelated or sensitive material.

Only `events[].payload` goes through the named schema message. IDs link observations inside the example. Existing projected IDs come from client expectations where available. Labels for new events are local to the fixture. Never derive production IDs from the example labels or line numbers.

## Refreshing the inputs

From the schema repository root, compare the examples with a separate client checkout.

```sh
python3 schema/fixtures/verify_client_inputs.py /path/to/kcap
```

The check reads the referenced inputs and reports changed locations without printing their contents. It never copies a new recording. For each difference, review the corresponding client test and its expected output. Select the smallest useful input, exclude credentials, personal paths, model reasoning and provider signatures, and check the intended mapping against the schema. Update the source revision and rerun the check and both schema suites. Keep older compatibility cases when the client still reads them.

A successful input comparison establishes provenance. The wire tests establish round-trip compatibility. Testing a production normaliser also requires running its complete source fixtures through the client, with restarts and retries at the relevant boundaries.
