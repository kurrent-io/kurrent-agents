# CLAUDE.md

Guidance for agents working in this repo. Start here; follow the links for vendor-specific depth.

## What this repo is

A monorepo of KurrentDB integrations for AI agent SDKs. Every integration writes to the **same canonical event schema**, so a session produced by one framework is readable by another.

**Source of truth for the schema:** [`schema/SCHEMA_v2.md`](./schema/SCHEMA_v2.md). Read before writing any code that emits or consumes events. Field names, stream naming (`AgentSession-{session_id}`, `AgentMemory-{app}-{user}`), `$usage` metadata shim rules, and `extensions.<framework>` conventions all live there.

## Per-integration design docs (progressive disclosure)

Each package has its own `DESIGN.md` with the full spec — plug-points, storage strategy, concurrency, open questions, known limits. Read these only when touching that integration.

| Framework | DESIGN doc | Storage style |
|---|---|---|
| Google ADK (Python) | [`google-adk/python/DESIGN.md`](./google-adk/python/DESIGN.md) | verbatim `Event` with state-scope routing (app / user / session streams); canonical types from shared `kurrent-agent-schema` (Python) |
| MS Agent Framework (.NET) | [`microsoft-agent-framework/dotnet/README.md`](./microsoft-agent-framework/dotnet/README.md) | typed canonical events via shared `Kurrent.Agent.Schema` (.NET); MAF-specific fields under `extensions.afw` |
| MS Agent Framework (Python) | [`microsoft-agent-framework/python/README.md`](./microsoft-agent-framework/python/README.md) | typed canonical events via shared `kurrent-agent-schema` (Python); MAF-specific fields under `extensions.afw`; canonical-payload parity with MAF .NET (structural, not raw-byte) |
| Strands (Python) | [`strands/python/DESIGN.md`](./strands/python/DESIGN.md) | snapshot-to-events on each turn; canonical types from shared `kurrent-agent-schema` (Python); reasoning emits `AssistantThinkingGenerated`, tool-approval pauses emit `InterruptIssued`/`InterruptResolved`; Strands-specific payload extras under `extensions.strands` + framework-specific `StrandsAgentState` for runtime state |
| OpenAI Agents (Python) | [`openai-agents/python/DESIGN.md`](./openai-agents/python/DESIGN.md) | typed canonical events via shared `kurrent-agent-schema` (Python); decompose items to canonical events (incl. `reasoning` → `AssistantThinkingGenerated`, `mcp_approval_*` → `InterruptIssued`/`InterruptResolved`). Handoff lifecycle is hook-driven (the session implements `RunHooksBase`): `on_llm_end` captures `(tool_name, call_id)` for every handoff function_call in the response; `on_handoff` resolves the matching target; `route_items` promotes `handoff_call` → `SubagentStarted` and routes `handoff_output` + target items to the `AgentSubsession-{parent}-{agent_id}` stream; `on_agent_end` defers a synthetic `SubagentCompleted` so the close lands after the target's final message. Atomic dual-stream emission via `multi_append_to_stream`. Full original dict in `extensions.openai.raw_item` for lossless round-trip (`SubagentCompleted` is synthetic and carries none); non-canonical items wrap as `OpenAIItem`. |
| Claude Agent SDK (Python) | [`claude-agent-sdk/python/DESIGN.md`](./claude-agent-sdk/python/DESIGN.md) | **verbatim-only** mirror of opaque CLI entries (`ClaudeSDKEntry`) on schema v2 via shared `kurrent-agent-schema`; local disk remains source of truth. Read-side decomposer for canonical reads lives in the same package. |

## Cross-cutting conventions

