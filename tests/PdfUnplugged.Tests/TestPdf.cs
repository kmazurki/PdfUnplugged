// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text;

namespace PdfUnplugged.Tests;

/// <summary>Builds tiny, valid PDFs by hand so tests need no fixture files.</summary>
public static class TestPdf
{
    /// <summary>A PDF whose page i (0-based) says "Hello page {i+1}". Pages in <paramref name="landscape"/> are 842x595.</summary>
    public static string Create(int pages = 3, params int[] landscape) => CreateRotated(pages, 0, landscape);

    /// <summary>Like Create, with /Rotate on every page.</summary>
    public static string CreateRotated(int pages, int rotate, params int[] landscape) => CreateFull(pages, rotate, 0, landscape);

    /// <summary>Full control: rotation and a media box whose origin is (origin, origin).</summary>
    public static string CreateFull(int pages, int rotate, int origin, params int[] landscape)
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
            string text = $"BT /F1 24 Tf {72 + origin} {(land ? 500 : 750) + origin} Td (Hello page {i + 1}) Tj ET";
            objs.Add($"<< /Length {text.Length} >>\nstream\n{text}\nendstream");
            int contentId = objs.Count;
            objs.Add($"<< /Type /Page /Parent 2 0 R /Rotate {rotate} /MediaBox [{origin} {origin} {(land ? 842 : 595) + origin} {(land ? 595 : 842) + origin}] " +
                     $"/Resources << /Font << /F1 3 0 R >> >> /Contents {contentId} 0 R >>");
            kids.Add(objs.Count);
        }
        objs[1] = $"<< /Type /Pages /Kids [{string.Join(" ", kids.Select(k => $"{k} 0 R"))}] /Count {pages} >>";
        return Write(objs);
    }

    /// <summary>Three pages with an outline: "Intro" → p1, "Chapter 2" → p3 with child "Section 2.1" → p3, "Broken" → no target.</summary>
    public static string CreateWithOutline()
    {
        // 1 catalog, 2 pages, 3 font, 4..6 contents, 7..9 pages, 10 outline root, 11..14 items
        var objs = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R /Outlines 10 0 R /PageMode /UseOutlines >>",
            "<< /Type /Pages /Kids [7 0 R 8 0 R 9 0 R] /Count 3 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        for (int i = 1; i <= 3; i++)
        {
            string t = $"BT /F1 24 Tf 72 750 Td (Page {i}) Tj ET";
            objs.Add($"<< /Length {t.Length} >>\nstream\n{t}\nendstream");
        }
        for (int i = 0; i < 3; i++)
            objs.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {4 + i} 0 R >>");
        objs.Add("<< /Type /Outlines /First 11 0 R /Last 14 0 R /Count 3 >>");
        objs.Add("<< /Title (Intro) /Parent 10 0 R /Next 12 0 R /Dest [7 0 R /Fit] >>");
        objs.Add("<< /Title (Chapter 2) /Parent 10 0 R /Prev 11 0 R /Next 14 0 R /First 13 0 R /Last 13 0 R /Count 1 /Dest [9 0 R /Fit] >>");
        objs.Add("<< /Title (Section 2.1) /Parent 12 0 R /A << /S /GoTo /D [9 0 R /XYZ 0 500 0] >> >>");
        objs.Add("<< /Title (Broken) /Parent 10 0 R /Prev 12 0 R >>");
        return Write(objs);
    }

    /// <summary>One A4 page with each of <paramref name="lines"/> on its own text line, 30 pt apart.</summary>
    public static string CreateLines(params string[] lines)
    {
        var text = new StringBuilder("BT /F1 20 Tf 72 750 Td 30 TL");
        foreach (var l in lines) text.Append($" ({l}) Tj T*");
        text.Append(" ET");
        string t = text.ToString();
        return Write(new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents 5 0 R >>",
            $"<< /Length {t.Length} >>\nstream\n{t}\nendstream",
        });
    }

    static string Write(List<string> objs, string? trailerExtra = null)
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
        sb.Append($"trailer\n<< /Size {objs.Count + 1} /Root 1 0 R{trailerExtra} >>\nstartxref\n{xref}\n%%EOF\n");

        var path = Path.Combine(Path.GetTempPath(), $"pdfunplugged-test-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(sb.ToString()));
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

    static readonly byte[] Pad =
    {
        0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
        0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A,
    };

    static byte[] Padded(string pw) => Encoding.Latin1.GetBytes(pw).Concat(Pad).Take(32).ToArray();

    static byte[] Rc4(byte[] key, byte[] data)
    {
        var S = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + S[i] + key[i % key.Length]) & 255;
            (S[i], S[j]) = (S[j], S[i]);
        }
        var o = new byte[data.Length];
        for (int k = 0, i = 0, j = 0; k < data.Length; k++)
        {
            i = (i + 1) & 255;
            j = (j + S[i]) & 255;
            (S[i], S[j]) = (S[j], S[i]);
            o[k] = (byte)(data[k] ^ S[(S[i] + S[j]) & 255]);
        }
        return o;
    }

    static string Hex(byte[] b) => Convert.ToHexString(b);

    /// <summary>One-page PDF encrypted with the standard security handler (RC4 40-bit, revision 2).</summary>
    public static string CreateEncrypted(string userPassword)
    {
        var id = Enumerable.Range(1, 16).Select(i => (byte)(i * 7)).ToArray();
        int P = -44;
        var oKey = MD5.HashData(Padded("owner-" + userPassword)).Take(5).ToArray();
        var O = Rc4(oKey, Padded(userPassword));
        var key = MD5.HashData(Padded(userPassword).Concat(O).Concat(BitConverter.GetBytes(P)).Concat(id).ToArray()).Take(5).ToArray();
        var U = Rc4(key, Pad);

        const string text = "BT /F1 24 Tf 72 750 Td (Secret page) Tj ET";
        var objKey = MD5.HashData(key.Concat(new byte[] { 4, 0, 0, 0, 0 }).ToArray()).Take(10).ToArray();
        var enc = Encoding.Latin1.GetString(Rc4(objKey, Encoding.Latin1.GetBytes(text)));

        return Write(new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [5 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Length {text.Length} >>\nstream\n{enc}\nendstream",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents 4 0 R >>",
            $"<< /Filter /Standard /V 1 /R 2 /O <{Hex(O)}> /U <{Hex(U)}> /P {P} >>",
        }, $" /Encrypt 6 0 R /ID [<{Hex(id)}> <{Hex(id)}>]");
    }
}
