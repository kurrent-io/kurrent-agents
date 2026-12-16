"""Replay-and-score evaluations for agent sessions stored in KurrentDB.

Mirrors ``Kurrent.AgentFramework.Eval.EvalRunner`` (.NET):

* :func:`read_session_turns` reads an ``AgentSession-{id}`` stream and groups
  canonical events into conversation :class:`Turn` s
  (``user input → tool calls → assistant output``).
* :class:`EvalRunner` scores each turn with a user-supplied async scorer and
  writes ``EvalRunStarted`` → ``TurnScored*`` → ``EvalRunCompleted`` to a
  fresh ``EvalRun-{id}`` stream so Kapacitor and the .NET side read the same
  shape.
* :func:`llm_judge` is the one built-in scorer — wraps a chat client and
  parses a ``{score, label, reason}`` JSON response.
"""

from __future__ import annotations

import json
import logging
import uuid
from collections.abc import Awaitable, Callable, Iterable
from dataclasses import dataclass, field, replace
from datetime import UTC, datetime
from typing import Any, cast

from agent_framework import ChatResponse, Message, SupportsChatGetResponse
from google.protobuf.json_format import MessageToDict, ParseError
from google.protobuf.struct_pb2 import Struct
from kurrent_agent_schema import (
    AssistantTextGenerated,
    AssistantThinkingGenerated,
    AssistantToolCallsGenerated,
    EvalRunCompleted,
    EvalRunStarted,
    ToolResultAmended,
    ToolResultReceived,
    TurnScored,
    UsageApplied,
    UserMessageReceived,
    agent_session_stream,
    eval_run_stream,
)
from kurrentdbclient import AsyncKurrentDBClient, RecordedEvent, StreamState
from kurrentdbclient.exceptions import NotFoundError

from . import serialization

logger = logging.getLogger("kurrent_agent_framework.eval")


@dataclass(frozen=True)
class ToolCall:
    """A single tool invocation captured during a turn.

    ``call_id`` is the schema-level correlation key between
    :class:`AssistantToolCallsGenerated` and :class:`ToolResultReceived`, used
    to attach a result to its originating call even when results arrive
    out of order.
    """

    name: str
    arguments: str | None
    result: str | None
    is_error: bool
    call_id: str | None = None
    terminal_result: ToolResultReceived | None = field(default=None, repr=False, compare=False)

    @property
    def has_result(self) -> bool:
        return self.terminal_result is not None or self.result is not None or self.is_error


@dataclass(frozen=True)
class Turn:
    """A user/assistant exchange extracted from a session stream."""

    index: int
    user_input: str | None
    assistant_output: str | None
    tool_calls: tuple[ToolCall, ...]
    input_tokens: int | None
    output_tokens: int | None


@dataclass(frozen=True)
class ScoredTurn:
    """Result of running a scorer over a single :class:`Turn`."""

    turn: Turn
    score: float
    label: str | None
    reason: str | None


@dataclass(frozen=True)
class EvalResult:
    """Aggregate result of an eval run across one session."""

    session_id: str
    scored_turns: tuple[ScoredTurn, ...]
    average_score: float
    total_input_tokens: int | None
    total_output_tokens: int | None


Scorer = Callable[[Turn], Awaitable[ScoredTurn]]
"""Async scoring function: takes a :class:`Turn`, returns a :class:`ScoredTurn`."""


