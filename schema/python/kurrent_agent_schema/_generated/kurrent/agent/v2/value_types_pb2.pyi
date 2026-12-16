from google.protobuf import struct_pb2 as _struct_pb2
from google.protobuf.internal import containers as _containers
from google.protobuf import descriptor as _descriptor
from google.protobuf import message as _message
from collections.abc import Iterable as _Iterable, Mapping as _Mapping
from typing import ClassVar as _ClassVar, Optional as _Optional, Union as _Union

DESCRIPTOR: _descriptor.FileDescriptor

class ToolSpec(_message.Message):
    __slots__ = ("name", "description", "input_schema", "source")
    NAME_FIELD_NUMBER: _ClassVar[int]
    DESCRIPTION_FIELD_NUMBER: _ClassVar[int]
    INPUT_SCHEMA_FIELD_NUMBER: _ClassVar[int]
    SOURCE_FIELD_NUMBER: _ClassVar[int]
    name: str
    description: str
    input_schema: _struct_pb2.Struct
    source: str
    def __init__(self, name: _Optional[str] = ..., description: _Optional[str] = ..., input_schema: _Optional[_Union[_struct_pb2.Struct, _Mapping]] = ..., source: _Optional[str] = ...) -> None: ...

class AgentConfig(_message.Message):
    __slots__ = ("tools", "plugins", "conversation_manager", "model_parameters")
    TOOLS_FIELD_NUMBER: _ClassVar[int]
    PLUGINS_FIELD_NUMBER: _ClassVar[int]
    CONVERSATION_MANAGER_FIELD_NUMBER: _ClassVar[int]
    MODEL_PARAMETERS_FIELD_NUMBER: _ClassVar[int]
    tools: _containers.RepeatedCompositeFieldContainer[ToolSpec]
    plugins: _containers.RepeatedScalarFieldContainer[str]
    conversation_manager: _struct_pb2.Struct
    model_parameters: _struct_pb2.Struct
    def __init__(self, tools: _Optional[_Iterable[_Union[ToolSpec, _Mapping]]] = ..., plugins: _Optional[_Iterable[str]] = ..., conversation_manager: _Optional[_Union[_struct_pb2.Struct, _Mapping]] = ..., model_parameters: _Optional[_Union[_struct_pb2.Struct, _Mapping]] = ...) -> None: ...

class ToolCallInfo(_message.Message):
    __slots__ = ("call_id", "tool_name", "arguments", "tool_kind", "invocation", "operations", "extensions")
    class ExtensionsEntry(_message.Message):
        __slots__ = ("key", "value")
        KEY_FIELD_NUMBER: _ClassVar[int]
        VALUE_FIELD_NUMBER: _ClassVar[int]
        key: str
        value: _struct_pb2.Struct
        def __init__(self, key: _Optional[str] = ..., value: _Optional[_Union[_struct_pb2.Struct, _Mapping]] = ...) -> None: ...
    CALL_ID_FIELD_NUMBER: _ClassVar[int]
    TOOL_NAME_FIELD_NUMBER: _ClassVar[int]
    ARGUMENTS_FIELD_NUMBER: _ClassVar[int]
    TOOL_KIND_FIELD_NUMBER: _ClassVar[int]
    INVOCATION_FIELD_NUMBER: _ClassVar[int]
    OPERATIONS_FIELD_NUMBER: _ClassVar[int]
    EXTENSIONS_FIELD_NUMBER: _ClassVar[int]
    call_id: str
    tool_name: str
    arguments: _struct_pb2.Struct
    tool_kind: str
    invocation: ToolInvocation
    operations: _containers.RepeatedCompositeFieldContainer[ToolOperation]
    extensions: _containers.MessageMap[str, _struct_pb2.Struct]
    def __init__(self, call_id: _Optional[str] = ..., tool_name: _Optional[str] = ..., arguments: _Optional[_Union[_struct_pb2.Struct, _Mapping]] = ..., tool_kind: _Optional[str] = ..., invocation: _Optional[_Union[ToolInvocation, _Mapping]] = ..., operations: _Optional[_Iterable[_Union[ToolOperation, _Mapping]]] = ..., extensions: _Optional[_Mapping[str, _struct_pb2.Struct]] = ...) -> None: ...

