using System.Diagnostics.CodeAnalysis;

namespace Csharp.Editor.Core.Common;

public class Result<T>
{
    public T? Value { get; }
    public Error? Error { get; }

    [MemberNotNullWhen(true, nameof(Value))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess { get; }

    [MemberNotNullWhen(true, nameof(Error))]
    [MemberNotNullWhen(false, nameof(Value))]
    public bool IsFailure => !IsSuccess;

    protected Result(bool isSuccess, Error? error = null, T? value = default)
    {
        if (isSuccess && error is not null)
            throw new InvalidOperationException("Um resultado de sucesso não pode ter erro.");

        if (!isSuccess && error is null)
            throw new InvalidOperationException("Um resultado de falha precisa de um erro.");

        IsSuccess = isSuccess;
        Error = error;
        Value = value;
    }

    public static Result<T> Success(T value) => new(true, value: value);
    public static Result<T> Fail(Error error) => new(false, error);

    public static implicit operator Result<T>(T value) => Success(value);
    public static implicit operator Result<T>(Error error) => Fail(error);
}

public sealed class Result : Result<Unit>
{
    private Result(bool isSuccess, Error? error = null) : base(isSuccess, error, Unit.Value) { }

    public static Result Success() => new(true);
    public static new Result Fail(Error error) => new(false, error);

    public static implicit operator Result(Error error) => Fail(error);
}
