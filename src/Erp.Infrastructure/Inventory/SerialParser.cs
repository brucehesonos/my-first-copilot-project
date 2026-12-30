using System.Text.RegularExpressions;

namespace Erp.Infrastructure.Inventory;

/// <summary>Expands pasted serial lists and ranges (e.g. SN100-SN104 or SN100–SN104) on the server (IN-40, NFR 7a).</summary>
public static partial class SerialParser
{
    public const int MaxPerLine = 1000;
    public const int MaxLength = 60;

    public const string RangeFormatError = "Range must use the same prefix and end with a number (for example SN100 to SN104).";

    [GeneratedRegex(@"^(.*?)(\d+)$", RegexOptions.Singleline)]
    private static partial Regex TrailingNumber();

    public static (List<string> Serials, string? Error) Parse(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return (result, null);

        foreach (var raw in text.Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var token = raw.Trim();
            if (token.Length == 0) continue;

            var (range, error) = TryRange(token);
            if (error is not null) return ([], error);
            if (range is not null) result.AddRange(range);
            else result.Add(token);

            if (result.Count > MaxPerLine) return ([], "A line group can hold at most 1,000 serial numbers.");
        }

        var tooLong = result.FirstOrDefault(s => s.Length > MaxLength);
        if (tooLong is not null) return ([], $"Serial {tooLong[..20]}... is longer than {MaxLength} characters.");
        return (result, null);
    }

    private static (List<string>? Range, string? Error) TryRange(string token)
    {
        var dash = token.IndexOfAny(['–', '—']);
        if (dash > 0)
        {
            var (list, err) = Expand(token[..dash].Trim(), token[(dash + 1)..].Trim());
            return (list, list is null ? err ?? RangeFormatError : null);
        }

        // A hyphen is ambiguous (it may be part of a serial), so it only forms a range when both halves look like one.
        for (var i = token.IndexOf('-'); i > 0; i = token.IndexOf('-', i + 1))
        {
            var (list, err) = Expand(token[..i].Trim(), token[(i + 1)..].Trim());
            if (list is not null) return (list, null);
            if (err is not null) return (null, err);
        }
        return (null, null);
    }

    private static (List<string>? Range, string? Error) Expand(string from, string to)
    {
        var a = TrailingNumber().Match(from);
        var b = TrailingNumber().Match(to);
        if (!a.Success || !b.Success || !string.Equals(a.Groups[1].Value, b.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
            return (null, null);
        if (a.Groups[2].Value.Length > 15 || b.Groups[2].Value.Length > 15) return (null, null);

        var start = long.Parse(a.Groups[2].Value);
        var end = long.Parse(b.Groups[2].Value);
        if (end < start) return (null, "Range end must not be before the start.");
        if (end - start + 1 > MaxPerLine) return (null, "A range can hold at most 1,000 serial numbers.");

        var width = a.Groups[2].Value.Length;
        var prefix = a.Groups[1].Value;
        var list = new List<string>();
        for (var n = start; n <= end; n++) list.Add(prefix + n.ToString("D" + width));
        return (list, null);
    }
}
