using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PromptForge.App.Services;
using PromptForge.Domain.Models;

namespace PromptForge.App.Dialogs;

public sealed record ProjectDialogResult(string Name, string Platform, string Stack);

public sealed class CreateOrRenameProjectDialog
{
    private readonly ILocalizationService _loc;
    private readonly DialogService _dialogs;

    public CreateOrRenameProjectDialog(ILocalizationService loc, DialogService dialogs)
    {
        _loc = loc;
        _dialogs = dialogs;
    }

    public async Task<ProjectDialogResult?> ShowAsync(
        XamlRoot xamlRoot,
        bool isRename,
        string initialName = "",
        string initialPlatform = "DESKTOP_NATIVE",
        string initialStack = "DOTNET_10_WINUI3")
    {
        var nameBox = new TextBox
        {
            Header = _loc.GetString("Wizard_Field_ProjectName"),
            Text = initialName,
            MinWidth = 340
        };

        var platformCombo = new ComboBox
        {
            Header = _loc.GetString("Wizard_Field_Platform"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Visibility = isRename ? Visibility.Collapsed : Visibility.Visible
        };
        platformCombo.Items.Add(new ComboBoxItem { Content = _loc.GetString("Option_Platform_Desktop"), Tag = "DESKTOP_NATIVE" });
        platformCombo.Items.Add(new ComboBoxItem { Content = _loc.GetString("Option_Platform_Web"), Tag = "WEB_FULLSTACK" });
        platformCombo.SelectedIndex = initialPlatform.Equals("WEB_FULLSTACK", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

        var stackCombo = new ComboBox
        {
            Header = _loc.GetString("Wizard_Field_Stack"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Visibility = isRename ? Visibility.Collapsed : Visibility.Visible
        };

        void PopulateStacks(string platform, string? preferred)
        {
            stackCombo.Items.Clear();
            if (platform.Equals("WEB_FULLSTACK", StringComparison.OrdinalIgnoreCase))
            {
                stackCombo.Items.Add(new ComboBoxItem { Content = _loc.GetString("Option_Stack_NextNestDrizzle"), Tag = "NEXTJS_NESTJS_DRIZZLE" });
                stackCombo.SelectedIndex = 0;
            }
            else
            {
                stackCombo.Items.Add(new ComboBoxItem { Content = _loc.GetString("Option_Stack_DotNetWinUI3"), Tag = "DOTNET_10_WINUI3" });
                stackCombo.Items.Add(new ComboBoxItem { Content = _loc.GetString("Option_Stack_Tauri"), Tag = "TAURI_RUST_REACT" });
                stackCombo.SelectedIndex = string.Equals(preferred, "TAURI_RUST_REACT", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            }
        }

        PopulateStacks(initialPlatform, initialStack);
        platformCombo.SelectionChanged += (_, _) =>
        {
            var plat = (platformCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "DESKTOP_NATIVE";
            PopulateStacks(plat, null);
        };

        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(nameBox);
        if (!isRename)
        {
            content.Children.Add(platformCombo);
            content.Children.Add(stackCombo);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = isRename ? _loc.GetString("Projects_Rename") : _loc.GetString("Projects_NewProject"),
            Content = content,
            PrimaryButtonText = _loc.GetString("Action_Save"),
            CloseButtonText = _loc.GetString("Action_Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(initialName)
        };

        nameBox.TextChanged += (_, _) =>
            dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(nameBox.Text);

        var res = await _dialogs.ShowTrackedDialogAsync(dialog);
        if (res != ContentDialogResult.Primary)
        {
            return null;
        }

        var selectedPlat = (platformCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? initialPlatform;
        var selectedStack = (stackCombo.SelectedItem as ComboBoxItem)?.Tag as string
            ?? StackPresetDefaults.GetDefaultStackForPlatform(selectedPlat);
        return new ProjectDialogResult(nameBox.Text.Trim(), selectedPlat, selectedStack);
    }
}
