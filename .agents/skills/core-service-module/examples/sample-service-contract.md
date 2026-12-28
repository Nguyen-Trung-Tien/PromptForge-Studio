# Example: Core Service Contract Pattern

```csharp
public interface IExampleDomainService
{
    Task<Result<ExampleOutput, AppError>> ExecuteAsync(
        ExampleInput input,
        string correlationId,
        CancellationToken ct);
}
```

- Luôn kiểm tra `ct.ThrowIfCancellationRequested()` hoặc truyền `ct` xuống mọi lời gọi I/O.
- Khi lỗi nghiệp vụ xảy ra: trả `Result<ExampleOutput, AppError>.Failure(new AppError(ErrorCodes.RuleConflictAmbiguous, correlationId, new Dictionary<string, string> { ["block"] = slug }))`.
