using PromptForge.Application.Ports;
using PromptForge.Domain.Common;

namespace PromptForge.Infrastructure.Security;

public sealed class FileSystemGuard : IFileSystemGuard
{
    public Result<string, AppError> ValidatePath(string rootDirectory, string candidatePath)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory) || string.IsNullOrWhiteSpace(candidatePath))
        {
            return Result<string, AppError>.Fail(
                AppError.Create(ErrorCodes.IoPathDenied, technicalDetail: "Root directory or candidate path is empty."));
        }

        if (candidatePath.StartsWith(@"\\", StringComparison.Ordinal) ||
            candidatePath.StartsWith("//", StringComparison.Ordinal))
        {
            return Result<string, AppError>.Fail(
                AppError.Create(ErrorCodes.IoPathDenied, technicalDetail: "UNC paths are not permitted."));
        }

        string fullRoot;
        string fullCandidate;
        try
        {
            fullRoot = Path.GetFullPath(rootDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            fullCandidate = Path.IsPathRooted(candidatePath)
                ? Path.GetFullPath(candidatePath)
                : Path.GetFullPath(Path.Combine(fullRoot, candidatePath));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Result<string, AppError>.Fail(
                AppError.Create(ErrorCodes.IoPathDenied, technicalDetail: ex.Message));
        }

        if (!IsWithinRoot(fullRoot, fullCandidate))
        {
            return Result<string, AppError>.Fail(
                AppError.Create(ErrorCodes.IoPathDenied, technicalDetail: "Candidate path escapes root boundary."));
        }

        // Check existing path segments for symlink / reparse point escape
        var current = fullCandidate;
        while (!string.IsNullOrEmpty(current) && current.Length >= fullRoot.Length)
        {
            if (File.Exists(current) || Directory.Exists(current))
            {
                var attrs = File.GetAttributes(current);
                if (attrs.HasFlag(FileAttributes.ReparsePoint))
                {
                    var linkTarget = ResolveLinkTarget(current);
                    if (linkTarget is null || !IsWithinRoot(fullRoot, linkTarget))
                    {
                        return Result<string, AppError>.Fail(
                            AppError.Create(ErrorCodes.IoSymlinkBlocked, technicalDetail: "Symlink escape outside root boundary blocked."));
                    }
                }
            }

            if (string.Equals(current, fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = Path.GetDirectoryName(current);
        }

        return Result<string, AppError>.Ok(fullCandidate);
    }

    private static bool IsWithinRoot(string fullRoot, string fullCandidate)
    {
        if (string.Equals(fullCandidate, fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var rootWithSep = fullRoot + Path.DirectorySeparatorChar;
        return fullCandidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase);
    }

    private static string? ResolveLinkTarget(string path)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            return target is null ? null : Path.GetFullPath(target.FullName);
        }
        catch
        {
            return null;
        }
    }
}