class ToolInvocation(_message.Message):
    __slots__ = ("via", "actor", "language", "working_directory", "mcp", "inputs", "partial", "parent_call")
    VIA_FIELD_NUMBER: _ClassVar[int]
    ACTOR_FIELD_NUMBER: _ClassVar[int]
    LANGUAGE_FIELD_NUMBER: _ClassVar[int]
    WORKING_DIRECTORY_FIELD_NUMBER: _ClassVar[int]
    MCP_FIELD_NUMBER: _ClassVar[int]
    INPUTS_FIELD_NUMBER: _ClassVar[int]
    PARTIAL_FIELD_NUMBER: _ClassVar[int]
    PARENT_CALL_FIELD_NUMBER: _ClassVar[int]
    via: str
    actor: str
    language: str
    working_directory: str
    mcp: ToolMcpEndpoint
    inputs: _containers.RepeatedCompositeFieldContainer[ToolInputRef]
    partial: bool
    parent_call: ToolCallRef
    def __init__(self, via: _Optional[str] = ..., actor: _Optional[str] = ..., language: _Optional[str] = ..., working_directory: _Optional[str] = ..., mcp: _Optional[_Union[ToolMcpEndpoint, _Mapping]] = ..., inputs: _Optional[_Iterable[_Union[ToolInputRef, _Mapping]]] = ..., partial: _Optional[bool] = ..., parent_call: _Optional[_Union[ToolCallRef, _Mapping]] = ...) -> None: ...

class ToolCallRef(_message.Message):
    __slots__ = ("call_event_id", "call_index")
    CALL_EVENT_ID_FIELD_NUMBER: _ClassVar[int]
    CALL_INDEX_FIELD_NUMBER: _ClassVar[int]
    call_event_id: str
    call_index: int
    def __init__(self, call_event_id: _Optional[str] = ..., call_index: _Optional[int] = ...) -> None: ...

class ToolMcpEndpoint(_message.Message):
    __slots__ = ("server", "tool", "server_key", "provenance", "read_only_hint", "method", "resource_uri", "prompt_name")
    SERVER_FIELD_NUMBER: _ClassVar[int]
    TOOL_FIELD_NUMBER: _ClassVar[int]
    SERVER_KEY_FIELD_NUMBER: _ClassVar[int]
    PROVENANCE_FIELD_NUMBER: _ClassVar[int]
    READ_ONLY_HINT_FIELD_NUMBER: _ClassVar[int]
    METHOD_FIELD_NUMBER: _ClassVar[int]
    RESOURCE_URI_FIELD_NUMBER: _ClassVar[int]
    PROMPT_NAME_FIELD_NUMBER: _ClassVar[int]
    server: str
    tool: str
    server_key: str
    provenance: str
    read_only_hint: bool
    method: str
    resource_uri: str
    prompt_name: str
    def __init__(self, server: _Optional[str] = ..., tool: _Optional[str] = ..., server_key: _Optional[str] = ..., provenance: _Optional[str] = ..., read_only_hint: _Optional[bool] = ..., method: _Optional[str] = ..., resource_uri: _Optional[str] = ..., prompt_name: _Optional[str] = ...) -> None: ...

class ToolMcpResult(_message.Message):
    __slots__ = ("is_error", "error_kind", "body_format")
    IS_ERROR_FIELD_NUMBER: _ClassVar[int]
    ERROR_KIND_FIELD_NUMBER: _ClassVar[int]
    BODY_FORMAT_FIELD_NUMBER: _ClassVar[int]
    is_error: bool
    error_kind: str
    body_format: str
    def __init__(self, is_error: _Optional[bool] = ..., error_kind: _Optional[str] = ..., body_format: _Optional[str] = ...) -> None: ...

class ToolInputRef(_message.Message):
    __slots__ = ("role", "argument_pointer", "operation_index")
    ROLE_FIELD_NUMBER: _ClassVar[int]
    ARGUMENT_POINTER_FIELD_NUMBER: _ClassVar[int]
    OPERATION_INDEX_FIELD_NUMBER: _ClassVar[int]
    role: str
    argument_pointer: str
    operation_index: int
    def __init__(self, role: _Optional[str] = ..., argument_pointer: _Optional[str] = ..., operation_index: _Optional[int] = ...) -> None: ...

