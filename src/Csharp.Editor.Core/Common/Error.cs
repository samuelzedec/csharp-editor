namespace Csharp.Editor.Core.Common;

public sealed class Error
{
    public ErrorType Type { get; }
    public string Message { get; }
    public string? Code { get; }

    private Error(ErrorType type, string message, string? code)
        => (Type, Message, Code) = (type, message, code);

    public static Error Failure(string message, string? code = null) => new(ErrorType.Failure, message, code);
    public static Error Validation(string message, string? code = null) => new(ErrorType.Validation, message, code);
    public static Error NotFound(string message, string? code = null) => new(ErrorType.NotFound, message, code);
    public static Error Conflict(string message, string? code = null) => new(ErrorType.Conflict, message, code);
    public static Error Unavailable(string message, string? code = null) => new(ErrorType.Unavailable, message, code);
    public static Error Protocol(string message, string? code = null) => new(ErrorType.Protocol, message, code);

    public override string ToString() => Code is null ? $"{Type}: {Message}" : $"{Type} ({Code}): {Message}";
}
