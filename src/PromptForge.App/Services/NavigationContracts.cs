namespace PromptForge.App.Services;

public enum DirtyLeaveChoice
{
    Stay = 0,
    SaveAndLeave = 1,
    DiscardAndLeave = 2
}

/// <summary>
/// Dual Dirty State Guard contract implemented by ViewModels with editable state.
/// Guards both Sidebar navigation and AppWindow.Closing.
/// </summary>
public interface INavigationGuard
{
    bool HasUnsavedChanges { get; }
    Task<bool> CanLeaveAsync();
}

/// <summary>
/// Lifecycle contract for every Page ViewModel.
/// OnNavigatedFrom MUST call Deactivate() to cancel local CTS and detach subscriptions.
/// </summary>
public interface IActivatableViewModel
{
    Task ActivateAsync(CancellationToken ct = default);
    void Deactivate();
    Task RefreshAsync(CancellationToken ct = default);
}

public interface IShortcutCapablePage
{
    INavigationGuard? NavigationGuard { get; }
    Task HandleSaveShortcutAsync();
    Task HandleCopyPrimaryShortcutAsync();
    Task HandleExportShortcutAsync();
    Task HandleRefreshShortcutAsync();
    Task HandleDeleteShortcutAsync() => Task.CompletedTask;
}
