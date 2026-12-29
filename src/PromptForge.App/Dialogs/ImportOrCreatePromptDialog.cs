using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PromptForge.App.Dialogs;

public sealed record CustomPromptBlockDraft(
    string Title,
    string Slug,
    string PhaseKey,
    string PlatformKey,
    string ContentMd);

public sealed class ImportOrCreatePromptDialog
{
    private readonly ILocalizationService _loc;
    private readonly DialogService _dialogs;
    private readonly AppStateService _appState;
    private readonly ITemplateValidator _templateValidator;

    public ImportOrCreatePromptDialog(
        ILocalizationService loc,
        DialogService dialogs,
        AppStateService appState,
        ITemplateValidator templateValidator)
    {
        _loc = loc;
        _dialogs = dialogs;
        _appState = appState;
        _templateValidator = templateValidator;
    }

    public async Task<CustomPromptBlockDraft?> ShowAsync(
        XamlRoot xamlRoot,
        string defaultPhaseKey = "phase_0",
        string defaultPlatformKey = "DESKTOP_NATIVE",
        IReadOnlyList<string>? availablePhases = null)
    {
        var monoFont = Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("AppMonoFont", out var fObj) && fObj is FontFamily ff
            ? ff
            : new FontFamily("Cascadia Code");

        var importFileBtn = new Button
        {
            Content = _loc.GetString("PromptDialog_ImportFileBtn"),
            HorizontalAlignment = HorizontalAlignment.Left
        };

        var titleBox = new TextBox
        {
            Header = _loc.GetString("PromptDialog_TitleHeader"),
            PlaceholderText = "Custom Prompt Block"
        };

        var slugBox = new TextBox
        {
            Header = _loc.GetString("PromptDialog_SlugHeader"),
            PlaceholderText = "custom-prompt-block",
            FontFamily = monoFont
        };

        var phaseCombo = new ComboBox
        {
            Header = _loc.GetString("PromptDialog_PhaseHeader"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var phases = availablePhases is { Count: > 0 }
            ? availablePhases.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : ["phase_0", "phase_1", "phase_2", "phase_3", "phase_4"];
        var phaseIdx = 0;
        for (var i = 0; i < phases.Count; i++)
        {
            var pk = phases[i];
            var label = pk.StartsWith("phase_", StringComparison.OrdinalIgnoreCase)
                ? $"Phase {pk[6..].Replace('_', ' ')}"
                : pk.Replace('_', ' ');
            phaseCombo.Items.Add(new ComboBoxItem { Content = label, Tag = pk });
            if (pk.Equals(defaultPhaseKey, StringComparison.OrdinalIgnoreCase))
            {
                phaseIdx = i;
            }
        }
        phaseCombo.SelectedIndex = phaseIdx;

        var platformCombo = new ComboBox
        {
            Header = _loc.GetString("PromptDialog_PlatformHeader"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        platformCombo.Items.Add(new ComboBoxItem { Content = _loc.GetString("Option_Platform_Desktop"), Tag = "DESKTOP_NATIVE" });
        platformCombo.Items.Add(new ComboBoxItem { Content = _loc.GetString("Option_Platform_Web"), Tag = "WEB_FULLSTACK" });
        platformCombo.SelectedIndex = defaultPlatformKey.Equals("WEB_FULLSTACK", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

        var metaRow = new Grid { ColumnSpacing = 10 };
        metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(phaseCombo, 0);
        Grid.SetColumn(platformCombo, 1);
        metaRow.Children.Add(phaseCombo);
        metaRow.Children.Add(platformCombo);

        var validationBar = new InfoBar
        {
            Severity = InfoBarSeverity.Error,
            IsOpen = false,
            IsClosable = false
        };

        var contentBox = new TextBox
        {
            Header = _loc.GetString("PromptDialog_ContentHeader"),
            PlaceholderText = _loc.GetString("PromptDialog_ContentPlaceholder"),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = monoFont,
            FontSize = 12,
            MinHeight = 190,
            MaxHeight = 280
        };
        ScrollViewer.SetVerticalScrollBarVisibility(contentBox, ScrollBarVisibility.Auto);

        var root = new StackPanel { Spacing = 10, MinWidth = 420, MaxWidth = 640 };
        root.Children.Add(importFileBtn);
        root.Children.Add(titleBox);
        root.Children.Add(slugBox);
        root.Children.Add(metaRow);
        root.Children.Add(validationBar);
        root.Children.Add(contentBox);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = _loc.GetString("PromptDialog_Title"),
            Content = root,
            PrimaryButtonText = _loc.GetString("Action_Save"),
            CloseButtonText = _loc.GetString("Action_Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false
        };

        void ValidateForm()
        {
            var hasContent = !string.IsNullOrWhiteSpace(contentBox.Text);
            if (!hasContent)
            {
                validationBar.IsOpen = false;
                dialog.IsPrimaryButtonEnabled = false;
                return;
            }

            var slugPreview = BuildSlug(slugBox.Text, titleBox.Text);
            var valRes = _templateValidator.Validate(contentBox.Text, slugPreview);
            if (valRes.IsFailure && valRes.Error is not null)
            {
                validationBar.Title = valRes.Error.Code;
                validationBar.Message = _loc.GetErrorMessage(valRes.Error);
                validationBar.IsOpen = true;
                dialog.IsPrimaryButtonEnabled = false;
                return;
            }

            validationBar.IsOpen = false;
            dialog.IsPrimaryButtonEnabled = true;
        }

        importFileBtn.Click += async (_, _) =>
        {
            var picker = new FileOpenPicker();
            var hwnd = _appState.MainWindowHandle != 0
                ? _appState.MainWindowHandle
                : Process.GetCurrentProcess().MainWindowHandle;
            InitializeWithWindow.Initialize(picker, hwnd);
            picker.FileTypeFilter.Add(".md");
            picker.FileTypeFilter.Add(".txt");
            picker.FileTypeFilter.Add(".prompt");
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            var text = await File.ReadAllTextAsync(file.Path);
            contentBox.Text = text;
            if (string.IsNullOrWhiteSpace(titleBox.Text))
            {
                titleBox.Text = Path.GetFileNameWithoutExtension(file.Name);
            }

            if (string.IsNullOrWhiteSpace(slugBox.Text))
            {
                slugBox.Text = BuildSlug(string.Empty, Path.GetFileNameWithoutExtension(file.Name));
            }

            ValidateForm();
        };

        titleBox.TextChanged += (_, _) => ValidateForm();
        slugBox.TextChanged += (_, _) => ValidateForm();
        contentBox.TextChanged += (_, _) => ValidateForm();

        var result = await _dialogs.ShowTrackedDialogAsync(dialog);
        if (result != ContentDialogResult.Primary)
        {
            return null;
        }

        var finalTitle = string.IsNullOrWhiteSpace(titleBox.Text) ? "Custom Prompt Block" : titleBox.Text.Trim();
        var finalSlug = BuildSlug(slugBox.Text, finalTitle);
        var finalPhase = (phaseCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? defaultPhaseKey;
        var finalPlatform = (platformCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? defaultPlatformKey;

        return new CustomPromptBlockDraft(finalTitle, finalSlug, finalPhase, finalPlatform, contentBox.Text);
    }

    private static string BuildSlug(string rawSlug, string fallbackTitle)
    {
        var source = string.IsNullOrWhiteSpace(rawSlug) ? fallbackTitle : rawSlug;
        var cleaned = Regex.Replace(source.Trim().ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        return string.IsNullOrWhiteSpace(cleaned) ? $"custom-{Guid.NewGuid():N}"[..16] : cleaned;
    }
}
