using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;

namespace PromptForge.App.ViewModels;

public sealed record LogLineEntry(string Level, string Timestamp, string CorrelationId, string RawLine);

public sealed partial class SettingsDiagnosticsViewModel : ObservableObject, IActivatableViewModel
{
    private readonly ISecretStorePort _secretStore;
    private readonly IConfigService _configService;
    private readonly IBackupRetentionManager _backupManager;
    private readonly IDiagnosticBundleService _diagnosticBundle;
    private readonly IEnumerable<ILlmProviderPort> _llmProviders;
    private readonly IAppUpdateService _updateService;
    private readonly IAppPaths _paths;
    private readonly ILocalizationService _loc;
    private readonly ThemeService _themeService;
    private readonly DialogService _dialogs;
    private readonly ToastService _toast;
    private readonly AppStateService _appState;

    private CancellationTokenSource? _pageCts;
    private CancellationTokenSource? _updateDownloadCts;
    private List<LogLineEntry> _allLogs = [];
    private AppConfig _currentConfig = AppConfig.CreateDefault();
    private bool _hasLoadedOnce;

    [ObservableProperty] public partial bool IsLoading { get; set; } = true;
    [ObservableProperty] public partial AppError? FatalError { get; set; }
    [ObservableProperty] public partial bool IsTestingConnection { get; set; }

    [ObservableProperty] public partial bool HasOpenAiKey { get; set; }
    [ObservableProperty] public partial bool HasGeminiKey { get; set; }
    [ObservableProperty] public partial bool HasClaudeKey { get; set; }
    [ObservableProperty] public partial bool HasGitHubToken { get; set; }

    [ObservableProperty] public partial string OllamaEndpoint { get; set; } = "http://localhost:11434/v1";
    [ObservableProperty] public partial string OllamaModel { get; set; } = "qwen2.5-coder:7b";
    [ObservableProperty] public partial string PackRegistryUrl { get; set; } = string.Empty;
    [ObservableProperty] public partial string SelectedTheme { get; set; } = "Dark";
    [ObservableProperty] public partial string SelectedLanguage { get; set; } = "vi-VN";
    [ObservableProperty] public partial string LogLevelFilter { get; set; } = "ALL";
    [ObservableProperty] public partial bool IsLogsEmpty { get; set; }
    [ObservableProperty] public partial bool IsLogsFilteredEmpty { get; set; }
    [ObservableProperty] public partial bool IsBackupsEmpty { get; set; }

    // App Auto-Update State
    [ObservableProperty] public partial string UpdateMode { get; set; } = "AutoDownloadAndNotify";
    [ObservableProperty] public partial string UpdateManifestUrl { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsCheckingUpdate { get; set; }
    [ObservableProperty] public partial bool IsDownloadingUpdate { get; set; }
    [ObservableProperty] public partial int? UpdateDownloadPercent { get; set; }
    [ObservableProperty] public partial string UpdateDownloadStatusText { get; set; } = string.Empty;
    [ObservableProperty] public partial string UpdateStatusMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial UpdateManifest? AvailableUpdateManifest { get; set; }
    [ObservableProperty] public partial UpdateDownloadResult? ReadyUpdateDownload { get; set; }

    public ObservableCollection<BackupRecord> Backups { get; } = [];
    public ObservableCollection<LogLineEntry> FilteredLogs { get; } = [];

    public SettingsDiagnosticsViewModel(
        ISecretStorePort secretStore,
        IConfigService configService,
        IBackupRetentionManager backupManager,
        IDiagnosticBundleService diagnosticBundle,
        IEnumerable<ILlmProviderPort> llmProviders,
        IAppUpdateService updateService,
        IAppPaths paths,
        ILocalizationService loc,
        ThemeService themeService,
        DialogService dialogs,
        ToastService toast,
        AppStateService appState)
    {
        _secretStore = secretStore;
        _configService = configService;
        _backupManager = backupManager;
        _diagnosticBundle = diagnosticBundle;
        _llmProviders = llmProviders;
        _updateService = updateService;
        _paths = paths;
        _loc = loc;
        _themeService = themeService;
        _dialogs = dialogs;
        _toast = toast;
        _appState = appState;
    }

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        Deactivate();
        _pageCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await LoadAllAsync(_pageCts.Token);
    }