async def read_session_turns(
    client: AsyncKurrentDBClient,
    session_id: str,
) -> list[Turn]:
    """Read ``AgentSession-{session_id}`` and group canonical events into turns.

    Each turn is bounded by a ``UserMessageReceived``: subsequent
    ``AssistantToolCallsGenerated`` / ``ToolResultReceived`` /
    ``AssistantTextGenerated`` events accumulate into the open turn until the
    next user message starts a new one. Returns an empty list when the stream
    does not exist (e.g. no events have been written yet).
    """
    stream = agent_session_stream(session_id)
    turns: list[Turn] = []
    seen: set[uuid.UUID] = set()
    results: dict[str, ToolResultReceived] = {}
    amendments: list[ToolResultAmended] = []
    open_calls: dict[str, tuple[int, int] | None] = {}
    early: dict[str, str | None] = {}
    bindings: dict[tuple[int, int], str] = {}
    members: dict[str, int] = {}
    charges: dict[uuid.UUID, UsageApplied] = {}

    turn_open = False
    current_input: str | None = None
    current_output: str | None = None
    current_tools: list[ToolCall] = []
    input_tokens: int | None = None
    output_tokens: int | None = None
    turn_index = 0

    def match_result(call_id: str, result_id: str) -> None:
        if call_id not in open_calls:
            early[call_id] = None if call_id in early else result_id
        elif (slot := open_calls[call_id]) is not None:
            bindings[slot] = result_id
            del open_calls[call_id]

    def flush() -> None:
        nonlocal turn_open, current_input, current_output, current_tools
        nonlocal input_tokens, output_tokens, turn_index
        turns.append(
            Turn(
                index=turn_index,
                user_input=current_input,
                assistant_output=current_output,
                tool_calls=tuple(current_tools),
                input_tokens=input_tokens,
                output_tokens=output_tokens,
            )
        )
        turn_index += 1
        turn_open = False
        current_input = None
        current_output = None
        current_tools = []
        input_tokens = None
        output_tokens = None

    try:
        response = await client.read_stream(stream)
        async for recorded in response:
            try:
                event = serialization.deserialize(recorded)
            except (json.JSONDecodeError, ParseError, UnicodeDecodeError) as exc:
                # Match the defensive behaviour of ``KurrentDBHistoryProvider``:
                # a single malformed event must not abort the whole replay.
                logger.warning(
                    "Skipping malformed canonical event at %s:%s: %r",
                    recorded.stream_name,
                    recorded.stream_position,
                    exc,
                )
                continue
            if event is None:
                continue

            if isinstance(event, UsageApplied):
                if charges.setdefault(recorded.id, event) != event:
                    raise ValueError("Conflicting usage attribution for one event ID")
                continue
            if recorded.id in seen:
                continue
            seen.add(recorded.id)
            if isinstance(event, (AssistantThinkingGenerated, AssistantTextGenerated, AssistantToolCallsGenerated)):
                members[str(recorded.id)] = turn_index
                input_tokens, output_tokens = _accumulate_usage(recorded, input_tokens, output_tokens)

            if isinstance(event, UserMessageReceived):
                # ``UserMessageReceived.content`` is ``str | None``; a null user
                # message still opens a turn boundary, so track openness with
                # an explicit flag rather than ``current_input is not None``.
                if turn_open:
                    flush()
                turn_open = True
                current_input = event.content if event.HasField("content") else None
            elif isinstance(event, AssistantToolCallsGenerated):
                for tc in event.tool_calls:
                    slot = (turn_index, len(current_tools))
                    current_tools.append(ToolCall(
                        name=tc.tool_name,
                        arguments=_arguments_to_str(tc.arguments) if tc.HasField("arguments") else None,
                        result=None, is_error=False, call_id=tc.call_id or None,
                    ))
                    if tc.call_id:
                        open_calls[tc.call_id] = None if tc.call_id in open_calls else slot

                # A later slot in this event can make an earlier match ambiguous.
                if early:
                    for tc in event.tool_calls:
                        if tc.call_id not in early:
                            continue
                        pending = early.pop(tc.call_id)
                        if pending is None:
                            open_calls[tc.call_id] = None
                        else:
                            match_result(tc.call_id, pending)
            elif isinstance(event, ToolResultReceived):
                result_id = str(recorded.id)
                results[result_id] = event
                if event.call_id:
                    match_result(event.call_id, result_id)
            elif isinstance(event, ToolResultAmended):
                amendments.append(event)
            elif isinstance(event, AssistantTextGenerated):
                current_output = event.content if event.HasField("content") else None
    except NotFoundError:
        return turns

    if turn_open:
        flush()

    for change in amendments:
        original = results.get(change.target_event_id)
        if original is None:
            logger.warning("Tool amendment has no matching result in %s", stream)
            continue
        if change.HasField("outcome"):
            original.outcome = change.outcome
        for key, value in change.extensions.items():
            original.extensions[key].CopyFrom(value)
        for descriptor, supplied in change.details.ListFields():
            if descriptor.message_type is None:
                setattr(original.details, descriptor.name, supplied)
            else:
                getattr(original.details, descriptor.name).CopyFrom(supplied)

    for turn in turns:
        tools = list(turn.tool_calls)
        for index, call in enumerate(tools):
            target = bindings.get((turn.index, index))
            if target is None:
                continue
            result = results[target]
            tools[index] = replace(
                call, result=result.result if result.HasField("result") else None,
                is_error=result.outcome in {"failed", "denied", "cancelled"}, terminal_result=result,
            )
        turns[turn.index] = replace(turn, tool_calls=tuple(tools))

    # Attribution can arrive on either side of its owner, even after another turn starts.
    for charge in charges.values():
        targets = {target.event_id for target in charge.targets}
        owners = [target.event_id for target in charge.targets if not target.is_echo]
        if (
            not charge.HasField("usage")
            or len(owners) != 1
            or any(not target.HasField("is_echo") for target in charge.targets)
            or len(targets) != len(charge.targets)
            or charge.anchor_event_id not in targets
            or not targets.issubset(members)
            or members[owners[0]] >= len(turns)
        ):
            logger.warning("Incomplete usage attribution in %s, withholding token totals", stream)
            return [replace(turn, input_tokens=None, output_tokens=None) for turn in turns]
        index = members[owners[0]]
        turn = turns[index]
        usage = charge.usage
        turns[index] = replace(
            turn,
            input_tokens=(turn.input_tokens or 0) + usage.input_tokens
            if usage.HasField("input_tokens") else turn.input_tokens,
            output_tokens=(turn.output_tokens or 0) + usage.output_tokens
            if usage.HasField("output_tokens") else turn.output_tokens,
        )
    return turns


