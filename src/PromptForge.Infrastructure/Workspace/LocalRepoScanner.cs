using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Models;

namespace PromptForge.Infrastructure.Workspace;

public sealed class LocalRepoScanner : ILocalRepoScanner
{
    public const int MaxDepth = 2;
    public const long MaxManifestBytes = 512L * 1024; // 512KB read-only cap

    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        "node_modules",
        "bin",
        "obj",
        "dist",
        ".next",
        "target"
    };

    private readonly IFileSystemGuard _guard;

    public LocalRepoScanner(IFileSystemGuard guard)
    {
        _guard = guard;
    }

    public async Task<Result<RepoScanSummary, AppError>> ScanAsync(string repoRootPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(repoRootPath) || !Directory.Exists(repoRootPath))
        {
            return Result<RepoScanSummary, AppError>.Fail(
                AppError.Create(ErrorCodes.IoPathDenied, technicalDetail: "Repository root directory does not exist."));
        }

        var rootCheck = _guard.ValidatePath(repoRootPath, repoRootPath);
        if (rootCheck.IsFailure)
        {
            return Result<RepoScanSummary, AppError>.Fail(rootCheck.Error!);
        }

        var normalizedRoot = rootCheck.Value!;
        var signals = new List<DetectedStackSignal>();
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var filesScanned = 0;

        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((normalizedRoot, 0));

        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (currentDir, depth) = queue.Dequeue();

            string[] files;
            try
            {
                files = Directory.GetFiles(currentDir);
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();

                var guardRes = _guard.ValidatePath(normalizedRoot, file);
                if (guardRes.IsFailure)
                {
                    if (guardRes.Error!.Code == ErrorCodes.IoSymlinkBlocked)
                    {
                        return Result<RepoScanSummary, AppError>.Fail(guardRes.Error);
                    }

                    continue;
                }

                filesScanned++;
                var fileName = Path.GetFileName(file);
                var relPath = Path.GetRelativePath(normalizedRoot, file).Replace('\\', '/');

                if (fileName.Equals("package.json", StringComparison.OrdinalIgnoreCase))
                {
                    var text = await ReadTextSafeAsync(file, ct).ConfigureAwait(false);
                    var matchedSpecific = false;
                    if (text.Contains("\"next\"", StringComparison.OrdinalIgnoreCase))
                    {
                        signals.Add(new DetectedStackSignal(relPath, "NEXTJS", "WEB_FULLSTACK", 0.95));
                        variables["frontend_stack"] = "Next.js 15 App Router";
                        matchedSpecific = true;
                    }

                    if (text.Contains("\"@nestjs/core\"", StringComparison.OrdinalIgnoreCase))
                    {
                        signals.Add(new DetectedStackSignal(relPath, "NESTJS", "WEB_FULLSTACK", 0.95));
                        variables["backend_stack"] = "NestJS";
                        matchedSpecific = true;
                    }

                    if (text.Contains("\"drizzle-orm\"", StringComparison.OrdinalIgnoreCase))
                    {
                        variables["orm_framework"] = "Drizzle ORM";
                    }

                    if (!matchedSpecific)
                    {
                        signals.Add(new DetectedStackSignal(relPath, "NODE_JS", "WEB_FULLSTACK", 0.75));
                    }
                }
                else if (fileName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    var text = await ReadTextSafeAsync(file, ct).ConfigureAwait(false);
                    if (text.Contains("UseWinUI", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("Microsoft.WindowsAppSDK", StringComparison.OrdinalIgnoreCase))
                    {
                        signals.Add(new DetectedStackSignal(relPath, "DOTNET_10_WINUI3", "DESKTOP_NATIVE", 0.98));
                        variables["ui_framework"] = "WinUI 3";
                        variables["dotnet_version"] = ".NET 10 LTS";
                    }
                    else
                    {
                        signals.Add(new DetectedStackSignal(relPath, "DOTNET", "DESKTOP_NATIVE", 0.85));
                    }
                }
                else if (fileName.Equals("Directory.Packages.props", StringComparison.OrdinalIgnoreCase))
                {
                    signals.Add(new DetectedStackSignal(relPath, "DOTNET_CPM", "DESKTOP_NATIVE", 0.85));
                    variables["nuget_cpm"] = "true";
                }
                else if (fileName.Equals("Cargo.toml", StringComparison.OrdinalIgnoreCase))
                {
                    signals.Add(new DetectedStackSignal(relPath, "RUST", "DESKTOP_NATIVE", 0.92));
                }
                else if (fileName.Equals("docker-compose.yml", StringComparison.OrdinalIgnoreCase) ||
                         fileName.Equals("docker-compose.yaml", StringComparison.OrdinalIgnoreCase))
                {
                    signals.Add(new DetectedStackSignal(relPath, "DOCKER_COMPOSE", "WEB_FULLSTACK", 0.90));
                    variables["infraMode"] = "DOCKER_COMPOSE";
                }
            }

            if (depth >= MaxDepth)
            {
                continue;
            }

            string[] subDirs;
            try
            {
                subDirs = Directory.GetDirectories(currentDir);
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var subDir in subDirs)
            {
                var dirName = Path.GetFileName(subDir);
                if (IgnoredDirectories.Contains(dirName))
                {
                    continue;
                }

                if (dirName.Equals(".agents", StringComparison.OrdinalIgnoreCase))
                {
                    signals.Add(new DetectedStackSignal(".agents/", "AGENTS_GOVERNANCE", "ALL", 0.90));
                    variables["has_agents_governance"] = "true";
                }

                var subCheck = _guard.ValidatePath(normalizedRoot, subDir);
                if (subCheck.IsSuccess)
                {
                    queue.Enqueue((subDir, depth + 1));
                }
            }
        }

        var proposed = BuildProposedConfig(normalizedRoot, signals, variables);
        var overallConfidence = signals.Count == 0
            ? 0.0
            : Math.Round(signals.Average(s => s.Confidence), 2);

        return Result<RepoScanSummary, AppError>.Ok(new RepoScanSummary(
            normalizedRoot,
            filesScanned,
            signals,
            proposed,
            overallConfidence));
    }

    private static ProjectConfig BuildProposedConfig(
        string rootPath,
        List<DetectedStackSignal> signals,
        Dictionary<string, string> variables)
    {
        var projectName = Path.GetFileName(rootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var hasDesktop = signals.Any(s => s.Platform == "DESKTOP_NATIVE");
        var hasWeb = signals.Any(s => s.Platform == "WEB_FULLSTACK");

        var platform = hasDesktop && !hasWeb
            ? "DESKTOP_NATIVE"
            : hasWeb && !hasDesktop
                ? "WEB_FULLSTACK"
                : signals.OrderByDescending(s => s.Confidence).FirstOrDefault()?.Platform ?? "DESKTOP_NATIVE";

        if (platform == "ALL")
        {
            platform = "DESKTOP_NATIVE";
        }

        var rawTopStack = signals
            .Where(s => s.Platform == platform)
            .OrderByDescending(s => s.Confidence)
            .FirstOrDefault()?.StackKey;

        var topStack = platform.Equals("WEB_FULLSTACK", StringComparison.OrdinalIgnoreCase)
            ? "NEXTJS_NESTJS_DRIZZLE"
            : string.Equals(rawTopStack, "RUST", StringComparison.OrdinalIgnoreCase)
                ? "TAURI_RUST_REACT"
                : "DOTNET_10_WINUI3";

        var infraMode = variables.TryGetValue("infraMode", out var infra)
            ? infra
            : (platform == "DESKTOP_NATIVE" ? "LOCAL_EMBEDDED" : "DOCKER_COMPOSE");

        return new ProjectConfig
        {
            SchemaVersion = 1,
            ProjectName = projectName,
            Platform = platform,
            Stack = topStack,
            InfraMode = infraMode,
            DesktopTopology = platform == "DESKTOP_NATIVE" ? "LOCAL_EMBEDDED" : "CLIENT_SERVER",
            DesktopStack = platform == "DESKTOP_NATIVE" ? topStack : null,
            WebStack = platform == "WEB_FULLSTACK" ? topStack : null,
            Variables = variables
        };
    }

    private static async Task<string> ReadTextSafeAsync(string filePath, CancellationToken ct)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (info.Length > MaxManifestBytes)
            {
                return string.Empty;
            }

            await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs);
            return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            return string.Empty;
        }
    }
}
