using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Services;

/// <summary>UTF-8 (with BOM, so Excel opens it correctly) CSV output; text cells that could be read as formulas are neutralised.</summary>
public static class Csv
{
    public static FileContentResult File(string fileName, IEnumerable<string> headers, IEnumerable<object?[]> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(h => Cell(h))));
        foreach (var row in rows) sb.AppendLine(string.Join(",", row.Select(Cell)));
        var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return new FileContentResult(bytes, "text/csv; charset=utf-8") { FileDownloadName = $"{fileName}-{DateTime.Today:yyyyMMdd}.csv" };
    }

    private static string Cell(object? value)
    {
        var text = value switch
        {
            null => "",
            string s => Neutralise(s),
            decimal d => d.ToString("0.####", CultureInfo.InvariantCulture),
            int i => i.ToString(CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTime d => d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            bool b => b ? "Yes" : "No",
            _ => Neutralise(value.ToString() ?? ""),
        };
        return text.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }

    private static string Neutralise(string s) => s.Length > 0 && "=+-@\t\r".Contains(s[0]) ? "'" + s : s;
}
