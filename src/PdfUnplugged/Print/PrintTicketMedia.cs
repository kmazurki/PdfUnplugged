// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Xml.Linq;

namespace PdfUnplugged.Print;

/// <summary>
/// Paper type ("PageMediaType" in the Windows Print Schema) for any Windows printer driver.
/// Drivers such as Canon UFR II keep paper type in their private settings and do not answer the old
/// DC_MEDIATYPES query; the Print Ticket API maps the standard feature to and from each driver's own settings.
/// COM streams are driven through their vtables so this keeps working in trimmed builds (no built-in COM).
/// </summary>
[SupportedOSPlatform("windows")]
static unsafe class PrintTicketMedia
{
    const string Psf = "http://schemas.microsoft.com/windows/2003/08/printing/printschemaframework";
    const string Psk = "http://schemas.microsoft.com/windows/2003/08/printing/printschemakeywords";
    static readonly XName FeatureEl = XName.Get("Feature", Psf), OptionEl = XName.Get("Option", Psf),
        PropertyEl = XName.Get("Property", Psf), ValueEl = XName.Get("Value", Psf),
        PageMediaType = XName.Get("PageMediaType", Psk), DisplayName = XName.Get("DisplayName", Psk);
    const int JobScope = 2, UserDefaultDevmode = 0;

    public sealed record Option(XName Name, string Display);

    /// <summary>The paper types the driver offers, with the names its own dialog shows.</summary>
    public static List<Option> List(string printer)
    {
        var list = new List<Option>();
        using var p = Provider.Open(printer);
        if (p == null) return list;
        IntPtr caps = NewStream();
        try
        {
            if (PTGetPrintCapabilities(p.Handle, IntPtr.Zero, caps, out _) < 0) return list;
            var doc = XDocument.Parse(ReadAll(caps));
            var feature = FindFeature(doc.Root!);
            if (feature == null) return list;
            foreach (var opt in feature.Elements(OptionEl))
            {
                if (Resolve(opt, (string?)opt.Attribute("name")) is not { } name) continue;
                string display = opt.Elements(PropertyEl)
                    .FirstOrDefault(pr => Resolve(pr, (string?)pr.Attribute("name")) == DisplayName)?
                    .Element(ValueEl)?.Value.Trim() ?? name.LocalName;
                if (display.Length > 0 && list.All(o => o.Display != display)) list.Add(new Option(name, display));
            }
        }
        catch (Exception) { list.Clear(); }
        finally { Release(caps); }
        return list;
    }

    /// <summary>The paper type selected in <paramref name="devmode"/>, or null.</summary>
    public static XName? Current(string printer, IntPtr devmode)
    {
        if (devmode == IntPtr.Zero) return null;
        using var p = Provider.Open(printer);
        if (p == null) return null;
        try
        {
            var ticket = ToTicket(p, devmode);
            var feature = ticket == null ? null : FindFeature(ticket.Root!);
            var opt = feature?.Element(OptionEl);
            return opt == null ? null : Resolve(opt, (string?)opt.Attribute("name"));
        }
        catch (Exception) { return null; }
    }

    /// <summary>A copy of <paramref name="devmode"/> with the paper type set, as the driver encodes it; null if it can't.</summary>
    public static byte[]? With(string printer, IntPtr devmode, XName mediaType)
    {
        if (devmode == IntPtr.Zero) return null;
        using var p = Provider.Open(printer);
        if (p == null) return null;
        IntPtr input = IntPtr.Zero;
        try
        {
            var ticket = ToTicket(p, devmode);
            if (ticket?.Root is not { } root) return null;
            var feature = FindFeature(root);
            if (feature == null)
            {
                feature = new XElement(FeatureEl, new XAttribute("name", QName(root, PageMediaType)));
                root.Add(feature);
            }
            feature.Elements(OptionEl).Remove();
            feature.AddFirst(new XElement(OptionEl, new XAttribute("name", QName(root, mediaType))));

            input = NewStream(Encoding.UTF8.GetBytes(ticket.ToString(SaveOptions.DisableFormatting)));
            if (PTConvertPrintTicketToDevMode(p.Handle, input, UserDefaultDevmode, JobScope, out uint size, out IntPtr result, out _) < 0 || result == IntPtr.Zero)
                return null;
            try
            {
                var bytes = new byte[size];
                Marshal.Copy(result, bytes, 0, (int)size);
                return bytes;
            }
            finally { PTReleaseMemory(result); }
        }
        catch (Exception) { return null; }
        finally { Release(input); }
    }

    // ------------------------------------------------------------------ helpers

