# kurrent-agent-schema

Canonical event schema types for Kurrent agent integrations — schema version **2**.

This package is the Python mirror of the canonical agent event schema shared across Kurrent's agent-framework integrations (Google ADK, Microsoft Agent Framework, Strands, OpenAI Agents, Claude Agent SDK) and Capacitor. The prose specification lives in [`schema/SCHEMA_v2.md`](../SCHEMA_v2.md); the .NET mirror is [`Kurrent.Agent.Schema`](../dotnet/Kurrent.Agent.Schema/).

## Wire format

Backed by Protobuf codegen from [`schema/proto/`](../proto/). The JSON wire format follows the proto3 canonical mapping with `preserve_proto_field_name` (snake_case on the wire). The sanctioned JSON entry points are `to_json(event)` and `from_json(cls, src)` — direct calls to `google.protobuf.json_format` are not supported.

## What's here

- **Canonical event models** (generated Protobuf message classes): `SessionStarted`, `SessionEnded`, `SessionContinuedAs`, `UserMessageReceived`, `AssistantTextGenerated`, `AssistantToolCallsGenerated`, `AssistantThinkingGenerated`, `ToolProgressReported`, `ToolResultReceived`, `ToolResultAmended`, `SkillsAvailable`, `SkillLoaded`, `UsageApplied`, `InterruptIssued`, `InterruptResolved`, `SubagentStarted`, `SubagentCompleted`, `FactRetained`, `ArtifactVersionCreated`, `EvalRunStarted`, `TurnScored`, `SessionScored`, `EvalRunCompleted`.
- **Value types**: `AgentConfig`, `ToolSpec`, `ToolCallInfo`, `ToolInvocation`, `ToolOperation`, `ToolInputRef`, `ToolMcpEndpoint`, `ToolMcpResult`, `ToolCallRef`, `ToolAgentAction`, `ToolPlanUpdate`, `ToolUserQuestion`, `SkillIdentity`, `ToolFileRead`, `ToolFileQuery`, `ToolFileChange`, `ToolFileChanges`, `ToolResultDetails`, `InterruptQuestion`, `InterruptOption`, `InterruptAnswer`, `UsageAttributionTarget`.
- **Usage metadata**: `TokenUsage` on `$usage` metadata or in `UsageApplied`, once per charge.
- **Stream-name builders**: `agent_session_stream`, `agent_subsession_stream`, `agent_memory_stream`, `agent_artifact_stream`, `agent_artifact_stream_by_id`, `eval_run_stream`.
- **Type-name registry**: `EVENT_TYPE_NAMES` / `EVENT_TYPE_BY_NAME` for wiring up KurrentDB event-type to/from CLR-type conversion.

## What's not here

- **Framework-specific events and extension shapes.** ADK's `AgentTransferred`/`Rewind`, AFW's workflow checkpoints, Capacitor's `AgentRunStarted`/visibility events, coding-agent fields under `extensions.claude_code.*`, etc. Those live in their owning integration packages — this package deliberately carries only the portable vocabulary.

## Usage

```python
from datetime import datetime, timezone
from kurrent_agent_schema import (
    SessionStarted, UserMessageReceived, AssistantTextGenerated,
    TokenUsage, USAGE_METADATA_KEY, agent_session_stream,
)

stream = agent_session_stream("sess-0001")  # "AgentSession-sess-0001"

event = UserMessageReceived(
    content="hello",
    message_index=0,
    timestamp=datetime.now(tz=timezone.utc),
    extensions={"adk": {"invocation_id": "inv_abc"}},
)

# Inline usage goes in $usage metadata.
usage = TokenUsage(input_tokens=1507, output_tokens=203, model="claude-sonnet-4-6")
```

## Artifact versions

Use `agent_artifact_stream_by_id(artifact_id)` for an artifact with a stable UUID.
Keep `agent_artifact_stream` for artifacts identified by a scoped filename.
Supply a zero-based version, a publication timestamp and exactly one of
inline bytes or an immutable content reference. See the
[artifact contract](../SCHEMA_v2.md#artifactversioncreated).

## Tool calls

Read `tool_kind` for a whole-call summary and `operations` for the ordered targets. A native read and a literal shell read can both have kind `read`. A pipeline that also writes stays `execute` and can describe both operations under one call ID. Preserve the recorded arguments. Only `details.applied_changes` on a result or amendment reports actual changes. See [the schema](../SCHEMA_v2.md) sections 3.4 and 5.4.

## Drift guard

Every canonical event has a JSON fixture under [`schema/fixtures/events/`](../fixtures/events/). The test suite here runs a round-trip assertion per fixture; an equivalent suite in the .NET package runs against the same fixtures. Adding or modifying a canonical field requires a coordinated PR: update the model **and** the fixture, in both Python and .NET packages. CI fails otherwise.

```bash
cd schema/python
uv pip install -e ".[dev]"
pytest
```

## Version

- Package: `0.6.0` (Protobuf-generated source; see [`CHANGELOG.md`](./CHANGELOG.md) for breaking changes).
- Schema: `SCHEMA_VERSION = 2`, stamped on KurrentDB metadata under `$schema_version` by integration writers.
