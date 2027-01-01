using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Erp.Web.Localization;

/// <summary>
/// Lightweight translation catalog. English text is the key; each language is a set of flat JSON files
/// (Resources/i18n/{culture}/*.json, "English text": "translation"). Missing keys fall back to English.
/// Keys containing {0}, {1}... also act as patterns so that composed messages ("Stock count {0} started.")
/// can be translated after they have been built by a controller or service.
/// </summary>
public static class I18n
{
    public sealed record Language(string Code, string Native, string Flag);

    public static readonly Language[] Languages =
    [
        new("en", "English", "EN"),
        new("zh-CN", "简体中文", "中"),
        new("ja", "日本語", "日"),
    ];

    public const string DefaultCulture = "en";

    private sealed class Catalog
    {
        public readonly Dictionary<string, string> Exact = new(StringComparer.Ordinal);
        public List<(Regex Rx, string Template)> Patterns = [];
    }

    private static readonly Dictionary<string, Catalog> Catalogs = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Regex Placeholder = new(@"\{(\d+)\}", RegexOptions.Compiled);
    private static readonly Regex SentenceSplit = new(@"(?<=[.!?])\s+", RegexOptions.Compiled);

    public static void Load(string root)
    {
        Catalogs.Clear();
        var dir = Path.Combine(root, "Resources", "i18n");
        if (!Directory.Exists(dir)) return;
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        foreach (var langDir in Directory.GetDirectories(dir))
        {
            var catalog = new Catalog();
            foreach (var file in Directory.GetFiles(langDir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file, Encoding.UTF8), options);
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(p.Value.GetString()))
                        catalog.Exact[p.Name] = p.Value.GetString()!;
            }
            catalog.Patterns = catalog.Exact.Where(kv => Placeholder.IsMatch(kv.Key))
                .OrderByDescending(kv => kv.Key.Length)
                .Select(kv => (BuildRegex(kv.Key), kv.Value)).ToList();
            Catalogs[Path.GetFileName(langDir)] = catalog;
        }
    }

    private static Regex BuildRegex(string key)
    {
        var escaped = Regex.Escape(key);
        var pattern = Regex.Replace(escaped, @"\\\{(\d+)\}", m => $"(?<g{m.Groups[1].Value}>.*?)");
        return new Regex("^" + pattern + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    }

    private static Catalog? Current()
    {
        var c = CultureInfo.CurrentUICulture;
        if (Catalogs.Count == 0) return null;
        if (Catalogs.TryGetValue(c.Name, out var exact)) return exact;
        return Catalogs.TryGetValue(c.TwoLetterISOLanguageName, out var two) ? two : null;
    }

    public static bool IsEnglish => Current() is null;

    /// <summary>Translate a known UI string; optional format arguments are applied after translation.</summary>
    public static string T(string text, params object?[] args)
    {
        var translated = Current() is { } cat && cat.Exact.TryGetValue(text, out var t) ? t : text;
        return args.Length == 0 ? translated : SafeFormat(translated, args);
    }

    /// <summary>Translate a message that was already composed (flash messages, service errors, validation text).</summary>
    public static string Translate(string? message)
    {
        if (string.IsNullOrEmpty(message)) return message ?? "";
        if (Current() is not { } cat) return message;
        var whole = TranslateOne(cat, message);
        if (whole is not null) return whole;
        var parts = SentenceSplit.Split(message);
        if (parts.Length < 2) return message;
        return string.Join(" ", parts.Select(p => TranslateOne(cat, p) ?? p));
    }

    private static string? TranslateOne(Catalog cat, string message)
    {
        if (cat.Exact.TryGetValue(message, out var exact)) return exact;
        foreach (var (rx, template) in cat.Patterns)
        {
            var m = rx.Match(message);
            if (!m.Success) continue;
            return Placeholder.Replace(template, pm => m.Groups["g" + pm.Groups[1].Value] is { Success: true } g ? g.Value : pm.Value);
        }
        return null;
    }

    private static string SafeFormat(string format, object?[] args)
    {
        try { return string.Format(CultureInfo.CurrentCulture, format, args); }
        catch (FormatException) { return format; }
    }

    public static string NormalizeCulture(string? code) =>
        Languages.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase))?.Code ?? DefaultCulture;
}
