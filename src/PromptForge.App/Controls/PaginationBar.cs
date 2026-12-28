using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using PromptForge.App.Services;

namespace PromptForge.App.Controls;

public sealed record PaginationChangedEventArgs(int Page, int PageSize, int Skip, int Take);

/// <summary>
/// Reusable pagination bar following PromptForge Fluent semantic tokens,
/// tabular numerals, zero hardcoded colors, and full vi-VN / en-US localization.
/// </summary>
public sealed class PaginationBar : UserControl
{
    private static readonly int[] DefaultPageSizes = [10, 25, 50, 100];

    private readonly Border _border;
    private readonly TextBlock _summaryText;
    private readonly ComboBox _pageSizeCombo;
    private readonly Button _firstBtn;
    private readonly Button _prevBtn;
    private readonly TextBlock _pageInfoText;
    private readonly Button _nextBtn;
    private readonly Button _lastBtn;

    private bool _suppressEvents;
    private int _currentPage = 1;
    private int _pageSize = 25;
    private int _totalItems;
    private string _summaryFormat = "Showing {0}–{1} of {2}";
    private string _pageOfFormat = "Page {0} of {1}";
    private string _perPageFormat = "{0} / page";

    public event EventHandler<PaginationChangedEventArgs>? PageChanged;

    public int CurrentPage
    {
        get => _currentPage;
        set
        {
            var clamped = Math.Clamp(value, 1, TotalPages);
            if (_currentPage == clamped)
            {
                return;
            }

            _currentPage = clamped;
            UpdateVisualState();
            RaisePageChanged();
        }
    }

    public int PageSize
    {
        get => _pageSize;
        set
        {
            var normalized = Math.Max(1, value);
            if (_pageSize == normalized)
            {
                return;
            }

            _pageSize = normalized;
            _currentPage = 1;
            SyncPageSizeSelection();
            UpdateVisualState();
            RaisePageChanged();
        }
    }

    public int TotalItems
    {
        get => _totalItems;
        set
        {
            _totalItems = Math.Max(0, value);
            _currentPage = Math.Clamp(_currentPage, 1, TotalPages);
            UpdateVisualState();
        }
    }

    public int TotalPages => Math.Max(1, (int)Math.Ceiling(_totalItems / (double)Math.Max(1, _pageSize)));