class ToolOperation(_message.Message):
    __slots__ = ("tool_kind", "file_read", "file_change", "file_search", "file_list", "web_search_query", "web_fetch_url", "tool_search_query", "skill_name", "target_mode", "agent", "plan_update", "media_path", "user_question")
    TOOL_KIND_FIELD_NUMBER: _ClassVar[int]
    FILE_READ_FIELD_NUMBER: _ClassVar[int]
    FILE_CHANGE_FIELD_NUMBER: _ClassVar[int]
    FILE_SEARCH_FIELD_NUMBER: _ClassVar[int]
    FILE_LIST_FIELD_NUMBER: _ClassVar[int]
    WEB_SEARCH_QUERY_FIELD_NUMBER: _ClassVar[int]
    WEB_FETCH_URL_FIELD_NUMBER: _ClassVar[int]
    TOOL_SEARCH_QUERY_FIELD_NUMBER: _ClassVar[int]
    SKILL_NAME_FIELD_NUMBER: _ClassVar[int]
    TARGET_MODE_FIELD_NUMBER: _ClassVar[int]
    AGENT_FIELD_NUMBER: _ClassVar[int]
    PLAN_UPDATE_FIELD_NUMBER: _ClassVar[int]
    MEDIA_PATH_FIELD_NUMBER: _ClassVar[int]
    USER_QUESTION_FIELD_NUMBER: _ClassVar[int]
    tool_kind: str
    file_read: ToolFileRead
    file_change: ToolFileChange
    file_search: ToolFileQuery
    file_list: ToolFileQuery
    web_search_query: str
    web_fetch_url: str
    tool_search_query: str
    skill_name: str
    target_mode: str
    agent: ToolAgentAction
    plan_update: ToolPlanUpdate
    media_path: str
    user_question: ToolUserQuestion
    def __init__(self, tool_kind: _Optional[str] = ..., file_read: _Optional[_Union[ToolFileRead, _Mapping]] = ..., file_change: _Optional[_Union[ToolFileChange, _Mapping]] = ..., file_search: _Optional[_Union[ToolFileQuery, _Mapping]] = ..., file_list: _Optional[_Union[ToolFileQuery, _Mapping]] = ..., web_search_query: _Optional[str] = ..., web_fetch_url: _Optional[str] = ..., tool_search_query: _Optional[str] = ..., skill_name: _Optional[str] = ..., target_mode: _Optional[str] = ..., agent: _Optional[_Union[ToolAgentAction, _Mapping]] = ..., plan_update: _Optional[_Union[ToolPlanUpdate, _Mapping]] = ..., media_path: _Optional[str] = ..., user_question: _Optional[_Union[ToolUserQuestion, _Mapping]] = ...) -> None: ...

class ToolAgentAction(_message.Message):
    __slots__ = ("action", "agent_ids")
    ACTION_FIELD_NUMBER: _ClassVar[int]
    AGENT_IDS_FIELD_NUMBER: _ClassVar[int]
    action: str
    agent_ids: _containers.RepeatedScalarFieldContainer[str]
    def __init__(self, action: _Optional[str] = ..., agent_ids: _Optional[_Iterable[str]] = ...) -> None: ...

class ToolPlanUpdate(_message.Message):
    __slots__ = ("action", "task_id")
    ACTION_FIELD_NUMBER: _ClassVar[int]
    TASK_ID_FIELD_NUMBER: _ClassVar[int]
    action: str
    task_id: str
    def __init__(self, action: _Optional[str] = ..., task_id: _Optional[str] = ...) -> None: ...

class ToolUserQuestion(_message.Message):
    __slots__ = ("question_count",)
    QUESTION_COUNT_FIELD_NUMBER: _ClassVar[int]
    question_count: int
    def __init__(self, question_count: _Optional[int] = ...) -> None: ...

class ToolFileRead(_message.Message):
    __slots__ = ("path", "first_line", "limit")
    PATH_FIELD_NUMBER: _ClassVar[int]
    FIRST_LINE_FIELD_NUMBER: _ClassVar[int]
    LIMIT_FIELD_NUMBER: _ClassVar[int]
    path: str
    first_line: int
    limit: int
    def __init__(self, path: _Optional[str] = ..., first_line: _Optional[int] = ..., limit: _Optional[int] = ...) -> None: ...

class ToolFileQuery(_message.Message):
    __slots__ = ("query", "path", "pattern")
    QUERY_FIELD_NUMBER: _ClassVar[int]
    PATH_FIELD_NUMBER: _ClassVar[int]
    PATTERN_FIELD_NUMBER: _ClassVar[int]
    query: str
    path: str
    pattern: str
    def __init__(self, query: _Optional[str] = ..., path: _Optional[str] = ..., pattern: _Optional[str] = ...) -> None: ...

class ToolFileChange(_message.Message):
    __slots__ = ("op", "path", "to")
    OP_FIELD_NUMBER: _ClassVar[int]
    PATH_FIELD_NUMBER: _ClassVar[int]
    TO_FIELD_NUMBER: _ClassVar[int]
    op: str
    path: str
    to: str
    def __init__(self, op: _Optional[str] = ..., path: _Optional[str] = ..., to: _Optional[str] = ...) -> None: ...

class ToolFileChanges(_message.Message):
    __slots__ = ("items",)
    ITEMS_FIELD_NUMBER: _ClassVar[int]
    items: _containers.RepeatedCompositeFieldContainer[ToolFileChange]
    def __init__(self, items: _Optional[_Iterable[_Union[ToolFileChange, _Mapping]]] = ...) -> None: ...