def _arguments_to_str(arguments: Struct) -> str | None:
    """Render tool-call arguments (``google.protobuf.Struct``) as a compact JSON
    string for display."""
    return json.dumps(MessageToDict(arguments, preserving_proto_field_name=True), separators=(",", ":"))


def _accumulate_usage(
    recorded: RecordedEvent,
    input_tokens: int | None,
    output_tokens: int | None,
) -> tuple[int | None, int | None]:
    """Add ``$usage`` token counts from event metadata into the running totals."""
    md = serialization.read_metadata(recorded)
    if not md:
        return input_tokens, output_tokens
    usage = md.get("$usage")
    if not isinstance(usage, dict):
        return input_tokens, output_tokens

    def add(total: int | None, value: Any) -> int | None:
        if isinstance(value, str) and len(value) <= 19 and value.isdecimal():
            value = int(value)
        if isinstance(value, int) and not isinstance(value, bool):
            return (total or 0) + value
        return total

    return add(input_tokens, usage.get("input_tokens")), add(output_tokens, usage.get("output_tokens"))


def _sum_optional(values: Iterable[int | None]) -> int | None:
    """Sum a stream of optional ints; return ``None`` if no value is present."""
    total: int | None = None
    for v in values:
        if v is None:
            continue
        total = (total or 0) + v
    return total


