using System.Globalization;
using System.Text.Json;
using System.Windows.Markup;

namespace HostsPal.Infrastructure;

/// <summary>
/// Localization: one embedded JSON file per language (Resources\Lang). English is the fallback.
/// A new language needs one JSON file and an entry in <see cref="Languages"/>.
/// </summary>
public static class Loc
{
    public const string Auto = "auto";

    /// <summary>Selectable languages (code, native name).</summary>
    public static IReadOnlyList<(string Code, string NativeName)> Languages { get; } = new[]
    {
        ("en", "English"),
        ("de", "Deutsch"),
        ("es", "Español"),
        ("fr", "Français"),
        ("it", "Italiano"),
        ("nl", "Nederlands"),
        ("pl", "Polski"),
        ("pt", "Português"),
    };

    /// <summary>Windows display language, read before <see cref="Init"/> changes the culture.</summary>
    private static readonly string WindowsLanguage = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    private static Dictionary<string, string>? _strings;
    private static Dictionary<string, string>? _fallback;

    /// <summary>Active language code, e.g. "en" or "de".</summary>
    public static string Language { get; private set; } = "en";

    /// <summary>Selects the UI language: "auto"/null or a language code.</summary>
    public static void Init(string? setting)
    {
        var code = Resolve(setting);
        _fallback = Load("en") ?? new Dictionary<string, string>();
        _strings = code == "en" ? _fallback : Load(code) ?? _fallback;
        Language = _strings == _fallback ? "en" : code;

        var culture = CultureInfo.GetCultureInfo(Language);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    /// <summary>"auto" → Windows display language if available, otherwise English.</summary>
    public static string Resolve(string? setting)
    {
        if (!string.IsNullOrWhiteSpace(setting) && setting != Auto && Languages.Any(l => l.Code == setting))
            return setting;
        return Languages.Any(l => l.Code == WindowsLanguage) ? WindowsLanguage : "en";
    }

    public static string T(string key)
    {
        if (_fallback == null) Init(null);
        if (_strings!.TryGetValue(key, out var s)) return s;
        if (_fallback!.TryGetValue(key, out s)) return s;
        return key;
    }

    public static string T(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(key), args);

    /// <summary>All keys of a language file.</summary>
    public static IReadOnlyCollection<string> Keys(string code) =>
        (IReadOnlyCollection<string>?)Load(code)?.Keys ?? Array.Empty<string>();

    private static Dictionary<string, string>? Load(string code)
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream($"HostsPal.Lang.{code}.json");
        if (stream == null) return null;
        var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(stream,
            new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return dict == null ? null : new Dictionary<string, string>(dict, StringComparer.Ordinal);
    }
}

/// <summary>XAML: Text="{l:Loc Settings.Title}". A language change needs a restart.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension : MarkupExtension
{
    public LocExtension() { }
    public LocExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Key);
}