- **Canonical events are lingua franca.** `UserMessageReceived`, `AssistantTextGenerated`, `AssistantToolCallsGenerated`, `ToolResultReceived` must match `SCHEMA_v2.md §3` exactly. Framework-specific shapes go in `extensions.<framework>.*` or in a distinct event type (`OpenAIItem`, `ClaudeSDKEntry`, `StrandsAgentState`, …).
- **`ToolCallInfo.tool_kind` is optional, and absent ≠ `other`.** `tool_name` stays raw vendor fidelity; `tool_kind` carries the vendor-neutral ACP `ToolKind` classification (`read`, `edit`, `execute`, `search`, `fetch`, …). An integration with no mapping table **omits the field** — never `""`, never `"other"` as a stand-in for "unknown", because `other` means "classified, and none of the above". No integration in this repo populates it yet; Capacitor's Claude/Codex import lanes are the first producers. See `SCHEMA_v2.md §3.4.1`.
- **Interrupts belong in session history.** Match on request identity within the originating conversation. A tool approval does not prove execution. Never infer the responder from the uploader or replay a prompt as a live request.
- **`app_name` / `user_id` are constructor kwargs.** SDKs that don't have these concepts (Strands, OpenAI Agents, Claude SDK) take them as explicit configuration. See `SCHEMA_v2.md §2.1` and `§3.1`.
- **Count each charge once.** Use inline `$usage` metadata or `UsageApplied` with one non-echo target. The anchor can be an echo. Field-name shims (e.g. Strands' `inputTokens` → canonical `input_tokens`) live in each integration's write path. When adding a new integration, fold known upstream keys into canonical `$usage` slots (`cached_input_tokens`, `reasoning_tokens`, …) — `additional_counts` is for counters with no canonical home, not a dumping ground. See `SCHEMA_v2.md §3.6`.
- **Sync vs async clients.** ADK uses `AsyncKurrentDBClient` (ADK is async-native). Strands uses sync `KurrentDBClient` (its `SessionManager` hooks are sync). Follow the upstream SDK's style.
- **Concurrency.** Only ADK implements optimistic-concurrency today (last-seen-revision + one retry on `WrongExpectedVersion`). Other integrations use `StreamState.ANY` until a concrete contention case appears.

## Gotchas worth knowing before editing

- **Claude SDK `SessionStore` optional methods must be *absent*, not raise.** The SDK duck-types presence via `hasattr`. Defining-but-raising `list_sessions`/`delete`/`list_subkeys` breaks resume. See commit `6a33c21`.
- **ADK `get_session` must re-hydrate `Event.usage_metadata`.** It lives on `LlmResponse`, not in our canonical payload. Missing this silently loses token counts. See commit `de2c3eb` (DEV-1479).
- **ADK codec handles empty-args tool calls.** Pydantic serialisation drops empty dicts; the codec must preserve them for round-trip. See commit `ff1540d`.
- **Preserve Strands status in `extensions.strands`** for round trips. The canonical `ToolResultReceived.outcome` carries the portable interpretation. Use `ToolProgressReported` for nonterminal updates and `ToolResultAmended` for late evidence.
- **ADK-owned stream prefixes dropped the `Agent-` prefix in v2.** `AgentAppState-` → `AppState-`, `AgentUserState-` → `UserState-`, `AgentCredentials-` → `Credentials-`, per `SCHEMA_v2.md §2.2`. Library was unshipped, so no migration concern; readers querying old prefixes will not find new streams. See DEV-1528.
- **MAF Python depends on `agent-framework-core`, not the `agent-framework` meta-package.** The meta-package pulls in `agent-framework-azure-ai-search==0.0.0a1`, a placeholder whose 0-byte `agent_framework/__init__.py` clobbers the real re-exports during install and breaks every top-level import (`Content`, `Message`, `HistoryProvider`, …). See DEV-1495.

## When to promote something to this file

Add a new entry here when:
- A *new integration* lands (new row in the DESIGN-docs table).
- A *cross-cutting convention* changes (new canonical field, stream-naming rule, usage-metadata shape).
- A *non-obvious gotcha* would otherwise cost the next agent a debugging session.

Keep this file short. Depth belongs in `SCHEMA_v2.md` and per-package `DESIGN.md`.
