using Microsoft.Data.Sqlite;
using PromptForge.Infrastructure.Storage;

namespace PromptForge.Infrastructure.Tests;

public sealed class TempAppPaths : IDisposable
{
    public AppPaths Paths { get; }

    public TempAppPaths()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "PromptForgeStudioTests",
            Guid.NewGuid().ToString("N"));
        Paths = new AppPaths(root);
        Paths.EnsureDirectoriesExist();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(Paths.BaseDirectory))
            {
                Directory.Delete(Paths.BaseDirectory, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort temp cleanup
        }
    }
}
