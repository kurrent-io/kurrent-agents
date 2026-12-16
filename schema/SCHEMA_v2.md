# Kurrent Agent Event Schema v2

This document describes the shared event vocabulary for Google ADK, Microsoft Agent Framework, Strands, OpenAI Agents, Claude Agent SDK and kcap (Capacitor). It extends [v1](./SCHEMA.md). The [Protobuf definitions](./proto/kurrent/agent/v2/) define the wire shapes. The [fixtures](./fixtures/) exercise them in Python and .NET. [Client histories](./fixtures/README.md#from-client-input-to-shared-events) pair transcript, rollout and trajectory inputs with proposed canonical payloads. See the [delayed search](./fixtures/histories/codex-search-resume.json) and [resumed trajectory](./fixtures/histories/antigravity-resumed-trajectory.json) for examples of input boundaries that differ from event boundaries.

**Draft revision for package 0.6.0.** The new messages and fields are additive within schema v2. Sections marked **Proposed for kcap** describe producer and replay behaviour that requires adoption in kcap. No deployment can assume that an older writer captured this evidence. See §9 for compatibility.

---

## 1. What's new in v2

1. **`AssistantThinkingGenerated`** — promoted from reserved. Reasoning-token output is now standard across Claude, Gemini, o-series, DeepSeek R1 — no longer a Claude-specific concern. (§3.2)
2. **`InterruptIssued` / `InterruptResolved`** — promoted from reserved, made load-bearing. Unified model for mid-turn human-in-the-loop: Claude Code permission prompts, Strands `Interrupt`, ADK `requested_tool_confirmations`, and generic approval gates. (§3.3)
3. **Session chaining** — new `previous_session_id` field on `SessionStarted`, and a canonical `SessionContinuedAs` event. Resume/fork/continue is universal. (§3.1)
4. **Subagent stream convention** — `AgentSubsession-{parent_session_id}-{agent_id}` replaces the v1 `AgentSession-{id}__{subpath}` name-mangling. New canonical `SubagentStarted` / `SubagentCompleted` events. (§2, §3.5)
5. **`extensions.claude_code`** — new documented extension slug for Capacitor and for the Claude Agent SDK integration. Carries coding-agent-specific fields (cwd, git branch, repo/PR, plan content, permission tool_input, etc.). (§5.3)
6. **Capacitor-owned streams** admitted as framework-specific streams ignored by non-owners, same pattern as ADK's `AppState-` / `UserState-`. (§2.2)
7. **Hosted-agent runtime** as a distinct non-canonical concern. `AgentRun-{agent_id}` streams model daemon-managed CLI processes — orthogonal to the conversational session model, with late-bound `session_id` linking. (§2.3)
8. **`ToolCallInfo.tool_kind`** — new optional field carrying a vendor-neutral classification of what a tool call does, drawn from ACP's `ToolKind` vocabulary. Lets a consumer read one closed set instead of maintaining a per-vendor tool-name table. Absent stays distinguishable from `other`. (§3.4.1)

This revision adds decision evidence to interrupts (§3.3), ordered tool operations, progress, outcomes and amendments (§3.4), skill inventories and exposure (§3.4.7), and targeted usage (§3.6). The existing event names and fields retain their meanings. A reader can display the conversation while skipping an unfamiliar event. Computing a total or answering who authorised an action requires understanding all the relevant evidence.

---

## 2. Stream layout

### 2.1 Shared streams (all integrations)

| Stream | Category | Purpose |
|---|---|---|
| `AgentSession-{session_id}` | `AgentSession` | Durable conversation, including interrupt requests and their resolutions. |
| `AgentSubsession-{parent_session_id}-{agent_id}` | `AgentSubsession` | **New in v2.** Subagent conversation stream. Replaces the v1 `AgentSession-{id}__{normalised_subpath}` convention. |
| `AgentMemory-{app_name}-{user_id}` | `AgentMemory` | Retained facts, per-app per-user. |
| `AgentArtifact-{artifact_id}` | `AgentArtifact` | Versions of one artifact with a stable UUID. |
| `AgentArtifact-{scope}-{filename}` | `AgentArtifact` | Versions identified by a scoped filename, including Google ADK. |
| `EvalRun-{run_id}` | `EvalRun` | Eval scores and completion. |

### 2.2 Framework-specific streams (ignored by non-owners)

v1 entries unchanged. New in v2:

| Stream | Owner | Purpose |
|---|---|---|
| `AppState-{app_name}` | ADK | App-scoped state. |
| `UserState-{app_name}-{user_id}` | ADK | User-scoped state. |
| `Credentials-{app_name}-{user_id}` | ADK | Tool OAuth credentials. Payload is a base64-encoded, cipher-self-describing wire blob (see `google-adk/python/DESIGN.md` §7.4 — recommended cipher is AES-256-GCM with AAD binding). |
| `WorkflowCheckpoint-{id}` | AFW | Workflow superstep checkpoints. |
| `GroupChat-{id}` | AFW | Multi-agent group-chat turn history. |
| `MetaSession-{slug}` | Capacitor | **New in v2.** Human-readable grouping across chained sessions. Aggregation only; no canonical replay semantics. |
| `User-{owner_id}` | Capacitor | **New in v2.** Per-user index of owned sessions. |
| `AgentRun-{agent_id}` | kcap | Hosted-agent lifecycle (§2.3). |
| `HostedAgentInput-{agent_id}` | kcap | Operational input delivery and legacy attribution (§9). |

See §4 for the exceptions that share a session stream, including session visibility markers.

### 2.3 Hosted-agent runtime streams (kcap, non-canonical)

A daemon can start a harness before it knows the session ID. `AgentRun-{agent_id}` records process starts, heartbeats and stops (§4.2). A hosted agent can have several runs. A session can outlive a run, resume in a different process or have no hosted agent at all. A hosted agent ID and a subagent ID identify different things.

**Proposed for kcap.** A deployment chooses how long to retain completed runs. The root `AgentSession` must answer what was proposed, who answered, when and with what outcome, to the extent captured. It must do so without looking up a run, a hosted input record or an active broker. Keep the proposal, answer and attribution together in session history (§3.3). A run may carry a reference for live delivery and recovery.

For a nested `AgentSubsession`, the enclosing root also carries its decision evidence. A separately recorded session retains its own `AgentSession` when a link to a parent is discovered later (§3.5). A reader auditing several linked sessions follows their durable links. No audit requires runtime retention. See §9 for the conditions on pruning old data.

### 2.4 Identifier conventions for stream names

All components of canonical stream names (`session_id`, `parent_session_id`, `agent_id`, `app_name`, `user_id`, `scope`, `filename`, `run_id`) MUST follow these rules. Framework-specific streams SHOULD follow them where applicable. Use the shared stream-name builders and validate the inputs where the builder does not.

**Character set.** ASCII `[A-Za-z0-9._-]+`, max 128 bytes per component. Producers MUST reject or URL-encode anything outside that set.

**GUID-shaped values.** When a component value parses as a UUID/GUID, producers MUST emit it in **lowercase, dashless** form (the .NET `"N"` format, e.g. `8d77fd28fda0485f9ae18ee9c7fc3751`). Readers MUST also accept the hyphenated `"D"` form as a legacy-compat fallback (matches Capacitor's `SessionStreamCandidates`). Lowercase only — case-sensitivity differences between writers would split a single conversation across two streams.

**Non-GUID values.** Used verbatim after the character-set check. Case-preserved.

**Compound suffix separators.** Where a stream name has two components joined by `-` (e.g. `AgentSubsession-{parent_session_id}-{agent_id}`, `AgentMemory-{app_name}-{user_id}`), the separator is a single `-`. Neither component may begin or end with `-`. Inner `-` characters within a component are permitted (so `agent_id = "sub-research-x9k2"` is valid). Cross-framework consumers SHOULD identify a subsession via the `SubagentStarted.subsession_stream` event payload field rather than parsing stream names back into components.

### 2.5 Order and identity

Stream revision gives the durable append order within one stream. `message_index` describes the writer's conversation order. Neither establishes causality across writers. A request can be resolved before the corresponding tool call reaches the store. Preserve occurrence times and use explicit references to join the records. Never reorder stored events to repair their presentation.

**Proposed for kcap.** A recorder orders a session's root and child events locally. Each retains its logical source, stable event ID and run identity. The server routes them to their canonical streams and can append independent facts such as a live approval. A recording position belongs to that recording alone. A server revision cannot acknowledge local progress. Storage engines, source cursors, transport frames and acknowledgements stay outside the shared event schema.

Deduplicate by session, source and event ID before applying effects. Retrying the same fact must preserve its identity. Conflicting content for that identity requires reconciliation. A server append and a recording position can refer to the same fact without a second logical event.

---

## 3. Canonical events

Fields from v1 §3 carry over unless specified here.

### 3.1 `SessionStarted` (extended)

`previous_session_id` links a successor session to its predecessor.

| Field | Type | Req | Since | Notes |
|---|---|---|---|---|
| `app_name` | string? | no | v1 | |
| `agent_name` | string? | no | v1 | |
| `model` | string? | no | v1 | |
| `tenant_id` | string? | no | v1 | |
| `user_id` | string? | no | v1 | |
| `agent_config` | `AgentConfig`? | no | v1 | |
| `previous_session_id` | string? | no | **v2** | Prior session this session resumes or forks from. Readers can follow this link across session boundaries. |
| `timestamp` | datetime | yes | v1 | |

**New canonical event:** `SessionContinuedAs`

| Field | Type | Req |
|---|---|---|
| `next_session_id` | string | yes |
| `reason` | string? | no |
| `timestamp` | datetime | yes |

When a continuation creates a **different session**, the predecessor can point forward via `SessionContinuedAs` and the successor back via `previous_session_id`. A fork need not end the predecessor.

**Proposed for kcap.** A resume of the same session preserves its ID and stream. Keep the process incarnation on start, resume and end observations. A late end from an earlier incarnation closes only that run. `SessionEnded` describes a logical session boundary. A daemon stopping or a transport disconnect alone cannot establish it.

### 3.2 `AssistantThinkingGenerated` (new, promoted from reserved)

Assistant-authored reasoning output, distinct from final answer text. Emitted when a model produces reasoning tokens (Claude extended thinking, o-series, Gemini thinking, R1).

| Field | Type | Req | Notes |
|---|---|---|---|
| `content` | string? | no | Plaintext reasoning. Omitted when the content is encrypted or redacted. |
| `encrypted` | bool | no (default false) | True when the provider returned an opaque blob instead of plaintext reasoning. Observed in OpenAI o-series (encrypted reasoning returned to the caller). Claude (including Claude Code) returns plaintext thinking and sets this to `false`. Gemini thinking is plaintext. The opaque value, when present, goes in `extensions.{framework}.thinking.raw`. |
| `signature` | string? | no | Provider-supplied signature for verification. Populated by OpenAI o-series alongside encrypted content; absent for plaintext thinking. |
| `message_id`, `author_name`, `created_at`, `message_index`, `timestamp` | — | as v1 §3.2 | |

When available, use `reasoning_tokens` within the usage record (§3.6). A thinking event by itself does not imply a separate charge.

### 3.3 `InterruptIssued` / `InterruptResolved` (new, promoted from reserved)

An interrupt pauses work for permission, approval, input or authentication. Issuing and resolving it are separate facts. An approval records a decision. Execution and its outcome require their own evidence.

**`InterruptIssued`**

| Field | Type | Req | Notes |
|---|---|---|---|
| `request_id` | string | yes | Unique within the session and originating agent, stable on retry. Namespace reusable harness IDs by incarnation. |
| `kind` | string | yes | Open vocabulary including `permission`, `approval`, `input` and `auth`. |
| `tool_name` | string? | no | Name of a tool blocked by this request, if any. |
| `prompt` | string? | no | Question or message shown to the user. |
| `message_id` | string? | no | Carrier message if the framework embeds the request in a message. |
| `timestamp` | datetime | yes | Time of issue. |

| Field added in 0.6.0 | Type | Req | Notes |
|---|---|---|---|
| `call_id` | string | no | The tool invocation, when known. Independent of `request_id`. |
| `call_event_id`, `call_index` | string, uint32 | no | Together identify an exact call event and zero-based slot. Zero is a valid index. |
| `proposed_arguments` | object | no | Capture-approved arguments at the time of the request. Preserve an explicit empty object. |
| `questions` | `InterruptQuestion[]` | no | Structured questions in presentation order. |
| `agent_id` | string | no | Originating subagent, including on the root copy. Omit for root requests. |
| `evidence_limited` | bool | no | True if capture policy or limits withheld part of the proposal. |

Existing integrations also use `extensions.<slug>.interrupt.proposed_call`. For example, the following fragment uses the Microsoft Agent Framework convention.

```json
{
  "extensions": {
    "afw": {
      "interrupt": {
        "proposed_call": { "id": "c7", "name": "read_file", "arguments": { "path": "a.cs" } }
      }
    }
  }
}
```

Keep reading existing representations, including `extensions.claude_code.permission` (§5.3) and `extensions.acp`. Never persist credentials as challenge or response data.

**`InterruptResolved`**

| Field | Type | Req | Notes |
|---|---|---|---|
| `request_id` | string | yes | Matches the request within its session and originating agent scope. |
| `outcome` | string | yes | Open vocabulary including `allow`, `allow_once`, `allow_always`, `deny`, `cancel`, `answered` and `timeout`. |
| `response` | string? | no | Free text, selected answer or rationale. |
| `message_id` | string? | no | Carrier message, if present. |
| `timestamp` | datetime | yes | Time of resolution. |

| Field added in 0.6.0 | Type | Req | Notes |
|---|---|---|---|
| `responder_id` | string | no | Stable, authority-qualified principal ID when authenticated. |
| `decision_source` | string | no | Open vocabulary including `remote_user`, `local_user`, `policy`, `system` and `timeout`. |
| `updated_arguments` | object | no | Full effective arguments supplied by the approval. An empty object replaces all original arguments. Compare with the proposal to determine whether they changed. |
| `answers` | `InterruptAnswer[]` | no | Structured selections and free text. |
| `agent_id` | string | no | Same originating subagent as on the request. |
| `evidence_limited` | bool | no | True if any response evidence was withheld or truncated. |

Readers preserve unfamiliar kinds, sources and outcomes. An unknown outcome gives no evidence of approval. Prefer the typed fields when present. Legacy extensions can fill gaps. Conflicting evidence must remain visible as a discrepancy.

#### 3.3.1 Request identity and tool correlation

Match the pair by request identity. A call may have multiple gates. A question may have no call at all. A tool name, nearby timestamp, message position or shared dispatch cannot identify which invocation a person approved.

| Producer | Existing correlation convention |
|---|---|
| Microsoft Agent Framework | The post-hoc gate uses the function call ID as `request_id`. |
| Strands | A tool approval uses the model's `toolUseId`. |
| OpenAI Agents | MCP approval responses refer to the approval request item's ID. |
| kcap | A live request may have an independent ID before any call is recorded. |

For integrations using the v2 post-hoc convention, an allowed gate's `request_id` MUST equal the matching `ToolCallInfo.call_id`. Use independent request IDs for multiple gates on a single call. Elsewhere a matching string alone is insufficient. Link to a known call explicitly, scoped to the originating conversation. If an ID is reused, identify the occurrence by event ID and slot (§3.4.2) or leave the link unresolved. A denied request remains auditable even if no tool event ever arrives.

#### 3.3.2 Decision evidence

Use `tool_name` and `proposed_arguments` for the action as presented. Preserve that snapshot even if the user edits the input. Use `updated_arguments` for an explicitly supplied approved snapshot. Omit it when replay only inherited the request arguments. Neither is proof that the tool ran. For an elicitation, a single free-text prompt and response can use `prompt` and `response`. For structured input use the following [value types](./proto/kurrent/agent/v2/value_types.proto).

| Type | Fields | Matching rule |
|---|---|---|
| `InterruptQuestion` | `id`, `prompt`, `options[]`, `multi_select` | Unique ID within the request. Omitted `multi_select` allows at most one selection. |
| `InterruptOption` | `id`, `label`, optional `description` | Unique ID within the question, independent of label or position. |
| `InterruptAnswer` | `question_id`, `option_ids[]`, optional `text` | One per answered question. Every selected ID identifies an offered option in that question. |

Apply redaction and size limits before storing either side. An absent field may be unknown. `evidence_limited` marks a known omission and does not authorise retrieval from a less restricted source. A local answer can have an unknown actor. Never infer the responder from the session owner, uploader or daemon account. Only the authenticating authority can attest a responder. Treat an imported assertion as such and retain its provenance.

#### 3.3.3 Proposed for kcap · live delivery

1. Bind the live request to an authorised session and run independently of transcript progress. Persist `InterruptIssued` in the root when the request is accepted. Include enough evidence to present it before any transcript arrives. For a nested subsession, append each fact atomically to its root and child with the same logical identity. A separately recorded session always uses its own root.
2. Deliver the prompt through the live control path. Accept one resolution for that request and incarnation. Persist it in session history before acknowledging the decision and make retries idempotent. Reject conflicting or stale answers. An optional run record tracks delivery. Use the same request identity on redelivery so a lost reply cannot authorise a second execution.
3. Reconcile transcript observations with the live pair by stable identity. If the harness supplies two unrelated IDs, record the mapping when both are known. Preserve unmatched evidence without inventing a link or opening another prompt. A transcript-only import can record historical requests and outcomes with their actual provenance. Imported evidence cannot replace a decision attested by the live handler.

The control path can proceed while transcript replication is disconnected or processing earlier events. The live connection itself must be available for remote interaction. Neither import nor replay can notify a user, answer a live request or execute a tool. A historical unresolved request alone cannot establish that a process is still waiting.

### 3.4 Conversation events

`AssistantToolCallsGenerated.tool_calls` contains one `ToolCallInfo` per invocation. Each invocation can request several operations. A pipeline with two operations and one result still has one call ID. Two independent invocations in the same assistant message have two call IDs.

| `ToolCallInfo` field | Type | Req | Meaning |
|---|---|---|---|
| `call_id` | string | yes | Correlates the invocation with progress, interrupts when linked, and its result. |
| `tool_name` | string | yes | Recorded name, preserved for inspection and replay. |
| `arguments` | object | no | Original arguments subject to capture policy. An empty object remains `{}`. |
| `tool_kind` | string | no | Single ACP classification for the whole call (§3.4.1). |
| `invocation` | `ToolInvocation` | no | How the operation was requested, including the mechanism and references to inputs. |
| `operations` | `ToolOperation[]` | no | Ordered, repeatable descriptions of the requested work (§3.4.4). |
| `extensions` | map | no | Producer-specific detail for this call only (§5.4). |

#### 3.4.1 `tool_kind`

Use the [ACP](https://agentclientprotocol.com) `ToolKind` vocabulary for both the whole call and individual operations. Classify what the request asks for. A native file read and a literal `cat a.cs` both request a `read`, even if the harness reports the latter as `execute`. Keep the shell mechanism in `invocation.via` and the exact command in `arguments`. The original harness classification can go under its own extension slug when it differs.

| Value | Meaning |
|---|---|
| `read` | Reads a file or resource. |
| `edit` | Creates or modifies a file or resource. |
| `delete` | Removes a file or resource. |
| `move` | Moves or renames a file or resource. |
| `search` | Searches for files or content. |
| `execute` | Runs a command or script. |
| `think` | Internal reasoning or planning. |
| `fetch` | Retrieves external content (web, remote API). |
| `switch_mode` | Changes the agent's operating mode. |
| `other` | Classified, and none of the above. |

**Preserve the difference between absent and `other`.** Omit the field if no classification is available. Use `other` for a classified call outside the vocabulary, such as an opaque MCP invocation. Readers can display an unfamiliar token as `other` while retaining the recorded value. Never substitute an empty string.

Choose the whole-call kind conservatively so a reader that knows only this field gets a useful answer.

* A fully understood single operation uses its kind. Several operations of the same kind can use that kind. Preserve every occurrence in `operations`.
* A shell pipeline mixing reads and writes stays `execute`. A native multi-file patch that mixes edits, moves and deletes stays `edit`. Keep each constituent kind and target in request order. Never promote the first operation to describe a mixed call.
* If a shell command cannot be understood in full, use `execute` and omit uncertain operations. A script mentioning a file, a conditional invocation or a display title provides insufficient evidence. Do not execute code or inspect the filesystem to infer intent.
* Previously recorded calls retain their original fields and identities. A failed read is still a read. A requested edit cannot establish a change to disk. Permission checks always use the actual invocation and trusted policy inputs.

#### 3.4.2 Calls and results

A producer can append `AssistantToolCallsGenerated` as soon as it knows the calls. The `tool_calls` array preserves order. Each `ToolResultReceived` carries one `call_id` and can arrive independently. The optional `result` string retains the recorded body. There is no requirement to buffer a call until its result, approval or token counts arrive.

| Event | Fields added in 0.6.0 | Semantics |
|---|---|---|
| `ToolProgressReported` | `call_id`, optional `content`, `timestamp`, `extensions` | Nonterminal observation. Never closes a call or supersedes a result. |
| `ToolResultReceived` | Optional `outcome`, `origin` and `details` | Terminal response even when its outcome is unknown. |
| `ToolResultAmended` | `target_event_id`, optional `outcome` and `details`, `timestamp`, `extensions` | Additional evidence for a particular result in the same source. Never a second result. |

Use `succeeded`, `failed`, `denied`, `cancelled` or `unknown` for `outcome`. Use `reported` or `synthetic` for `origin`. Both are open strings. Absent or unfamiliar values convey no positive evidence of success. Preserve the original `result` and vendor detail. An interrupt can explain why a call is waiting or why no execution followed. It cannot stand in for a result.

Identify a call occurrence by session, root or child source, call event ID and zero-based slot. In source order associate a result with the single open call bearing that nonempty `call_id` in that scope. Hold references to out-of-order halves. A subsequent reuse of the ID after settlement starts a new occurrence. Keep ambiguous or missing halves unresolved. A partial page cannot establish that a call is unanswered.

#### 3.4.3 Amending a result

Append `ToolResultAmended` when late evidence such as an exit code clarifies a result. Its target is the original `ToolResultReceived` event ID, even when another amendment intervenes. Apply each amendment once in source order. Keep unresolved references until the target arrives. Reject a target of the wrong type or source.

Supply at least one outcome, detail or extension. In source order replace the effective outcome when present, replace each supplied top-level `details` field as a whole, and replace each supplied extension slug as a whole. For example, a late exit code leaves an earlier duration intact. A supplied `applied_changes` replaces the complete list. Preserve omitted values and all earlier records. An amendment cannot change identity, body, origin, decision evidence or charges, or create a result for a missing target.

#### 3.4.4 Requested operations

A [`ToolOperation`](./proto/kurrent/agent/v2/value_types.proto) carries its own `tool_kind` and at most one typed target. Use the following combinations. A kind may stand alone when the target is unavailable or inapplicable. Never manufacture a target to fill a field. Repeated targets and repeated kinds are meaningful. Neither operation order nor the number of operations proves execution order or creates additional calls, approvals, results or charges.

| Kind | Target | Normalisation |
|---|---|---|
| `read` | `file_read` | One recorded `path` per operation. Optional one-based `first_line` and line count `limit`. Omit ranges in unknown units. |
| `edit` | `file_change` | `op` is `write`, `create` or `edit` with a `path`. A write alone does not prove creation. |
| `delete` | `file_change` | `op: delete` and the path to remove. |
| `move` | `file_change` | `op: move` with source `path` and destination `to`. Only moves carry `to`. |
| `search` | `file_search` or `file_list` | Content search requires `query`. Enumeration omits it. Both can constrain `path` and filename `pattern`. |
| `search` | `web_search_query` or `tool_search_query` | Query text for a web search or tool discovery. Distinguish search from opening a URL. |
| `fetch` | `web_fetch_url` | The recorded URL. Omit when only an opaque reference exists. |
| `execute` | Usually none | Use invocation language and input references for commands and code. |
| `think` | None | An explicit reasoning tool. Model reasoning text has its own event. |
| `switch_mode` | `target_mode` | Requested mode when known. |
| `other` | `skill_name` | Explicit request for a named skill. A file read remains a read. See §3.4.7 for evidence of delivery. |
| `other` | `agent` | Requested `action` such as `spawn`, `message`, `list`, `wait`, `resume` or `close` with known target `agent_ids`. Only observed lifecycle events establish lineage. |
| `other` | `plan_update` | `action` such as `replace`, `create` or `update` with optional `task_id`. The plan body stays in arguments. |
| `read` | `media_path` | A request to view a media file. No claim about its contents. |
| `other` | `user_question` | A request to ask the user, with optional positive `question_count`. A correlated interrupt pair owns the actual decision. |

An absent or empty `operations` list means that no decomposition is available. The call itself remains visible. A producer that cannot describe all requested targets marks `invocation.partial` when it returns a subset. A partial list must never turn a potentially mutating command into a read.

**Invocation.** `via` names a mechanism such as `native`, `shell`, `code`, `mcp` or `other`. Optional `actor` (`agent` or `user`), `language` and `working_directory` record known context. `mcp` identifies a protocol endpoint (§3.4.6), even when the call has a more specific operation. Never infer an endpoint from ambiguous underscores in a tool name.

**Large inputs.** Producers may omit `invocation.inputs` entirely. Use it to identify a command, code, patch, before/after text, content or prompt without copying it. Each `ToolInputRef` has a `role` and an `argument_pointer`. This is a JSON Pointer rooted strictly in this call's visible `arguments`. For instance, `/edits/0/oldText` selects the first edit's original text. Escape `~` as `~0` and `/` as `~1` within a key. The optional zero-based `operation_index` selects an operation. Omit it for the entire invocation. Resolve only after access filtering and preserve argv boundaries. Invalid or unavailable references convey no text.

#### 3.4.5 Result details

`ToolResultReceived.details` and `ToolResultAmended.details` share `ToolResultDetails`. Each field is optional. Zero remains distinct from unknown.

| Field | Meaning |
|---|---|
| `exit_code`, `duration_ms` | Signed process exit code and elapsed milliseconds when reported. |
| `lines`, `matches` | Reported line and match counts. |
| `output_truncated`, `partial` | The captured body was cut, or the structured description omits information, respectively. |
| `mcp` | Explicit endpoint learned from the response. Do not overwrite a conflicting call identity. |
| `mcp_result` | Optional tool error flag, failure category and encoding of the existing result body (§3.4.6). |
| `applied_changes` | A `ToolFileChanges` object whose `items` are reported changes in the same shape as `file_change`. Omission means unknown. `{}` explicitly reports no changes. |

Keep the original `result`. A failed command can still have changed a file. Never copy requested changes into `applied_changes` without independent confirmation. Report the call's overall outcome even when individual effects remain unknown.

#### 3.4.6 Nested calls and endpoint identity

A script and a tool it actually invokes are distinct occurrences. Record an observed child as a normal call with its own result. When the harness supplies a reliable link, set `invocation.parent_call` to the enclosing call's `call_event_id` and zero-based `call_index`. Both fields are required together. Resolve within one source, reject cycles and out-of-range slots, and retain unresolved references on partial reads. A missing link means unknown nesting. Never infer parentage from proximity, a code fragment or a shared turn. A second view of the *same* occurrence contributes evidence to that occurrence. It creates no new call, approval or charge. Count script invocations and endpoint calls separately.

Use `invocation.mcp` for the endpoint known at request time. `details.mcp` carries identity learned on completion. Join only consistent evidence. Keep a conflict visible and withhold the disputed grouping key. An amendment carrying an endpoint must repeat the full corrected endpoint.

| Field | Meaning |
|---|---|
| `server`, `tool` | Retain the server alias and tool spelling as observed. For `tools/call`, require both. A missing method on a legacy pair means a tool call. |
| `method`, `resource_uri`, `prompt_name` | For `resources/read` record the URI. For `prompts/get` record the prompt name. `resources/list` and `prompts/list` need neither. Omit `tool` on these methods. A returned resource link alone is no read. |
| `provenance` | `harness_reported` means a structured harness or recognised bridge field supplied identity. `name_parsed` means an unambiguous qualified name. Omission means unknown. A report makes no claim about the authenticity of the remote service. |
| `server_key` | Optional stable identifier from a versioned integration registry and a verified binding in the recording environment. Resolve aliases at capture. Omit for a parsed name alone, unknown configuration or collisions. Never derive by punctuation folding or plugin prefix stripping. |
| `read_only_hint` | Optional reported annotation. False, true and absent are distinct. No annotation, alias, recorded provenance or grouping key grants permission. |

Use generic operations where the endpoint contract warrants them. Keep application catalogues and business identifiers out of the shared vocabulary. Plugin and environment IDs belong to the producer extension. Apply visibility and redaction to the alias, arguments, URI, result and all derived fields.

For a [CallToolResult](https://modelcontextprotocol.io/specification/2025-11-25/server/tools), preserve the permitted object once as JSON in `result` with `details.mcp_result.body_format = call_tool_result`. Retain ordered content (including `resource` and `resource_link`) and `structuredContent` when present. Never dereference links during replay. For plain text or an incomplete JSON fragment omit the marker. Flag omitted content or truncation. Preserve the original response when a later amendment adds evidence.

Map an explicit `isError` to `mcp_result.is_error`. A true value means `outcome = failed` and `error_kind = tool` even on a successful transport. Use `protocol` for a reported JSON-RPC error and `transport` for a reported connection failure. Neither supplies an `is_error` flag. An unclassified failure can omit the kind. Missing error data alone cannot establish success. Use the common `duration_ms` for elapsed time. As for other details, replace `mcp_result` as a whole on amendment.

#### 3.4.7 Skill availability and exposure

Record these events in the originating session or subsession. Both can carry a source-local `turn_id`, observation `timestamp` and `extensions`. Preserve the observation boundary on replay. A child needs its own evidence.

| Event | Required evidence | Interpretation |
|---|---|---|
| `SkillsAvailable` | `basis`, `coverage` and a set of `skills` | A snapshot at discovery or a change of inventory. `materialized` records files present, `discoverable` records a harness-visible catalogue and `offered` records the set actually offered for the named turn. |
| `SkillLoaded` | `skill`, `evidence`, `confidence` and a source reference | An observation that instructions reached the agent, or a separately labelled inference. Reference the supporting canonical `source_event_id` when present and the originating `call` by event and slot when applicable. For a source-only injection preserve its native record identity in provenance. |

Each `SkillIdentity` has a name or a managed `doc_id`. Include the known `slug`, positive integer `version` and `content_hash` at capture. Do not copy instruction bodies, absolute paths or today's version into these records. Keep different versions separate and leave ambiguous identities unattributed.

A snapshot supersedes only its own basis in the same source and discovery epoch. It takes effect from the recorded boundary, never retroactively. Turn offers expire with the turn. Reset visibility on a new discovery epoch, including a fresh harness launch. `coverage = complete` with no entries reports an observed empty set. `partial` establishes only the listed positives. Missing, stale or incomplete evidence cannot establish absence. A local ledger alone only supports `materialized`. When visibility becomes unknown, emit a partial snapshot with no entries for that basis. Reference a matching snapshot by `availability_event_id` when known. Require matching source, interval and skill identity. A load without a snapshot is still useful evidence.

Use `evidence` values `native`, `injected`, `harness_report` or `file_read`. Use `confidence = confirmed` for observed delivery, including a successful native response that supplies instructions or typed skill injection. Use `inferred` for a matched read or indirect signal with evidence of delivery. Intent, a failed call, a mention, a catalogue entry and an unexecuted shell operand are insufficient. Record attempted native calls with `operations[].skill_name`. They retain normal result semantics. Never manufacture a tool call for an injection.

Deduplicate observations by stable source identity. Count activation once per source, turn and skill version, preferring confirmed evidence. Report distinct sessions separately. Never sum a native call and its load, infer relevance from availability or infer adherence or benefit from delivery. Use a consistent observed population for rates and report unknown coverage separately. Evaluation owns relevance and effectiveness.

### 3.5 Subagents (new)

A subagent recorded within its parent's session has its own `AgentSubsession-{parent_session_id}-{agent_id}` stream. Its parent records the subagent lifecycle.

**`SubagentStarted`** (written **atomically to BOTH** the parent `AgentSession-` stream and the `AgentSubsession-` stream via `multi_append`)

| Field | Type | Req | Notes |
|---|---|---|---|
| `agent_id` | string | yes | Opaque, producer-chosen, unique-per-invocation. Recommended shape: `{role_slug}-{short_unique}`. Must satisfy §2.4 character set. |
| `agent_type` | string? | no | Producer-defined role/category string; opaque to canonical readers. Examples: `research`, `code-reviewer`, `general-purpose`, `TriageAgent`. |
| `prompt` | string? | no | |
| `subsession_stream` | string? | no | Full stream name, for reader convenience. |
| `timestamp` | datetime | yes | |

The dual-stream write lets a reader landing on the subsession stream learn its lifecycle without joining back to the parent (Capacitor's trace-tree projector and per-agent eval queries depend on this). The two appends MUST happen in a single `multi_append` call — partial states (parent marker without subsession marker) are not a supported reader state.

**`SubagentCompleted`** (written **atomically to BOTH** the parent `AgentSession-` stream and the `AgentSubsession-` stream via `multi_append`)

| Field | Type | Req | Notes |
|---|---|---|---|
| `agent_id` | string | yes | Same value as on the matching `SubagentStarted`. |
| `outcome` | string? | no | `"success"`, `"error"`, or `"cancelled"`. |
| `summary` | string? | no | Free-text rationale; producers MAY truncate. |
| `timestamp` | datetime | yes | |

Subagent streams carry the full canonical vocabulary (`UserMessageReceived`, `AssistantTextGenerated`, ...). They do **not** carry their own `SessionStarted` / `SessionEnded` — the parent's `SubagentStarted` / `SubagentCompleted` events fulfil that role.

The v1 `AgentSession-{id}__{normalised_subpath}` convention is deprecated. When reading both root and child, count a shared lifecycle or mirrored interrupt once.

**Proposed for kcap.** Some harnesses start a worker as an independent session and reveal the parent later. Keep its original `AgentSession`, lifecycle, event IDs, call scope and usage attribution. Record the relationship durably and idempotently so a reader can traverse it after runtime pruning. Apply each session's access rules on traversal. The link changes presentation only. It neither identifies a spawning tool call nor provides a result. Never reparent stored events or pair a worker's response with an identically named call in another session.

### 3.6 Usage

Integrations can use `$usage` metadata on assistant events when usage is available at write time. `AssistantTextGenerated`, `AssistantToolCallsGenerated` and `AssistantThinkingGenerated` can all carry it. A provider may report only one total for several events. Charge that total once. Missing usage means unknown.

The [`TokenUsage` message](./proto/kurrent/agent/v2/usage.proto) retains the v1 counters. Canonical Protobuf JSON represents its 64-bit counts as decimal strings, as in the [usage fixture](./fixtures/metadata/usage.json).

```json
{
  "input_tokens": "1507",
  "output_tokens": "203",
  "total_tokens": "1710",
  "cached_input_tokens": "0",
  "reasoning_tokens": "0",
  "model": "gemini-2.5-flash",
  "additional_counts": { "cache_creation_input_tokens": 40136 }
}
```

See [v1](./SCHEMA.md) §3.4.1 for provider mappings. Reserve `additional_counts` for counters with no canonical field.

#### 3.6.1 `UsageApplied`

A provider may report usage for a whole response after its events have committed. Append one `UsageApplied` to attribute that charge without changing existing events. The stable event ID identifies the attribution within the originating conversation. Use one representation per charge, either `$usage` metadata or `UsageApplied`. Preserve the original event ID through export, import and replication.

| Field | Type | Req | Notes |
|---|---|---|---|
| `anchor_event_id` | string | yes | Stable member used to correlate the response. Must occur in `targets`. |
| `usage` | `TokenUsage` | yes | Counts and model using the same vocabulary as `$usage`. |
| `targets` | `UsageAttributionTarget[]` | yes | Distinct assistant events within this source. Each has `event_id` and an explicit `is_echo` flag. |
| `timestamp` | datetime | yes | Time of observation. |
| `extensions` | map | no | Additional provider evidence. |

Exactly one target has `is_echo = false`. It owns the charge. Echoes can display the same counts without contributing them again. The anchor can itself be an echo. Apply the charge once by attribution identity and retain unresolved references until their targets arrive. Flag invalid references or contradictory data. Never infer duplicate charges from equal numbers.

For example, [this fixture](./fixtures/events/UsageApplied.json) anchors the response on thinking, charges the text and echoes it on the tool calls. The total is 1,710 tokens whether the attribution arrives before the text, after the results, or twice following a retry.

**Proposed for kcap.** Use `UsageApplied` consistently for attributable charges under the new recording contract, even if tokens arrive before the first upload. Keep inline and backfill readers for older sessions. Transport boundaries cannot decide how a charge is represented.

### 3.7 Memory, artifacts and evaluation

`FactRetained`, `EvalRunStarted`, `TurnScored` and `EvalRunCompleted` follow v1 §3.5–§3.7. `SessionScored` adds session-level evaluation.

#### `ArtifactVersionCreated`

An artifact can outlive its publishing session. Append one event per published
version, including when a new version reuses the same bytes. For an artifact
with a stable UUID, use `AgentArtifact-{artifact_id}` and include that same
lowercase, dashless UUID in every event. A rename leaves the stream alone.
Keep the existing scope and filename key for stores where the filename is the
identity. An ID-only suffix has no dash, so the two address forms are disjoint.

| Field | Meaning |
|---|---|
| `version`, `created_at` | Required zero-based, increasing version and UTC publication timestamp. |
| `artifact_id`, `filename` | Stable UUID for ID-addressed streams and optional filename at publication. |
| `mime_type` | Optional content type, including any charset. |
| `inline_bytes` | Exact payload, base64 in JSON. An explicitly empty value represents a zero-byte file. |
| `canonical_uri` | Opaque reference pinned to one immutable version of the content. |
| `sha256`, `size_bytes` | Optional lowercase SHA-256 hex digest and unsigned byte count of the original content. Protobuf JSON writes the count as a decimal string. |
| `published_by`, `published_from_session_id` | Optional publisher and originating session identifiers. Omit either when unknown. |
| `custom_metadata`, `extensions` | Caller metadata and integration-specific data, respectively. |

Write exactly one of `inline_bytes` and a nonblank `canonical_uri`. Both
shared JSON writers check field presence, digest syntax and inline integrity
when supplied. The storage adapter must pin external references and check
integrity on retrieval. Never persist temporary signed URLs or credentials.
A reference conveys no access rights. Resolve under current authorization
and respect deletion and takedown.

Readers accept older events without the additional fields. For older ADK
records containing inline bytes and a synthetic `kurrentdb+stream://` URI,
use the bytes. Omit the synthetic URI when writing a new event.

**Proposed mapping for kcap Pages.** Keep `Artefact-{id}` as the source of
page lifecycle events. Project only `ArtefactVersionPublished` into the
canonical version history. Map the page ID to `artifact_id`, publication
version `n` to `version = n - 1`, `published_at` to `created_at` and
`content_type` to `mime_type`. Copy `sha256`, `size_bytes`, `published_by`
and `published_from_session_id`. The digest covers the stored UTF-8 HTML
before presentation changes.

For example, page version 8 is canonical version 7. A private resolver could
use `urn:example:kcap:page:68d2bcb7e2c84acc8becd5427f04e443:version:8`
as its reference and locate the original bytes in
`ArtefactContent-{id}-{sha256}`. This example defines no public endpoint.
Leave page titles, sharing, grants and lifecycle decisions with Pages. The
canonical view needs neither a copy of the HTML nor a second write on publish.

#### `SessionScored`

Emitted once per `(session, evaluation metric)` by a session-level eval runner. Sibling to `TurnScored` for evaluators that score the whole session as a unit (e.g. "did the agent stay on plan?", "were destructive operations justified?") rather than per turn.

Fields:

* `session_id` — the session being evaluated.
* `score` — numeric value with the same `value_missing` convention as `TurnScored`. `0` with `extensions.afw.eval.value_missing = true` when the metric has no numeric meaning (`StringMetric`, or `NumericMetric` with null `Value`).
* `score_label` — metric name. Mirrors `TurnScored.score_label`.
* `reason` — human-readable rationale.
* `timestamp` — emission time.
* `extensions` — framework-specific envelope. `metric_kind`, `is_aggregable`, `interpretation`, `diagnostics`, `string_value` all live under `extensions.afw.eval.*` exactly like `TurnScored`.

A single eval run emits either `TurnScored` events (per-turn evaluator) or `SessionScored` events (session-level evaluator), never mixed.

---

## 4. Framework-specific events

### 4.1 Session and membership events

In addition to v1 §4, Capacitor owns the following events.

| Event type | Owner | Stream | Purpose |
|---|---|---|---|
| `SessionVisibilitySet` | Capacitor | `AgentSession-` | Access-control change for a session. |
| `SessionVisibilityReset` | Capacitor | `AgentSession-` | Revert visibility to default. |
| `MetaSessionMembershipAdded` | Capacitor | `MetaSession-` | Link a session into a meta-session. |

Non-owners skip these event types on read and must not emit them.

### 4.2 Hosted-agent runtime events (Capacitor, on `AgentRun-` streams)

All written to `AgentRun-{agent_id}`, **not** to any session stream. Non-owners do not read these streams.

| Event | Fields | Notes |
|---|---|---|
| `AgentRunStarted` | `prompt?`, `model?`, `effort?`, `repo_path?`, `worktree_path?`, `session_id?`, `timestamp` | Process spawn. `session_id` is typically null on start; populated later via heartbeat. |
| `AgentRunHeartbeat` | `session_id?`, `stats?`, `timestamp` | ~30s cadence while the daemon process is alive. `stats` is an opaque record (`AgentRunStats`). |
| `AgentRunStopped` | `reason?`, `stats?`, `timestamp` | Process exit (graceful, crash, user-cancel). |

Paths, effort and other launch details belong to this runtime vocabulary. The same distinction applies to hosted input delivery records. Neither is the permanent record of a decision (§3.3).

---

## 5. Extensions

### 5.1 Extension-envelope semantics

Each event and each `ToolCallInfo` has an `extensions` map from a slug to a JSON object (`google.protobuf.Struct`). Writers use a slug they own. Readers preserve unknown blocks when forwarding events. Apply the same capture, redaction and access rules to derived values and originals.

### 5.2 Documented extension slugs

| Slug | Owner | Since |
|---|---|---|
| `adk` | Google ADK integration | v1 |
| `afw` | Microsoft Agent Framework (.NET + Python) | v1 |
| `strands` | Strands integration | v1 |
| `openai` | OpenAI Agents integration | v1 |
| `claude_sdk` | Claude Agent SDK integration (verbatim entries) | v1 |
| `claude_code` | Claude Code details | v2 |
| `acp` | Agent Client Protocol interaction details in kcap | v2 |

Additional slugs do not need registration.

### 5.3 `extensions.claude_code` field catalogue

Coding-agent-specific fields that used to live directly on Capacitor's event types in v1-era Capacitor. In v2 they are all under `extensions.claude_code`.

On `SessionStarted`:
```json
{
  "claude_code": {
    "cwd": "/Users/alice/dev/example",
    "home_dir": "/Users/alice",
    "transcript_path": "/Users/alice/.claude/projects/-Users-alice-dev-example/conversation.jsonl",
    "source": "cli",
    "version": "2.0.1",
    "git_branch": "main",
    "git_user_name": "Alice Example",
    "git_user_email": "alice@example.com",
    "is_sidechain": false,
    "plan_content": "## Goal\n...",
    "owner_github_id": 123456,
    "repo": {
      "owner": "example",
      "name": "example",
      "branch": "main",
      "pr_number": 42,
      "pr_title": "...",
      "pr_url": "https://example.com/example/example/pull/42"
    }
  }
}
```

On `SubagentStarted`:
```json
{
  "claude_code": {
    "repo_path": "/Users/alice/dev/example",
    "worktree_path": "/Users/alice/dev/example-wt-42",
    "effort": "medium"
  }
}
```

On `InterruptIssued` with `kind=permission`:
```json
{
  "claude_code": {
    "permission": {
      "tool_input": { "command": "rm -rf /tmp/foo", "timeout": 5000 },
      "rule_id": "bash:rm",
      "suggestion_type": "once"
    }
  }
}
```

On `InterruptResolved`:
```json
{
  "claude_code": {
    "permission": {
      "behavior": "allow",
      "updated_tool_input": null
    }
  }
}
```

On `ToolResultReceived` for coding-specific tools:
```json
{
  "claude_code": {
    "file_path": "src/foo.py",
    "line_range": [10, 42]
  }
}
```

This is a non-exhaustive catalogue. Adding fields under `extensions.claude_code.*` is non-breaking within v2. Removing or renaming is breaking.

### 5.4 What belongs in a tool extension

A reader should understand the operation without knowing the harness. Put a deviation specific to one call under `tool_calls[i].extensions.<slug>`. Reserve the event's `extensions` for details that describe the whole event. Examples include native IDs, a differing native classification, provider-specific flags or tentative hints from code inspection. Keep ordinary operation data in the typed fields. A second array of descriptions aligned by call index is unnecessary.

These examples show two different commands. In the first case, the same `file_read` target and kind apply to a native `Read(file_path="a.cs")`, an OpenCode `read(filePath="a.cs")` or the shell invocation below.

```json
{
  "call_id": "c7",
  "tool_name": "Bash",
  "tool_kind": "read",
  "arguments": { "command": "cat a.cs" },
  "invocation": {
    "via": "shell",
    "inputs": [{ "role": "command", "argument_pointer": "/command" }]
  },
  "operations": [
    { "tool_kind": "read", "file_read": { "path": "a.cs" } }
  ]
}
```

For a fully recognised literal pipeline, the writer can identify both targets. The legacy whole-call kind preserves the fact that this command can write. The list retains the order of the request, even though pipeline processes can run concurrently.

```json
{
  "call_id": "c8",
  "tool_name": "Bash",
  "tool_kind": "execute",
  "arguments": { "command": "cat a.cs | tee copy" },
  "invocation": {
    "via": "shell",
    "inputs": [{ "role": "command", "argument_pointer": "/command" }]
  },
  "operations": [
    { "tool_kind": "read", "file_read": { "path": "a.cs" } },
    { "tool_kind": "edit", "file_change": { "op": "write", "path": "copy" } }
  ]
}
```

A recogniser that only understands the first command must leave the second as `execute` without a decomposition. Even a complete interpretation cannot determine whether `copy` was actually written. The result records that information (§3.4.5).

**Proposed for kcap.** The earlier `extensions.kcap_tool` draft is unnecessary for new writers. If encountered, its validated call slot and result data can supply missing fields when unambiguous. Never shift an unmatched slot to another call. Typed fields take precedence. Treat `terminal: false` as progress, keep speculative script hints separate from requested operations and never use them as permission evidence.

---

## 6. Framework mappings (delta)

v1 §5.1 (AFW) and §5.2 (ADK) carry over.

### 6.1 kcap with Claude Code

| Observation | Canonical event(s) | Notes |
|---|---|---|
| User text | `UserMessageReceived` | |
| Assistant text | `AssistantTextGenerated` | May accompany calls or thinking. |
| Assistant `tool_use` blocks | `AssistantToolCallsGenerated` | Preserve each block's `id` as `ToolCallInfo.call_id`. |
| Assistant thinking | `AssistantThinkingGenerated` | Preserve permitted content separately. |
| User `tool_result` blocks | `ToolResultReceived` | Preserve `tool_use_id` as `call_id`, one event per result. |
| Permission prompt or elicitation | `InterruptIssued` and, when known, `InterruptResolved` | `permission` or `input`. See §3.3 for reconciling live and recorded evidence. |
| Subagent start | `SubagentStarted` | Write to parent and child (§3.5). |
| Resume or continuation | Same session or linked successor | Check session identity first (§3.1). |

Keep Claude-specific context such as working directory and Git state under `extensions.claude_code`.

### 6.2 Claude Agent SDK integration

The [session store](../claude-agent-sdk/python/kurrent_claude_agent_sdk/session_store.py) mirrors opaque `ClaudeSDKEntry` events in `AgentSession` and `AgentSubsession` to preserve `load(append(entries)) == entries`. Its [read-side decomposer](../claude-agent-sdk/python/kurrent_claude_agent_sdk/decompose.py) provides canonical events on read. A kcap recording writes canonical facts directly. Replaying a verbatim transcript cannot recover a remote responder identity that the transcript never contained.

---

## 7. Deprecations

| Item | Status in v2 | Replacement |
|---|---|---|
| `TokenUsageRecorded` in session streams | Deprecated in v1 §3.4 | `$usage` metadata (§3.6) |
| Capacitor's `TokenUsageEvent` | Deprecated in v2 | `$usage` metadata (§3.6) |
| `AgentSession-{session_id}__{subpath}` subagent stream names | **Deprecated in v2** | `AgentSubsession-{parent_session_id}-{agent_id}` |
| Direct coding-agent fields on Capacitor canonical events (cwd, git_branch, repo_*, plan_content, tool_input on permission events) | **Deprecated in v2** | `extensions.claude_code.*` |

Writers should stop emitting deprecated forms. Readers must continue to accept them for v2's lifetime. `UsageApplied` binds a charge to explicit targets. It does not revive either uncorrelated usage event.

---

## 8. Non-portable features (updated from v1 §7)

Removed from this list in v2 (now canonical): thinking, permission/approval/input interrupts, subagent lifecycle, session chaining.

Still framework-specific:

- ADK LLM-driven agent transfer (`AgentTransferred`, v1 §4).
- ADK resumability of `LoopAgent` / `ParallelAgent` iterations (`actions.agent_state`, `actions.end_of_agent`).
- ADK rewind.
- ADK event compaction.
- AFW workflow checkpoints (`WorkflowCheckpoint-{id}`).
- AFW group chat (`GroupChat-{id}`).
- ADK app- and user-scoped state.
- ADK OAuth credentials.
- Cross-user / cross-app memory sharing.
- Capacitor visibility and access grants (`SessionVisibilitySet*`, `AccessGrant`).
- Capacitor meta-session aggregation (`MetaSession-`).
- Capacitor heartbeats (`AgentRunHeartbeat`).

---

## 9. Versioning and compatibility

Writers stamp `$schema_version = 2` on event metadata for the published v2 schema. Treat a missing version as v1 for legacy streams. The shared JSON readers tolerate unknown fields. A stricter ingress can reject them, and a tolerant reader can silently lose their meaning. Check capabilities before relying on new semantics.

| Change | What a pre-0.6 v2 reader can do | What needs agreement before rollout |
|---|---|---|
| Structured tool calls and results | Read existing names, arguments, whole-call kind and body | Admit typed fields and validate kinds, operation references and targets. Use §5.4 for producer-specific detail. |
| Complete interrupt audit | Read the pair, prompts and free-text responses | Deploy the additional evidence fields, validate responder authority and map control and transcript identities (§3.3). |
| Progress, result amendments and `UsageApplied` | Older readers can display the original response and inline usage | Upgrade readers and registries before depending on amended outcomes or exact totals. |
| Skill observations | Display original calls and results | Admit both new events. Bound rates to covered sources and avoid double-counting legacy calls. |
| Local recording and replication | Read the same canonical events after admission | Negotiate recording and delivery separately. Preserve source IDs, routing and run boundaries (§2.5). |

The 0.6.0 packages include the new types. Existing integration writers can adopt them independently. Negotiate strict ingest support before transmitting new fields or events. Deploy capable readers first and keep legacy sessions readable under the contract that recorded them. A kcap protocol revision does not change `$schema_version`. A reader that skipped an amendment or an attribution cannot claim an authoritative outcome or total. Protobuf enforces field types. Writers and admission handlers enforce reference scope, uniqueness, authorisation and the accounting rules in this document.

**Pruning existing runtime data.** A transcript reimport cannot reconstruct every live decision. Some kcap histories store responder identity separately in `HostedAgentInput`. Before pruning an operational stream, check all dependencies including projection rebuilds. Preserve any unique evidence in session history with its provenance or retain the source. Report gaps as unknown. A retention setting cannot supply missing evidence.

---

## 10. Design decisions

1. **Shared types.** [Protobuf](../docs/superpowers/specs/2026-04-27-protobuf-schema-design.md) generates Python and .NET types. Both use canonical JSON with the original snake_case names. Numbers in `google.protobuf.Struct` use double precision. Keep opaque identifiers as strings.
2. **Interrupt vocabulary.** Kinds and outcomes are open strings (§3.3).
3. **Run retention.** Deployments choose the retention period. The proposed audit guarantee constrains which evidence can live exclusively in a run (§2.3).
4. **Reasoning.** Opaque reasoning and signatures follow §3.2.
5. **Subagents.** Use explicit parent and child references (§3.5). Avoid inferring hierarchy from names.
6. **Transition.** Preserve known histories and test replay before retiring a reader (§9).

---

## 11. Proposed replay checks

Consider a tool call `c7` whose transcript upload is delayed. The server receives these facts in append order.

| Arrival | What the reader can establish |
|---|---|
| `InterruptIssued` for `r4` referencing `c7` | The request asks for approval of `cat a.cs`. The proposal is already available. |
| `InterruptResolved` for `r4` | The authenticated responder `u17` approved the request. Execution is still unknown. |
| `AssistantToolCallsGenerated` containing `c7` | A unique call in the same source can be linked to the decision. |
| `ToolProgressReported` for `c7` | The harness reported progress. No final result has arrived. |
| `ToolResultReceived` for `c7` | A terminal response arrived with an unknown outcome. |
| `ToolResultAmended` targeting that result | The command failed with exit code 2. The decision and execution have different outcomes. |
| `UsageApplied` for the model response | The attributed usage contributes once, even on redelivery. |

Test the same history with the call first, a lost acknowledgement, duplicate transcript observations, and a replay after runtime records are removed from a test copy. The audit must agree in every case and replay must cause no live action. Also check the following cases.

* Deny a request without a subsequent call. Edit arguments before approval. Record a multi-select answer, an unknown local actor and a timeout. Each decision must be intelligible from the root session alone.
* Reuse a call ID in another child and create two ambiguous open calls within one source. Keep their histories separate. Reading root and child together must never double-count a decision. Link an independently recorded worker after its first tool use and confirm that the link changes neither the row identity nor the decision history.
* Deliver progress before a final result, then a late amendment. Replay across different recording and network boundaries. Outcomes, attribution and totals must agree.
* Resume while the previous run still has unsent events. Its late end cannot terminate the resumed run. A stale answer cannot resolve a new request.