    public PaginationBar()
    {
        var monoFont = Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("AppMonoFont", out var fObj) && fObj is FontFamily ff
            ? ff
            : new FontFamily("Cascadia Code");

        _summaryText = new TextBlock
        {
            FontFamily = monoFont,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        Typography.SetNumeralAlignment(_summaryText, FontNumeralAlignment.Tabular);

        _pageSizeCombo = new ComboBox
        {
            MinWidth = 104,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        PopulatePageSizeItems();
        _pageSizeCombo.SelectionChanged += OnPageSizeSelectionChanged;

        _firstBtn = CreateNavButton("\uE892", (_, _) => NavigateTo(1));
        _prevBtn = CreateNavButton("\uE76B", (_, _) => NavigateTo(_currentPage - 1));
        _nextBtn = CreateNavButton("\uE76C", (_, _) => NavigateTo(_currentPage + 1));
        _lastBtn = CreateNavButton("\uE893", (_, _) => NavigateTo(TotalPages));

        _pageInfoText = new TextBlock
        {
            FontFamily = monoFont,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 4, 0)
        };
        Typography.SetNumeralAlignment(_pageInfoText, FontNumeralAlignment.Tabular);

        var navPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        navPanel.Children.Add(_pageSizeCombo);
        navPanel.Children.Add(_firstBtn);
        navPanel.Children.Add(_prevBtn);
        navPanel.Children.Add(_pageInfoText);
        navPanel.Children.Add(_nextBtn);
        navPanel.Children.Add(_lastBtn);

        var root = new Grid { ColumnSpacing = 12 };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_summaryText, 0);
        Grid.SetColumn(navPanel, 1);
        root.Children.Add(_summaryText);
        root.Children.Add(navPanel);

        _border = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 8, 0, 0),
            Margin = new Thickness(0, 6, 0, 0),
            Child = root
        };
        Content = _border;

        Loaded += (_, _) => ApplyTheme();
        ActualThemeChanged += (_, _) => ApplyTheme();
        UpdateVisualState();
    }

    public void ApplyLocalizedLabels(ILocalizationService loc)
    {
        _summaryFormat = loc.GetString("Pagination_Summary");
        _pageOfFormat = loc.GetString("Pagination_PageOf");
        _perPageFormat = loc.GetString("Pagination_PerPage");

        SetButtonLabel(_firstBtn, loc.GetString("Pagination_First"));
        SetButtonLabel(_prevBtn, loc.GetString("Pagination_Prev"));
        SetButtonLabel(_nextBtn, loc.GetString("Pagination_Next"));
        SetButtonLabel(_lastBtn, loc.GetString("Pagination_Last"));

        PopulatePageSizeItems();
        UpdateVisualState();
    }

    public void Reset()
    {
        _currentPage = 1;
        UpdateVisualState();
    }

    public void SetState(int totalItems, int currentPage, int? pageSize = null)
    {
        if (pageSize.HasValue)
        {
            _pageSize = Math.Max(1, pageSize.Value);
            SyncPageSizeSelection();
        }

        _totalItems = Math.Max(0, totalItems);
        _currentPage = Math.Clamp(currentPage, 1, TotalPages);
        UpdateVisualState();
    }

    public IReadOnlyList<T> Slice<T>(IReadOnlyList<T> items)
    {
        _totalItems = items.Count;
        _currentPage = Math.Clamp(_currentPage, 1, TotalPages);
        UpdateVisualState();

        if (items.Count == 0)
        {
            return [];
        }

        var skip = (_currentPage - 1) * _pageSize;
        var count = Math.Min(_pageSize, items.Count - skip);
        var result = new List<T>(count);
        for (var i = 0; i < count; i++)
        {
            result.Add(items[skip + i]);
        }

        return result;
    }

    private void NavigateTo(int page)
    {
        var target = Math.Clamp(page, 1, TotalPages);
        if (target == _currentPage)
        {
            return;
        }

        _currentPage = target;
        UpdateVisualState();
        RaisePageChanged();
    }

    private void OnPageSizeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents)
        {
            return;
        }

        if (_pageSizeCombo.SelectedItem is ComboBoxItem cbi && cbi.Tag is int size && size != _pageSize)
        {
            _pageSize = size;
            _currentPage = 1;
            UpdateVisualState();
            RaisePageChanged();
        }
    }

    private void PopulatePageSizeItems()
    {
        _suppressEvents = true;
        try
        {
            _pageSizeCombo.Items.Clear();
            foreach (var size in DefaultPageSizes)
            {
                _pageSizeCombo.Items.Add(new ComboBoxItem
                {
                    Content = string.Format(_perPageFormat, size),
                    Tag = size
                });
            }

            SyncPageSizeSelection();
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void SyncPageSizeSelection()
    {
        _suppressEvents = true;
        try
        {
            ComboBoxItem? match = null;
            foreach (var item in _pageSizeCombo.Items.OfType<ComboBoxItem>())
            {
                if (item.Tag is int s && s == _pageSize)
                {
                    match = item;
                    break;
                }
            }

            _pageSizeCombo.SelectedItem = match ?? _pageSizeCombo.Items.FirstOrDefault();
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void UpdateVisualState()
    {
        Visibility = _totalItems == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_totalItems == 0)
        {
            return;
        }

        var start = ((_currentPage - 1) * _pageSize) + 1;
        var end = Math.Min(_currentPage * _pageSize, _totalItems);
        _summaryText.Text = string.Format(_summaryFormat, start, end, _totalItems);
        _pageInfoText.Text = string.Format(_pageOfFormat, _currentPage, TotalPages);

        var canPrev = _currentPage > 1;
        var canNext = _currentPage < TotalPages;
        _firstBtn.IsEnabled = canPrev;
        _prevBtn.IsEnabled = canPrev;
        _nextBtn.IsEnabled = canNext;
        _lastBtn.IsEnabled = canNext;
    }

    private void RaisePageChanged()
    {
        var skip = (_currentPage - 1) * _pageSize;
        PageChanged?.Invoke(this, new PaginationChangedEventArgs(_currentPage, _pageSize, skip, _pageSize));
    }

    private static Button CreateNavButton(string glyph, RoutedEventHandler onClick)
    {
        var btn = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 11 },
            Padding = new Thickness(7, 5, 7, 5),
            MinWidth = 28,
            MinHeight = 28
        };
        btn.Click += onClick;
        return btn;
    }

    private static void SetButtonLabel(Button btn, string label)
    {
        ToolTipService.SetToolTip(btn, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, label);
    }

    private void ApplyTheme()
    {
        if (ThemeBrushResolver.TryGetBrush(this, "AppBorderBrush", out var brd) && brd is not null)
        {
            _border.BorderBrush = brd;
        }

        if (ThemeBrushResolver.TryGetBrush(this, "AppTextMutedBrush", out var muted) && muted is not null)
        {
            _summaryText.Foreground = muted;
        }

        if (ThemeBrushResolver.TryGetBrush(this, "AppTextPrimaryBrush", out var primary) && primary is not null)
        {
            _pageInfoText.Foreground = primary;
        }
    }
}
