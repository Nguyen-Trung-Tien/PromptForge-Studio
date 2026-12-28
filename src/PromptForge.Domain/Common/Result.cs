namespace PromptForge.Domain.Common;

public readonly record struct Unit
{
    public static readonly Unit Value = default;
}

public sealed record AppError(
    string Code,
    string CorrelationId,
    IReadOnlyDictionary<string, string>? Params = null,
    string? TechnicalDetail = null)
{
    public string ErrorCode => Code;

    public IReadOnlyDictionary<string, string>? Details => Params;

    public static AppError Create(
        string code,
        string? correlationId = null,
        IReadOnlyDictionary<string, string>? @params = null,
        string? technicalDetail = null)
    {
        return new AppError(
            code,
            string.IsNullOrWhiteSpace(correlationId) ? Guid.NewGuid().ToString("N") : correlationId,
            @params,
            technicalDetail);
    }
}

public readonly record struct UnitResult<TError>
{
    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public TError? Error { get; }

    private UnitResult(bool isSuccess, TError? error)
    {
        IsSuccess = isSuccess;
        Error = error;
    }

    public static UnitResult<TError> Ok() => new(true, default);

    public static UnitResult<TError> Fail(TError error) => new(false, error);

    public Result<Unit, TError> ToResult() =>
        IsSuccess ? Result<Unit, TError>.Ok(Unit.Value) : Result<Unit, TError>.Fail(Error!);

    public TResult Match<TResult>(Func<TResult> onSuccess, Func<TError, TResult> onFailure)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);

        return IsSuccess ? onSuccess() : onFailure(Error!);
    }
}

public readonly record struct Result<T, TError>
{
    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public T? Value { get; }
    public TError? Error { get; }

    private Result(bool isSuccess, T? value, TError? error)
    {
        IsSuccess = isSuccess;
        Value = value;
        Error = error;
    }

    public static Result<T, TError> Ok(T value) => new(true, value, default);

    public static Result<T, TError> Fail(TError error) => new(false, default, error);

    public TResult Match<TResult>(Func<T, TResult> onSuccess, Func<TError, TResult> onFailure)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);

        return IsSuccess ? onSuccess(Value!) : onFailure(Error!);
    }
}
