using System.Text.Json;
using System.Text.Json.Serialization;

namespace Csharp.Editor.Debugging.Dap;

// Mensagens do Debug Adapter Protocol (microsoft.github.io/debug-adapter-protocol) que a IDE usa.
// Só os campos lidos ou enviados; o resto do protocolo é ignorado na leitura.

internal sealed record DapOutgoingRequest(int Seq, string Command, JsonElement? Arguments)
{
    public string Type => "request";
}

internal sealed record DapOutgoingResponse(int Seq, [property: JsonPropertyName("request_seq")] int RequestSeq, bool Success, string Command, string? Message, JsonElement? Body = null)
{
    public string Type => "response";
}

/// <summary>Qualquer mensagem que chega do adaptador: resposta, evento ou pedido reverso.</summary>
internal sealed record DapIncoming
{
    public int Seq { get; init; }

    public string Type { get; init; } = string.Empty;

    [JsonPropertyName("request_seq")]
    public int RequestSeq { get; init; }

    public bool Success { get; init; }

    public string? Command { get; init; }

    public string? Message { get; init; }

    public string? Event { get; init; }

    public JsonElement? Body { get; init; }

    public JsonElement? Arguments { get; init; }
}

internal sealed record InitializeArguments(
    string ClientId,
    string ClientName,
    string AdapterId,
    bool LinesStartAt1,
    bool ColumnsStartAt1,
    string PathFormat,
    bool SupportsVariableType,
    bool SupportsRunInTerminalRequest,
    string Locale);

internal sealed record Capabilities
{
    public bool SupportsConfigurationDoneRequest { get; init; }

    public bool SupportsConditionalBreakpoints { get; init; }

    public bool SupportsExceptionInfoRequest { get; init; }

    public bool SupportsTerminateRequest { get; init; }

    public IReadOnlyList<ExceptionBreakpointsFilter>? ExceptionBreakpointFilters { get; init; }
}

internal sealed record ExceptionBreakpointsFilter(string Filter, string? Label, bool? Default);

internal sealed record LaunchArguments(
    string Program,
    IReadOnlyList<string> Args,
    string Cwd,
    IReadOnlyDictionary<string, string> Env,
    bool StopAtEntry,
    bool JustMyCode,
    string Console);

internal sealed record AttachArguments(int ProcessId, bool JustMyCode);

internal sealed record DapSource(string? Name, string? Path);

internal sealed record SourceBreakpoint(int Line, string? Condition);

internal sealed record SetBreakpointsArguments(DapSource Source, IReadOnlyList<SourceBreakpoint> Breakpoints, bool SourceModified);

internal sealed record DapBreakpoint(int? Id, bool Verified, string? Message, int? Line, DapSource? Source);

internal sealed record SetBreakpointsResponse(IReadOnlyList<DapBreakpoint> Breakpoints);

internal sealed record SetExceptionBreakpointsArguments(IReadOnlyList<string> Filters);

internal sealed record ThreadArguments(int ThreadId);

internal sealed record DapThread(int Id, string Name);

internal sealed record ThreadsResponse(IReadOnlyList<DapThread> Threads);

internal sealed record StackTraceArguments(int ThreadId, int StartFrame, int Levels);

internal sealed record DapStackFrame(int Id, string Name, DapSource? Source, int Line, int Column);

internal sealed record StackTraceResponse(IReadOnlyList<DapStackFrame> StackFrames, int? TotalFrames);

internal sealed record ScopesArguments(int FrameId);

internal sealed record DapScope(string Name, int VariablesReference, bool Expensive);

internal sealed record ScopesResponse(IReadOnlyList<DapScope> Scopes);

internal sealed record VariablesArguments(int VariablesReference);

internal sealed record DapVariable(string Name, string Value, string? Type, int VariablesReference);

internal sealed record VariablesResponse(IReadOnlyList<DapVariable> Variables);

internal sealed record EvaluateArguments(string Expression, int? FrameId, string Context);

internal sealed record EvaluateResponse(string Result, string? Type, int VariablesReference);

internal sealed record ExceptionInfoResponse(string ExceptionId, string? Description, string? BreakMode, ExceptionDetails? Details);

internal sealed record ExceptionDetails(string? Message, string? TypeName, string? FullTypeName, string? StackTrace);

internal sealed record RunInTerminalArguments(string? Kind, string? Title, string Cwd, IReadOnlyList<string> Args, IReadOnlyDictionary<string, string?>? Env);

internal sealed record RunInTerminalResponse(int? ProcessId, int? ShellProcessId);

internal sealed record DisconnectArguments(bool TerminateDebuggee);

internal sealed record StoppedEvent(string Reason, string? Description, int? ThreadId, string? Text, bool? AllThreadsStopped);

internal sealed record ContinuedEvent(int ThreadId, bool? AllThreadsContinued);

internal sealed record OutputEvent(string? Category, string Output);

internal sealed record ExitedEvent(int ExitCode);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(DapOutgoingRequest))]
[JsonSerializable(typeof(DapOutgoingResponse))]
[JsonSerializable(typeof(DapIncoming))]
[JsonSerializable(typeof(InitializeArguments))]
[JsonSerializable(typeof(Capabilities))]
[JsonSerializable(typeof(LaunchArguments))]
[JsonSerializable(typeof(AttachArguments))]
[JsonSerializable(typeof(SetBreakpointsArguments))]
[JsonSerializable(typeof(SetBreakpointsResponse))]
[JsonSerializable(typeof(SetExceptionBreakpointsArguments))]
[JsonSerializable(typeof(ThreadArguments))]
[JsonSerializable(typeof(ThreadsResponse))]
[JsonSerializable(typeof(StackTraceArguments))]
[JsonSerializable(typeof(StackTraceResponse))]
[JsonSerializable(typeof(ScopesArguments))]
[JsonSerializable(typeof(ScopesResponse))]
[JsonSerializable(typeof(VariablesArguments))]
[JsonSerializable(typeof(VariablesResponse))]
[JsonSerializable(typeof(EvaluateArguments))]
[JsonSerializable(typeof(EvaluateResponse))]
[JsonSerializable(typeof(ExceptionInfoResponse))]
[JsonSerializable(typeof(DisconnectArguments))]
[JsonSerializable(typeof(RunInTerminalArguments))]
[JsonSerializable(typeof(RunInTerminalResponse))]
[JsonSerializable(typeof(StoppedEvent))]
[JsonSerializable(typeof(ContinuedEvent))]
[JsonSerializable(typeof(OutputEvent))]
[JsonSerializable(typeof(ExitedEvent))]
internal sealed partial class DapJsonContext : JsonSerializerContext;