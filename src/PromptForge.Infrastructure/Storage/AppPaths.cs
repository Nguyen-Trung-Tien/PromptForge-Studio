using PromptForge.Application.Ports;

namespace PromptForge.Infrastructure.Storage;

public sealed class AppPaths : IAppPaths
{
    public string BaseDirectory { get; }
    public string DataDirectory { get; }
    public string DatabasePath { get; }
    public string BackupsDirectory { get; }
    public string LogsDirectory { get; }
    public string VaultDirectory { get; }
    public string UpdatesDirectory { get; }
    public string PendingCleanupPath { get; }
    public string ConfigPath { get; }

    public AppPaths(string? baseDirectory = null)
    {
        BaseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PromptForgeStudio")
            : Path.GetFullPath(baseDirectory);

        DataDirectory = Path.Combine(BaseDirectory, "data");
        DatabasePath = Path.Combine(DataDirectory, "promptforge.db");
        BackupsDirectory = Path.Combine(BaseDirectory, "backups");
        LogsDirectory = Path.Combine(BaseDirectory, "logs");
        VaultDirectory = Path.Combine(BaseDirectory, "vault");
        UpdatesDirectory = Path.Combine(BaseDirectory, "updates");
        PendingCleanupPath = Path.Combine(UpdatesDirectory, "pending_cleanup.json");
        ConfigPath = Path.Combine(BaseDirectory, "config.json");
    }

    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(BaseDirectory);
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(BackupsDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(VaultDirectory);
        Directory.CreateDirectory(UpdatesDirectory);
    }
}
