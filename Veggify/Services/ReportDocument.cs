using System.Globalization;
using System.Text;

namespace Veggify.Services;

public enum ReportKind { Agricultural, Inventory, Financial, Complete }

public abstract record ReportBlock;
public sealed record ParagraphBlock(string Text, bool Emphasis = false) : ReportBlock;
public sealed record KeyValueBlock(IReadOnlyList<(string Key, string Value)> Pairs) : ReportBlock;
/// <param name="Weights">Lebar kolom relatif (khusus PDF).</param>
/// <param name="RightAligned">Kolom berisi angka atau nominal uang.</param>
public sealed record TableBlock(string Caption, string[] Headers, IReadOnlyList<string[]> Rows, float[] Weights, bool[] RightAligned) : ReportBlock;

public sealed record ReportSection(string Title, IReadOnlyList<ReportBlock> Blocks);

/// <summary>Dokumen laporan netral-format: disusun sekali oleh <see cref="ReportBuilder"/> lalu dirender ke PDF, TXT, atau CSV.</summary>
public sealed record ReportDocument(string Title, string FileStem, DateTime GeneratedAt, string? Period, IReadOnlyList<ReportSection> Sections)
{
    public const string AppName = "Veggify";
}

public static class ReportTextRenderer
{
    public static string Render(ReportDocument d)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{ReportDocument.AppName.ToUpperInvariant()} - {d.Title.ToUpperInvariant()}");
        sb.AppendLine(new string('=', 72));
        sb.AppendLine($"Dibuat pada : {d.GeneratedAt:yyyy-MM-dd HH:mm}");
        if (d.Period is not null) sb.AppendLine($"Periode     : {d.Period}");
        foreach (var s in d.Sections)
        {
            sb.AppendLine();
            sb.AppendLine(s.Title.ToUpperInvariant());
            sb.AppendLine(new string('-', Math.Min(72, s.Title.Length)));
            foreach (var b in s.Blocks)
            {
                switch (b)
                {
                    case ParagraphBlock p: sb.AppendLine(p.Text); break;
                    case KeyValueBlock kv:
                        int w = kv.Pairs.Count == 0 ? 0 : kv.Pairs.Max(x => x.Key.Length);
                        foreach (var (k, v) in kv.Pairs) sb.AppendLine($"  {k.PadRight(w)} : {v}");
                        break;
                    case TableBlock t: AppendTable(sb, t); break;
                }
            }
        }
        return sb.ToString();
    }

    private static void AppendTable(StringBuilder sb, TableBlock t)
    {
        if (t.Caption.Length > 0) sb.AppendLine(t.Caption);
        var widths = t.Headers.Select((h, i) => Math.Max(h.Length, t.Rows.Count == 0 ? 0 : t.Rows.Max(r => r[i].Length))).ToArray();
        string Line(string[] cells) => "  " + string.Join("  ", cells.Select((c, i) => t.RightAligned[i] ? c.PadLeft(widths[i]) : c.PadRight(widths[i]))).TrimEnd();
        sb.AppendLine(Line(t.Headers));
        sb.AppendLine("  " + string.Join("  ", widths.Select(w => new string('-', w))));
        foreach (var r in t.Rows) sb.AppendLine(Line(r));
    }
}

public static class ReportCsvRenderer
{
    /// <summary>CSV RFC 4180 (penelepon UTF-8 sebaiknya menulis BOM agar Excel membukanya dengan benar).</summary>
    public static string Render(ReportDocument d)
    {
        var sb = new StringBuilder();
        Row(sb, ReportDocument.AppName, d.Title);
        Row(sb, "Dibuat pada", d.GeneratedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        if (d.Period is not null) Row(sb, "Periode", d.Period);
        foreach (var s in d.Sections)
        {
            sb.Append("\r\n");
            Row(sb, s.Title);
            foreach (var b in s.Blocks)
            {
                switch (b)
                {
                    case ParagraphBlock p: Row(sb, p.Text); break;
                    case KeyValueBlock kv: foreach (var (k, v) in kv.Pairs) Row(sb, k, v); break;
                    case TableBlock t:
                        if (t.Caption.Length > 0) Row(sb, t.Caption);
                        Row(sb, t.Headers);
                        foreach (var r in t.Rows) Row(sb, r);
                        break;
                }
            }
        }
        return sb.ToString();
    }

    private static void Row(StringBuilder sb, params string[] cells) => sb.Append(string.Join(",", cells.Select(Escape))).Append("\r\n");

    private static string Escape(string s)
    {
        if (s.Length > 0 && (s[0] is '=' or '@' || (s[0] is '+' or '-' && !double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out _)))) s = "'" + s;
        return s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
