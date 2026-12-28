using System.Diagnostics;

// Root launcher entrypoint so `dotnet build` and `dotnet run` work directly at repo root.
internal static class LauncherStub
{
    public static int Main(string[] args)
    {
#if DEBUG
        const string config = "Debug";
#else
        const string config = "Release";
#endif
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PromptForgeStudio.csproj")))
        {
            dir = dir.Parent;
        }

        if (dir is null)
        {
            Console.Error.WriteLine("[PromptForge] Could not locate repository root.");
            return 1;
        }

        var appDir = Path.Combine(dir.FullName, "src", "PromptForge.App", "bin", "x64", config, "net10.0-windows10.0.19041.0", "win-x64");
        var exePath = Path.Combine(appDir, "PromptForge.App.exe");
        if (!File.Exists(exePath))
        {
            Console.Error.WriteLine($"[PromptForge] Built executable not found at: {exePath}");
            return 1;
        }

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = appDir,
            UseShellExecute = false
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = Process.Start(psi);
        if (proc is null)
        {
            Console.Error.WriteLine("[PromptForge] Failed to start PromptForge.App.exe.");
            return 1;
        }

        proc.WaitForExit();
        return proc.ExitCode;
    }
}