class EvalRunner:
    """Score every turn in a session and persist the results.

    Reads turns from an ``AgentSession-{id}`` stream, scores each one with a
    caller-supplied :data:`Scorer`, and writes an ``EvalRunStarted`` →
    ``TurnScored*`` → ``EvalRunCompleted`` sequence to a fresh ``EvalRun-{id}``
    stream. Wire-compatible with the MAF .NET ``EvalRunner`` so Kapacitor (and
    any other consumer) reads either side identically.
    """

    def __init__(self, client: AsyncKurrentDBClient) -> None:
        self._client = client

    async def run(
        self,
        *,
        session_id: str,
        scorer_name: str,
        criteria: str,
        scorer: Scorer,
    ) -> EvalResult:
        """Score every turn and persist the bracketed event sequence.

        ``EvalRunCompleted`` is appended in a ``finally`` block so the stream
        is always terminally bracketed, even when a scorer raises mid-run —
        downstream consumers can rely on completion as a terminal marker.
        ``turns_scored`` / ``average_score`` reflect what completed before any
        failure, and the original exception propagates to the caller.
        """
        turns = await read_session_turns(self._client, session_id)
        eval_id = uuid.uuid4().hex
        stream = eval_run_stream(eval_id)
        now = datetime.now(UTC)

        await self._append(
            stream,
            EvalRunStarted(
                session_id=session_id,
                scorer=scorer_name,
                criteria=criteria,
                timestamp=now,
            ),
        )

        scored_turns: list[ScoredTurn] = []
        try:
            for turn in turns:
                scored = await scorer(turn)
                scored_turns.append(scored)
                await self._append(
                    stream,
                    TurnScored(
                        session_id=session_id,
                        turn_index=turn.index,
                        input=turn.user_input,
                        output=turn.assistant_output,
                        score=scored.score,
                        score_label=scored.label,
                        reason=scored.reason,
                        timestamp=datetime.now(UTC),
                    ),
                )
        finally:
            average = (
                sum(s.score for s in scored_turns) / len(scored_turns)
                if scored_turns
                else 0.0
            )
            try:
                await self._append(
                    stream,
                    EvalRunCompleted(
                        session_id=session_id,
                        turns_scored=len(scored_turns),
                        average_score=average,
                        total_cost=None,
                        timestamp=datetime.now(UTC),
                    ),
                )
            except Exception:
                # Don't mask the original failure with a Completed-write error.
                logger.exception(
                    "Failed to append EvalRunCompleted for %s; original error (if any) will still propagate",
                    stream,
                )

        return EvalResult(
            session_id=session_id,
            scored_turns=tuple(scored_turns),
            average_score=average,
            total_input_tokens=_sum_optional(t.input_tokens for t in turns),
            total_output_tokens=_sum_optional(t.output_tokens for t in turns),
        )

    async def _append(self, stream: str, event: Any) -> None:
        await self._client.append_to_stream(
            stream_name=stream,
            current_version=StreamState.ANY,
            events=[serialization.serialize(event)],
        )


_LLM_JUDGE_PROMPT = """\
You are an AI evaluator. Score the following agent response on a scale of 0.0 to 1.0.

Criteria: {criteria}

User input: {user_input}
{tool_context}
Agent output: {assistant_output}

Respond with ONLY a JSON object:
{{"score": <0.0-1.0>, "label": "<good|acceptable|poor>", "reason": "<brief explanation>"}}
"""


def llm_judge(
    chat_client: SupportsChatGetResponse,
    criteria: str,
    *,
    model: str | None = None,
) -> Scorer:
    """Build the canonical LLM-as-judge :data:`Scorer`.

    The scorer prompts ``chat_client`` for a JSON ``{score, label, reason}``
    object. Falls back to ``score=0.5`` / ``label="parse_error"`` when the
    model returns malformed JSON or an unexpected shape, mirroring
    ``EvalRunner.LlmJudge`` (.NET).
    """
    options: dict[str, Any] | None = {"model": model} if model else None

    async def _score(turn: Turn) -> ScoredTurn:
        # Normalise ``None`` to empty strings so the judge prompt never carries
        # the literal ``"None"`` token when ``read_session_turns`` produces an
        # incomplete turn (e.g. user message with no assistant reply yet).
        if turn.tool_calls:
            tool_context = "\nTool calls made:\n" + "\n".join(
                f"  - {tc.name}({tc.arguments or ''}) → {tc.result or ''}"
                for tc in turn.tool_calls
            )
        else:
            tool_context = ""

        prompt = _LLM_JUDGE_PROMPT.format(
            criteria=criteria,
            user_input=turn.user_input or "",
            tool_context=tool_context,
            assistant_output=turn.assistant_output or "",
        )

        response = cast(
            ChatResponse,
            await chat_client.get_response(
                [Message("user", [prompt])],
                options=options,
            ),
        )
        text = (response.text or "").strip()

        try:
            parsed = json.loads(text)
            score = float(parsed["score"])
            label = parsed.get("label")
            reason = parsed.get("reason")
            return ScoredTurn(turn=turn, score=score, label=label, reason=reason)
        except (json.JSONDecodeError, KeyError, TypeError, ValueError):
            return ScoredTurn(
                turn=turn,
                score=0.5,
                label="parse_error",
                reason=f"Could not parse judge response: {text}",
            )

    return _score
