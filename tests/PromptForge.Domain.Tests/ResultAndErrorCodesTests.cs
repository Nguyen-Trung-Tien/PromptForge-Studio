using FluentAssertions;
using PromptForge.Domain.Common;
using Xunit;

namespace PromptForge.Domain.Tests;

public sealed class ResultAndErrorCodesTests
{
    [Fact]
    public void ErrorCodes_ShouldContainAll28UniqueCodes()
    {
        ErrorCodes.All.Should().HaveCount(28);
        ErrorCodes.All.Should().OnlyHaveUniqueItems();
        ErrorCodes.All.Should().NotContain(code => string.IsNullOrWhiteSpace(code));
    }

    [Fact]
    public void Result_OkAndFail_ShouldMatchExpectedBranches()
    {
        var ok = Result<int, AppError>.Ok(42);
        ok.IsSuccess.Should().BeTrue();
        ok.IsFailure.Should().BeFalse();
        ok.Value.Should().Be(42);
        ok.Match(v => v * 2, _ => -1).Should().Be(84);

        var err = AppError.Create(ErrorCodes.DbMigrationFailed, technicalDetail: "checksum mismatch");
        var fail = Result<int, AppError>.Fail(err);
        fail.IsFailure.Should().BeTrue();
        fail.Error.Should().NotBeNull();
        fail.Error!.Code.Should().Be(ErrorCodes.DbMigrationFailed);
        fail.Error.CorrelationId.Should().NotBeNullOrWhiteSpace();
        fail.Match(_ => "ok", e => e.Code).Should().Be(ErrorCodes.DbMigrationFailed);
    }
}
