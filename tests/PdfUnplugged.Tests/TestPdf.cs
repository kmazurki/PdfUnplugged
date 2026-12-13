using System.Text;

namespace PdfUnplugged.Tests;

/// <summary>Builds tiny, valid PDFs by hand so tests need no fixture files.</summary>
public static class TestPdf
{
    /// <summary>A PDF whose page i (0-based) says "Hello page {i+1}". Pages in <paramref name="landscape"/> are 842x595.</summary>
    public static string Create(int pages = 3, params int[] landscape)
    {
        var objs = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "", // pages tree, filled below
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        var kids = new List<int>();
        for (int i = 0; i < pages; i++)
        {
            bool land = landscape.Contains(i);
            string text = $"BT /F1 24 Tf 72 {(land ? 500 : 750)} Td (Hello page {i + 1}) Tj ET";
            objs.Add($"<< /Length {text.Length} >>\nstream\n{text}\nendstream");
            int contentId = objs.Count;
            objs.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {(land ? "842 595" : "595 842")}] " +
                     $"/Resources << /Font << /F1 3 0 R >> >> /Contents {contentId} 0 R >>");
            kids.Add(objs.Count);
        }
        objs[1] = $"<< /Type /Pages /Kids [{string.Join(" ", kids.Select(k => $"{k} 0 R"))}] /Count {pages} >>";
        return Write(objs);
    }

    static string Write(List<string> objs)
    {
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objs.Count; i++)
        {
            offsets.Add(sb.Length);
            sb.Append($"{i + 1} 0 obj\n{objs[i]}\nendobj\n");
        }
        int xref = sb.Length;
        sb.Append($"xref\n0 {objs.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {objs.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");

        var path = Path.Combine(Path.GetTempPath(), $"pdfunplugged-test-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes(sb.ToString()));
        return path;
    }

    /// <summary>A PDF with one page and no text at all (like a scan).</summary>
    public static string CreateNoText()
    {
        const string draw = "0 0 1 rg 100 100 200 200 re f";
        return Write(new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            $"<< /Length {draw.Length} >>\nstream\n{draw}\nendstream",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 3 0 R >>",
        });
    }
}
