using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using WinRT;

namespace PromptForge.App;

public static class Program
{
    public const string SingleInstanceKey = "PromptForgeStudio.Main";

    [STAThread]
    public static int Main(string[] args)
    {
        ComWrappersSupport.InitializeComWrappers();

        var isRedirected = DecideRedirection();
        if (isRedirected)
        {
            return 0;
        }

        Microsoft.UI.Xaml.Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });

        return 0;
    }

    private static bool DecideRedirection()
    {
        var activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
        var mainInstance = AppInstance.FindOrRegisterForKey(SingleInstanceKey);

        if (mainInstance.IsCurrent)
        {
            mainInstance.Activated += OnMainInstanceActivated;
            return false;
        }

        // Redirect activation to the running primary instance on a background thread
        // to avoid blocking the STA message pump.
        using var redirectCompleted = new ManualResetEventSlim(false);
        _ = Task.Run(async () =>
        {
            try
            {
                await mainInstance.RedirectActivationToAsync(activationArgs).AsTask().ConfigureAwait(false);
            }
            finally
            {
                redirectCompleted.Set();
            }
        });

        redirectCompleted.Wait(TimeSpan.FromSeconds(5));
        return true;
    }

    private static void OnMainInstanceActivated(object? sender, AppActivationArguments args)
    {
        if (Microsoft.UI.Xaml.Application.Current is App app)
        {
            app.BringMainWindowToForeground();
        }
    }
}