    public void Deactivate()
    {
        CancelUpdateDownload();
        _pageCts?.Cancel();
        _pageCts?.Dispose();
        _pageCts = null;
    }

    public void CancelUpdateDownload()
    {
        _updateDownloadCts?.Cancel();
        _updateDownloadCts?.Dispose();
        _updateDownloadCts = null;
    }

    public async Task CheckForUpdatesAsync()
    {
        if (IsCheckingUpdate) return;
        IsCheckingUpdate = true;
        FatalError = null;
        try
        {
            var url = string.IsNullOrWhiteSpace(UpdateManifestUrl)
                ? AppConfig.DefaultUpdateManifestUrl
                : UpdateManifestUrl.Trim();
            if (!string.Equals(_currentConfig.UpdateManifestUrl, url, StringComparison.Ordinal))
            {
                _currentConfig = _currentConfig with { UpdateManifestUrl = url, UpdateManifestEtag = null };
                UpdateManifestUrl = url;
                await _configService.SaveAsync(_currentConfig);
            }

            var res = await _updateService.CheckForUpdateAsync(
                url,
                KnowledgeHubViewModel.CurrentAppVersion,
                cachedEtag: null,
                _pageCts?.Token ?? CancellationToken.None);

            if (!res.IsSuccess || res.Value is null)
            {
                FatalError = res.Error;
                return;
            }

            if (!string.Equals(res.Value.Etag, _currentConfig.UpdateManifestEtag, StringComparison.Ordinal))
            {
                _currentConfig = _currentConfig with { UpdateManifestEtag = res.Value.Etag };
                await _configService.SaveAsync(_currentConfig);
            }

            if (res.Value.IsUpdateAvailable && res.Value.Manifest is not null)
            {
                AvailableUpdateManifest = res.Value.Manifest;
                UpdateStatusMessage = $"v{res.Value.Manifest.Version}";
                _toast.Show(_loc.GetString("Settings_UpdatesSection"), $"v{res.Value.Manifest.Version}", ToastSeverity.Info);
            }
            else
            {
                AvailableUpdateManifest = null;
                UpdateStatusMessage = _loc.GetString("Update_UpToDate");
                _toast.Show(_loc.GetString("Settings_UpdatesSection"), _loc.GetString("Update_UpToDate"), ToastSeverity.Success);
            }
        }
        finally
        {
            IsCheckingUpdate = false;
        }
    }

    public async Task DownloadOrApplyUpdateAsync()
    {
        if (ReadyUpdateDownload is not null)
        {
            await _appState.RequestApplyUpdateAsync(ReadyUpdateDownload);
            return;
        }

        if (AvailableUpdateManifest is null || IsDownloadingUpdate) return;

        FatalError = null;
        IsDownloadingUpdate = true;
        UpdateDownloadPercent = 0;
        UpdateDownloadStatusText = AvailableUpdateManifest.FileName;
        _updateDownloadCts?.Cancel();
        _updateDownloadCts?.Dispose();
        _updateDownloadCts = CancellationTokenSource.CreateLinkedTokenSource(_pageCts?.Token ?? CancellationToken.None);

        try
        {
            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                UpdateDownloadPercent = p.Percent;
                UpdateDownloadStatusText = $"{AvailableUpdateManifest.FileName} ({p.SpeedMbPerSecond:F2} MB/s)";
            });

            var res = await _updateService.DownloadAndVerifyAsync(AvailableUpdateManifest, progress, _updateDownloadCts.Token);
            if (!res.IsSuccess || res.Value is null)
            {
                if (res.Error?.Code != ErrorCodes.InternalCancelled)
                {
                    FatalError = res.Error;
                }

                return;
            }