    static XDocument? ToTicket(Provider p, IntPtr devmode)
    {
        int size = DevModeSize(devmode);
        IntPtr ticket = NewStream();
        try
        {
            if (PTConvertDevModeToPrintTicket(p.Handle, (uint)size, devmode, JobScope, ticket) < 0) return null;
            return XDocument.Parse(ReadAll(ticket));
        }
        finally { Release(ticket); }
    }

    /// <summary>dmSize + dmDriverExtra (DEVMODEW offsets 68 and 70).</summary>
    public static int DevModeSize(IntPtr devmode) => (ushort)Marshal.ReadInt16(devmode, 68) + (ushort)Marshal.ReadInt16(devmode, 70);

    static XElement? FindFeature(XElement root) =>
        root.Elements(FeatureEl).FirstOrDefault(f => Resolve(f, (string?)f.Attribute("name")) == PageMediaType);

    static XName? Resolve(XElement context, string? qname)
    {
        if (string.IsNullOrEmpty(qname)) return null;
        int colon = qname.IndexOf(':');
        if (colon < 0) return XName.Get(qname, context.GetDefaultNamespace().NamespaceName);
        var ns = context.GetNamespaceOfPrefix(qname[..colon]);
        return ns == null ? null : ns + qname[(colon + 1)..];
    }

    /// <summary>"prefix:local" for <paramref name="name"/> in <paramref name="root"/>, declaring the namespace if needed.</summary>
    static string QName(XElement root, XName name)
    {
        string? prefix = root.GetPrefixOfNamespace(name.Namespace);
        if (prefix == null)
        {
            int i = 0;
            do prefix = $"pu{i++}"; while (root.GetNamespaceOfPrefix(prefix) != null);
            root.Add(new XAttribute(XNamespace.Xmlns + prefix, name.NamespaceName));
        }
        return $"{prefix}:{name.LocalName}";
    }

    sealed class Provider : IDisposable
    {
        public IntPtr Handle { get; private init; }
        public static Provider? Open(string printer) =>
            PTOpenProvider(printer, 1, out var h) >= 0 && h != IntPtr.Zero ? new Provider { Handle = h } : null;
        public void Dispose() => PTCloseProvider(Handle);
    }

    // ------------------------------------------------------------------ IStream via vtable

    static IntPtr NewStream(byte[]? content = null)
    {
        Marshal.ThrowExceptionForHR(CreateStreamOnHGlobal(IntPtr.Zero, true, out var stream));
        if (content is { Length: > 0 })
        {
            fixed (byte* b = content)
            {
                uint written;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, byte*, uint, uint*, int>)VTable(stream, 4))(stream, b, (uint)content.Length, &written));
            }
            Seek(stream, 0, 0);
        }
        return stream;
    }

    static string ReadAll(IntPtr stream)
    {
        ulong size = Seek(stream, 0, 2); // STREAM_SEEK_END
        Seek(stream, 0, 0);
        var buffer = new byte[size];
        fixed (byte* b = buffer)
        {
            uint read;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, byte*, uint, uint*, int>)VTable(stream, 3))(stream, b, (uint)size, &read));
            return Encoding.UTF8.GetString(buffer, 0, (int)read);
        }
    }

    static ulong Seek(IntPtr stream, long offset, uint origin)
    {
        ulong pos;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, long, uint, ulong*, int>)VTable(stream, 5))(stream, offset, origin, &pos));
        return pos;
    }

    static void Release(IntPtr unknown)
    {
        if (unknown != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)VTable(unknown, 2))(unknown);
    }

    static IntPtr VTable(IntPtr obj, int slot) => Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size);

    [DllImport("ole32.dll")] static extern int CreateStreamOnHGlobal(IntPtr hGlobal, bool deleteOnRelease, out IntPtr stream);
    [DllImport("prntvpt.dll", CharSet = CharSet.Unicode)] static extern int PTOpenProvider(string printerName, int version, out IntPtr provider);
    [DllImport("prntvpt.dll")] static extern int PTCloseProvider(IntPtr provider);
    [DllImport("prntvpt.dll")] static extern int PTGetPrintCapabilities(IntPtr provider, IntPtr ticket, IntPtr capabilities, [MarshalAs(UnmanagedType.BStr)] out string? error);
    [DllImport("prntvpt.dll")] static extern int PTConvertDevModeToPrintTicket(IntPtr provider, uint devmodeSize, IntPtr devmode, int scope, IntPtr ticket);
    [DllImport("prntvpt.dll")] static extern int PTConvertPrintTicketToDevMode(IntPtr provider, IntPtr ticket, int baseType, int scope, out uint size, out IntPtr devmode, [MarshalAs(UnmanagedType.BStr)] out string? error);
    [DllImport("prntvpt.dll")] static extern int PTReleaseMemory(IntPtr buffer);
}