class ToolResultDetails(_message.Message):
    __slots__ = ("exit_code", "duration_ms", "lines", "matches", "output_truncated", "applied_changes", "mcp", "partial", "mcp_result")
    EXIT_CODE_FIELD_NUMBER: _ClassVar[int]
    DURATION_MS_FIELD_NUMBER: _ClassVar[int]
    LINES_FIELD_NUMBER: _ClassVar[int]
    MATCHES_FIELD_NUMBER: _ClassVar[int]
    OUTPUT_TRUNCATED_FIELD_NUMBER: _ClassVar[int]
    APPLIED_CHANGES_FIELD_NUMBER: _ClassVar[int]
    MCP_FIELD_NUMBER: _ClassVar[int]
    PARTIAL_FIELD_NUMBER: _ClassVar[int]
    MCP_RESULT_FIELD_NUMBER: _ClassVar[int]
    exit_code: int
    duration_ms: int
    lines: int
    matches: int
    output_truncated: bool
    applied_changes: ToolFileChanges
    mcp: ToolMcpEndpoint
    partial: bool
    mcp_result: ToolMcpResult
    def __init__(self, exit_code: _Optional[int] = ..., duration_ms: _Optional[int] = ..., lines: _Optional[int] = ..., matches: _Optional[int] = ..., output_truncated: _Optional[bool] = ..., applied_changes: _Optional[_Union[ToolFileChanges, _Mapping]] = ..., mcp: _Optional[_Union[ToolMcpEndpoint, _Mapping]] = ..., partial: _Optional[bool] = ..., mcp_result: _Optional[_Union[ToolMcpResult, _Mapping]] = ...) -> None: ...

class SkillIdentity(_message.Message):
    __slots__ = ("name", "doc_id", "slug", "version", "content_hash")
    NAME_FIELD_NUMBER: _ClassVar[int]
    DOC_ID_FIELD_NUMBER: _ClassVar[int]
    SLUG_FIELD_NUMBER: _ClassVar[int]
    VERSION_FIELD_NUMBER: _ClassVar[int]
    CONTENT_HASH_FIELD_NUMBER: _ClassVar[int]
    name: str
    doc_id: str
    slug: str
    version: int
    content_hash: str
    def __init__(self, name: _Optional[str] = ..., doc_id: _Optional[str] = ..., slug: _Optional[str] = ..., version: _Optional[int] = ..., content_hash: _Optional[str] = ...) -> None: ...

class InterruptOption(_message.Message):
    __slots__ = ("id", "label", "description")
    ID_FIELD_NUMBER: _ClassVar[int]
    LABEL_FIELD_NUMBER: _ClassVar[int]
    DESCRIPTION_FIELD_NUMBER: _ClassVar[int]
    id: str
    label: str
    description: str
    def __init__(self, id: _Optional[str] = ..., label: _Optional[str] = ..., description: _Optional[str] = ...) -> None: ...

class InterruptQuestion(_message.Message):
    __slots__ = ("id", "prompt", "options", "multi_select")
    ID_FIELD_NUMBER: _ClassVar[int]
    PROMPT_FIELD_NUMBER: _ClassVar[int]
    OPTIONS_FIELD_NUMBER: _ClassVar[int]
    MULTI_SELECT_FIELD_NUMBER: _ClassVar[int]
    id: str
    prompt: str
    options: _containers.RepeatedCompositeFieldContainer[InterruptOption]
    multi_select: bool
    def __init__(self, id: _Optional[str] = ..., prompt: _Optional[str] = ..., options: _Optional[_Iterable[_Union[InterruptOption, _Mapping]]] = ..., multi_select: _Optional[bool] = ...) -> None: ...

class InterruptAnswer(_message.Message):
    __slots__ = ("question_id", "option_ids", "text")
    QUESTION_ID_FIELD_NUMBER: _ClassVar[int]
    OPTION_IDS_FIELD_NUMBER: _ClassVar[int]
    TEXT_FIELD_NUMBER: _ClassVar[int]
    question_id: str
    option_ids: _containers.RepeatedScalarFieldContainer[str]
    text: str
    def __init__(self, question_id: _Optional[str] = ..., option_ids: _Optional[_Iterable[str]] = ..., text: _Optional[str] = ...) -> None: ...

class UsageAttributionTarget(_message.Message):
    __slots__ = ("event_id", "is_echo")
    EVENT_ID_FIELD_NUMBER: _ClassVar[int]
    IS_ECHO_FIELD_NUMBER: _ClassVar[int]
    event_id: str
    is_echo: bool
    def __init__(self, event_id: _Optional[str] = ..., is_echo: _Optional[bool] = ...) -> None: ...
