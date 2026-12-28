using System.ComponentModel;
using System.Xml.Linq;
using PromptForge.Domain.Common;

namespace PromptForge.App.Services;

public interface ILocalizationService : INotifyPropertyChanged
{
    string CurrentLanguage { get; }
    string this[string key] { get; }
    event EventHandler<string>? LanguageChanged;

    string GetString(string key);
    string Format(string key, params object[] args);
    string GetErrorMessage(AppError error);
    void SetLanguage(string languageCode);
}

public sealed class ReswLocalizationService : ILocalizationService
{
    private readonly string _stringsRoot;
    private readonly Dictionary<string, Dictionary<string, string>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _active = new(StringComparer.OrdinalIgnoreCase);

    public string CurrentLanguage { get; private set; } = "vi-VN";

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<string>? LanguageChanged;

    public ReswLocalizationService(string? customStringsRoot = null)
    {
        _stringsRoot = customStringsRoot ?? Path.Combine(AppContext.BaseDirectory, "Strings");
        LoadLanguage("vi-VN");
    }

    public string this[string key] => GetString(key);

    public string GetString(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return string.Empty;
        }

        if (_active.TryGetValue(key, out var val))
        {
            return val;
        }

        return key;
    }

    public string Format(string key, params object[] args)
    {
        var template = GetString(key);
        try
        {
            return string.Format(template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public string GetErrorMessage(AppError error)
    {
        var key = $"Error_{error.Code}";
        var localized = GetString(key);
        return string.Equals(localized, key, StringComparison.Ordinal)
            ? $"{error.Code}: {error.TechnicalDetail ?? GetString("Error_INTERNAL_UNEXPECTED")}"
            : localized;
    }

    public void SetLanguage(string languageCode)
    {
        var normalized = languageCode.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-US" : "vi-VN";
        if (string.Equals(CurrentLanguage, normalized, StringComparison.OrdinalIgnoreCase) && _active.Count > 0)
        {
            return;
        }

        LoadLanguage(normalized);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        LanguageChanged?.Invoke(this, CurrentLanguage);
    }

    private void LoadLanguage(string languageCode)
    {
        CurrentLanguage = languageCode;
        if (_cache.TryGetValue(languageCode, out var existing))
        {
            _active = existing;
            return;
        }

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var path = Path.Combine(_stringsRoot, languageCode, "Resources.resw");
        if (File.Exists(path))
        {
            var doc = XDocument.Load(path);
            foreach (var data in doc.Descendants("data"))
            {
                var name = data.Attribute("name")?.Value;
                var value = data.Element("value")?.Value;
                if (!string.IsNullOrWhiteSpace(name) && value is not null)
                {
                    map[name] = value;
                }
            }
        }

        _cache[languageCode] = map;
        _active = map;
    }
}
