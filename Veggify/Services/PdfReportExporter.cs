using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Veggify.Services;

/// <summary>Merender <see cref="ReportDocument"/> ke dokumen PDF A4 terformat (QuestPDF Community).</summary>
public static class PdfReportExporter
{
    private static readonly string Green = Colors.Green.Darken2;

    public static byte[] Render(ReportDocument d)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(x => x.FontSize(9).FontColor("#202124"));

            page.Header().PaddingBottom(10).Column(c =>
            {
                c.Item().Text(ReportDocument.AppName.ToUpperInvariant()).FontSize(10).SemiBold().FontColor(Green);
                c.Item().Text(d.Title).FontSize(20).Bold();
                c.Item().Text($"Dibuat pada {d.GeneratedAt:yyyy-MM-dd HH:mm}" + (d.Period is null ? "" : $"  |  Periode: {d.Period}")).FontSize(8).FontColor(Colors.Grey.Darken1);
                c.Item().PaddingTop(6).LineHorizontal(1).LineColor(Green);
            });

            page.Content().Column(col =>
            {
                col.Spacing(10);
                foreach (var s in d.Sections)
                {
                    col.Item().PaddingTop(6).Text(s.Title).FontSize(12).SemiBold().FontColor(Green);
                    foreach (var b in s.Blocks) col.Item().Element(e => Block(e, b));
                }
            });

            page.Footer().Row(r =>
            {
                r.RelativeItem().Text(ReportDocument.AppName).FontSize(8).FontColor(Colors.Grey.Darken1);
                r.RelativeItem().AlignRight().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(8).FontColor(Colors.Grey.Darken1));
                    t.Span("Halaman "); t.CurrentPageNumber(); t.Span(" dari "); t.TotalPages();
                });
            });
        })).GeneratePdf();
    }

    private static void Block(IContainer e, ReportBlock b)
    {
        switch (b)
        {
            case ParagraphBlock p:
                var text = e.Text(p.Text);
                if (p.Emphasis) text.SemiBold().FontColor(Colors.Orange.Darken3);
                break;
            case KeyValueBlock kv:
                e.Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(2); c.RelativeColumn(3); });
                    foreach (var (k, v) in kv.Pairs)
                    {
                        t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(3).Text(k).FontColor(Colors.Grey.Darken2);
                        t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(3).Text(v);
                    }
                });
                break;
            case TableBlock tb:
                e.Column(c =>
                {
                    if (tb.Caption.Length > 0) c.Item().PaddingBottom(3).Text(tb.Caption).SemiBold();
                    c.Item().Table(t =>
                    {
                        t.ColumnsDefinition(cd => { foreach (var w in tb.Weights) cd.RelativeColumn(w); });
                        t.Header(h =>
                        {
                            for (int i = 0; i < tb.Headers.Length; i++)
                                Align(h.Cell().Background(Green).Padding(4), tb.RightAligned[i]).Text(tb.Headers[i]).SemiBold().FontColor(Colors.White).FontSize(8);
                        });
                        if (tb.Rows.Count == 0)
                            t.Cell().ColumnSpan((uint)tb.Headers.Length).Padding(4).Text("Tidak ada data.").FontColor(Colors.Grey.Darken1);
                        for (int r = 0; r < tb.Rows.Count; r++)
                            for (int i = 0; i < tb.Headers.Length; i++)
                                Align(t.Cell().Background(r % 2 == 0 ? Colors.White : "#F7F7F7").BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4), tb.RightAligned[i])
                                    .Text(tb.Rows[r][i]).FontSize(8);
                    });
                });
                break;
        }
    }

    private static IContainer Align(IContainer c, bool right) => right ? c.AlignRight() : c;
}
