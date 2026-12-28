using PromptForge.Infrastructure.Storage;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace PromptForge.Infrastructure.Logging;

public static class SerilogConfiguration
{
    private const string OutputTemplate =
        "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz}] [{Level:u3}] [cid:{CorrelationId}] {SourceContext} {Message:lj}{NewLine}{Exception}";

    public static Logger CreateLogger(AppPaths appPaths)
    {
        ArgumentNullException.ThrowIfNull(appPaths);
        appPaths.EnsureDirectoriesExist();

        var logPath = Path.Combine(appPaths.LogsDirectory, "app-.log");

        return new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .Enrich.With(new SecretScrubbingEnricher())
            .WriteTo.File(
                path: logPath,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true,
                outputTemplate: OutputTemplate)
            .CreateLogger();
    }
}