            ReadyUpdateDownload = res.Value;
            _appState.SetReadyUpdate(res.Value);
            UpdateStatusMessage = $"{_loc.GetString("Update_ReadyToInstall")} v{res.Value.TargetVersion}";
            _toast.Show(_loc.GetString("Settings_UpdatesSection"), UpdateStatusMessage, ToastSeverity.Success);
        }
        finally
        {
            IsDownloadingUpdate = false;
            UpdateDownloadPercent = null;
        }
    }

    public Task RefreshAsync(CancellationToken ct = default) => LoadAllAsync(ct);

    public async Task SaveSecretAsync(string keyName, string plaintext)
    {
        if (string.IsNullOrWhiteSpace(plaintext)) return;
        var res = await _secretStore.SetSecretAsync(keyName, plaintext.Trim());
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        await RefreshSecretFlagsAsync();
        _toast.Show(_loc.GetString("Settings_VaultSection"), $"{keyName}: {_loc.GetString("Settings_Configured")}", ToastSeverity.Success);
    }

    public async Task ClearSecretAsync(string keyName)
    {
        var confirmed = await _dialogs.ShowConfirmAsync(
            _loc.GetString("Settings_ClearKey"),
            keyName,
            _loc.GetString("Action_Delete"),
            isDanger: true);
        if (!confirmed) return;

        var res = await _secretStore.DeleteSecretAsync(keyName);
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        await RefreshSecretFlagsAsync();
    }

    public string TestingProviderKey { get; private set; } = string.Empty;

    public async Task TestLlmConnectionAsync(string providerKey)
    {
        TestingProviderKey = providerKey;
        IsTestingConnection = true;
        FatalError = null;
        try
        {
            var provider = _llmProviders.FirstOrDefault(p => p.ProviderKey.Equals(providerKey, StringComparison.OrdinalIgnoreCase));
            if (provider is null) return;

            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var opts = new LlmRequestOptions(
                Model: OllamaModel,
                BaseUrl: providerKey == "ollama-compatible" ? OllamaEndpoint : null,
                SecretKeyName: providerKey switch
                {
                    "openai" => "openai_api_key",
                    "gemini" => "gemini_api_key",
                    "claude" => "claude_api_key",
                    _ => null
                });

            var res = await provider.ListAvailableModelsAsync(opts, timeoutCts.Token);
            if (!res.IsSuccess || res.Value is null)
            {
                FatalError = res.Error;
                return;
            }

            _toast.Show(providerKey, $"Connected ({res.Value.Count} models)", ToastSeverity.Success);
        }
        finally
        {
            TestingProviderKey = string.Empty;
            IsTestingConnection = false;
        }
    }

    public async Task SavePreferencesAsync()
    {
        _currentConfig = _currentConfig with
        {
            ThemeMode = SelectedTheme,
            Language = SelectedLanguage,
            ActivePackRegistryUrl = PackRegistryUrl.Trim(),
            LlmEndpoint = OllamaEndpoint.Trim(),
            LlmModel = OllamaModel.Trim(),
            UpdateMode = UpdateMode,
            UpdateManifestUrl = UpdateManifestUrl.Trim()
        };

        var res = await _configService.SaveAsync(_currentConfig);
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        _themeService.ApplyTheme(SelectedTheme);
        _loc.SetLanguage(SelectedLanguage);
        _toast.Show(_loc.GetString("Settings_Title"), _loc.GetString("Action_Save"), ToastSeverity.Success);
    }

    public async Task CreateManualBackupAsync()
    {
        var res = await _backupManager.CreateBackupAsync("manual_settings");
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        await LoadBackupsAsync();
        _toast.Show(_loc.GetString("Settings_BackupsSection"), res.Value!.FileName, ToastSeverity.Success);
    }

    public void OpenBackupFolder()
    {
        Directory.CreateDirectory(_paths.BackupsDirectory);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_paths.BackupsDirectory}\"") { UseShellExecute = true });
    }

    public async Task ExportDiagnosticBundleAsync(int dpiScalePercent = 100)
    {
        var outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PromptForgeDiagnostics");
        Directory.CreateDirectory(outDir);

        var res = await _diagnosticBundle.ExportBundleAsync(outDir, KnowledgeHubViewModel.CurrentAppVersion, dpiScalePercent);
        if (!res.IsSuccess || string.IsNullOrWhiteSpace(res.Value))
        {
            FatalError = res.Error;
            return;
        }

        var zipPath = res.Value;
        _toast.Show(
            _loc.GetString("Settings_DiagnosticsSection"),
            _loc.GetString("Settings_BundleExportedToast"),
            ToastSeverity.Success,
            _loc.GetString("Action_OpenInExplorer"),
            () => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{zipPath}\"") { UseShellExecute = true }));
    }

    public void ApplyLogFilter(string level)
    {
        LogLevelFilter = level;
        FilteredLogs.Clear();
        var matches = _allLogs.Where(l => level == "ALL" || l.Level.Equals(level, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var m in matches) FilteredLogs.Add(m);
        IsLogsEmpty = _allLogs.Count == 0;
        IsLogsFilteredEmpty = _allLogs.Count > 0 && FilteredLogs.Count == 0;
    }

    public async Task ClearLogsAsync()
    {
        var confirmed = await _dialogs.ShowConfirmAsync(
            _loc.GetString("Settings_ClearLogsConfirmTitle"),
            _loc.GetString("Settings_ClearLogsConfirmMsg"),
            _loc.GetString("Settings_ClearLogs"),
            isDanger: true);
        if (!confirmed)
        {
            return;
        }

        FatalError = null;
        var clearedCount = 0;

        if (Directory.Exists(_paths.LogsDirectory))
        {
            var files = Directory.GetFiles(_paths.LogsDirectory, "*.log");
            foreach (var file in files)
            {
                try
                {
                    File.Delete(file);
                    clearedCount++;
                }
                catch (IOException)
                {
                    try
                    {
                        using var fs = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                        fs.SetLength(0);
                        clearedCount++;
                    }
                    catch
                    {
                        // Best-effort truncate if locked exclusively
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    // Skip inaccessible log file
                }
            }
        }

        _allLogs.Clear();
        ApplyLogFilter(LogLevelFilter);
        _toast.Show(
            _loc.GetString("Settings_DiagnosticsSection"),
            string.Format(_loc.GetString("Settings_LogsClearedToast"), clearedCount),
            ToastSeverity.Success);
    }

    private async Task LoadAllAsync(CancellationToken ct)
    {
        if (!_hasLoadedOnce)
        {
            IsLoading = true;
        }

        FatalError = null;
        try
        {
            var cfgRes = await _configService.LoadAsync(ct);
            if (cfgRes.IsSuccess && cfgRes.Value is not null)
            {
                _currentConfig = cfgRes.Value.Config;
                SelectedTheme = _currentConfig.ThemeMode;
                SelectedLanguage = _currentConfig.Language;
                PackRegistryUrl = _currentConfig.ActivePackRegistryUrl;
                OllamaEndpoint = _currentConfig.LlmEndpoint;
                OllamaModel = _currentConfig.LlmModel;
                UpdateMode = _currentConfig.UpdateMode;
                UpdateManifestUrl = _currentConfig.UpdateManifestUrl;
                ReadyUpdateDownload = _appState.ReadyUpdate;
            }

            await RefreshSecretFlagsAsync();
            await LoadBackupsAsync();
            LoadRecentLogs();
            _hasLoadedOnce = true;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task RefreshSecretFlagsAsync()
    {
        HasOpenAiKey = (await _secretStore.HasSecretAsync("openai_api_key")).Value;
        HasGeminiKey = (await _secretStore.HasSecretAsync("gemini_api_key")).Value;
        HasClaudeKey = (await _secretStore.HasSecretAsync("claude_api_key")).Value;
        HasGitHubToken = (await _secretStore.HasSecretAsync("github_token")).Value;
    }

    public async Task RestoreBackupAsync(BackupRecord backup)
    {
        var confirmed = await _dialogs.ShowConfirmAsync(
            _loc.GetString("Settings_RestoreConfirmTitle"),
            string.Format(_loc.GetString("Settings_RestoreConfirmMsg"), backup.FileName),
            _loc.GetString("Settings_RestoreBackup"),
            isDanger: true);

        if (!confirmed) return;

        var res = await _backupManager.RestoreBackupAsync(backup.FullPath);
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        await LoadBackupsAsync();
        _toast.Show(
            _loc.GetString("Settings_BackupsSection"),
            _loc.GetString("Settings_RestoreSuccessToast"),
            ToastSeverity.Success);
    }

    public async Task DeleteBackupAsync(BackupRecord backup)
    {
        var confirmed = await _dialogs.ShowConfirmAsync(
            _loc.GetString("Settings_DeleteBackupConfirmTitle"),
            string.Format(_loc.GetString("Settings_DeleteBackupConfirmMsg"), backup.FileName),
            _loc.GetString("Action_Delete"),
            isDanger: true);

        if (!confirmed) return;

        try
        {
            var backupsRoot = Path.GetFullPath(_paths.BackupsDirectory);
            var targetFull = Path.GetFullPath(backup.FullPath);
            if (targetFull.StartsWith(backupsRoot, StringComparison.OrdinalIgnoreCase) && File.Exists(targetFull))
            {
                File.Delete(targetFull);
            }

            await LoadBackupsAsync();
            _toast.Show(
                _loc.GetString("Settings_BackupsSection"),
                string.Format(_loc.GetString("Settings_DeleteBackupSuccessToast"), backup.FileName),
                ToastSeverity.Success);
        }
        catch (IOException ex)
        {
            FatalError = AppError.Create(ErrorCodes.IoFileLocked, technicalDetail: ex.Message);
        }
    }

    private async Task LoadBackupsAsync()
    {
        Backups.Clear();
        var res = await _backupManager.ListBackupsAsync();
        if (res.IsSuccess && res.Value is not null)
        {
            foreach (var b in res.Value) Backups.Add(b);
        }

        IsBackupsEmpty = Backups.Count == 0;
    }

    private void LoadRecentLogs()
    {
        _allLogs.Clear();
        if (!Directory.Exists(_paths.LogsDirectory)) return;

        var latestLog = Directory.GetFiles(_paths.LogsDirectory, "*.log")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        if (latestLog is null) return;

        try
        {
            using var fs = new FileStream(latestLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs);
            var lines = new List<string>();
            while (sr.ReadLine() is { } line) lines.Add(line);

            foreach (var line in lines.TakeLast(120).Reverse())
            {
                var level = line.Contains("[ERR]", StringComparison.OrdinalIgnoreCase) || line.Contains("[FTL]", StringComparison.OrdinalIgnoreCase)
                    ? "ERROR"
                    : line.Contains("[WRN]", StringComparison.OrdinalIgnoreCase)
                        ? "WARNING"
                        : "INFO";
                _allLogs.Add(new LogLineEntry(level, string.Empty, ExtractCorrelationId(line), line));
            }
        }
        catch
        {
            // Non-fatal log read error
        }

        ApplyLogFilter(LogLevelFilter);
    }

    private static string ExtractCorrelationId(string line)
    {
        var idx = line.IndexOf("CorrelationId=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return string.Empty;
        var rest = line[(idx + "CorrelationId=".Length)..];
        var end = rest.IndexOfAny([' ', ',', ']', ')']);
        return end > 0 ? rest[..end] : rest;
    }
}
