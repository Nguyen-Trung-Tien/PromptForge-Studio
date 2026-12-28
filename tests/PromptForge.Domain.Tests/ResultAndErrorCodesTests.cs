using FluentAssertions;
using PromptForge.Domain.Common;
using Xunit;

namespace PromptForge.Domain.Tests;

public sealed class ResultAndErrorCodesTests
{
    [Fact]
    public void ErrorCodes_ShouldContainAll38UniqueCodes()
    {
        ErrorCodes.All.Should().HaveCount(38);
        ErrorCodes.All.Should().OnlyHaveUniqueItems();
        ErrorCodes.All.Should().NotContain(code => string.IsNullOrWhiteSpace(code));
        ErrorCodes.All.Should().Contain([
            ErrorCodes.IoSymlinkBlocked,
            ErrorCodes.VaultEncryptFailed,
            ErrorCodes.ValidationFailed,
            ErrorCodes.InternalError,
            ErrorCodes.UpdateManifestInvalid,
            ErrorCodes.UpdateDownloadFailed,
            ErrorCodes.UpdateHashMismatch,
            ErrorCodes.UpdateSizeMismatch,
            ErrorCodes.UpdateDiskSpaceLow,
            ErrorCodes.UpdateInstallerLaunchFailed
        ]);
    }

    [Fact]
    public void Result_And_UnitResult_ShouldMatchExpectedBranchesAndExposeDetails()
    {
        var ok = Result<int, AppError>.Ok(42);
        ok.IsSuccess.Should().BeTrue();
        ok.IsFailure.Should().BeFalse();
        ok.Value.Should().Be(42);
        ok.Match(v => v * 2, _ => -1).Should().Be(84);

        var err = AppError.Create(
            ErrorCodes.DbMigrationFailed,
            @params: new Dictionary<string, string> { ["file"] = "0001.sql" },
            technicalDetail: "checksum mismatch");
        err.ErrorCode.Should().Be(ErrorCodes.DbMigrationFailed);
        err.Details.Should().ContainKey("file");

        var fail = Result<int, AppError>.Fail(err);
        fail.IsFailure.Should().BeTrue();
        fail.Error.Should().NotBeNull();
        fail.Error!.Code.Should().Be(ErrorCodes.DbMigrationFailed);
        fail.Error.CorrelationId.Should().NotBeNullOrWhiteSpace();
        fail.Match(_ => "ok", e => e.Code).Should().Be(ErrorCodes.DbMigrationFailed);

        var unitOk = UnitResult<AppError>.Ok();
        unitOk.IsSuccess.Should().BeTrue();
        unitOk.ToResult().IsSuccess.Should().BeTrue();

        var unitFail = UnitResult<AppError>.Fail(err);
        unitFail.IsFailure.Should().BeTrue();
        unitFail.Match(() => "ok", e => e.Code).Should().Be(ErrorCodes.DbMigrationFailed);
    }
}
