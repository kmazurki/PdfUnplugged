// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using Android.Content;
using Android.Provider;
using AndroidX.Core.Content;
using PdfUnplugged.Core;
using PdfUnplugged.Mobile.Logic;
using File = System.IO.File;
using Uri = Android.Net.Uri;

namespace PdfUnplugged.Mobile;

/// <summary>
/// An open document. Other apps hand over documents as links that may stop working at any moment, and PDFium needs a real
/// file, so the document is copied into the app's private cache while it is open. The session outlives screens: turning
/// the phone or going to the print screen neither reads the file again nor asks for the password again.
/// </summary>
sealed class DocumentSession
{
    /// <summary>Open documents by id. The clean-up in the background reads it too.</summary>
    static readonly ConcurrentDictionary<string, DocumentSession> Sessions = [];
    static readonly TimeSpan KeepFor = TimeSpan.FromHours(24);

    public string Id { get; }
    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public PdfDoc Doc { get; }
    /// <summary>What the print screen is set to while it is open.</summary>
    public Core.Printing.PrintOptions? Printing { get; set; }
    /// <summary>The print screen has already matched the flip edge to the sheets: from now on it is the user's choice.</summary>
    public bool PrintingShown { get; set; }

    DocumentSession(string id, string path, PdfDoc doc) => (Id, Path, Doc) = (id, path, doc);

    static string Root => System.IO.Path.Combine(Application.Context.CacheDir!.AbsolutePath, "docs");
    static string Folder(string id) => System.IO.Path.Combine(Root, id);

    /// <summary>A session that is still open; null after Android has restarted the app.</summary>
    public static DocumentSession? Find(string? id) => id != null && Sessions.TryGetValue(id, out var s) ? s : null;

    /// <summary>Copies and opens the document behind <paramref name="uri"/>. Null when the user gives no password.</summary>
    public static async Task<DocumentSession?> Open(Context context, Uri uri, Func<string, bool, Task<string?>> askPassword)
    {
        // Only documents other apps offer: never a path, which could be used to read this app's own files.
        if (uri.Scheme != ContentResolver.SchemeContent) throw new IOException(context.GetString(Resource.String.gone));
        var resolver = context.ContentResolver!;
        string id = Guid.NewGuid().ToString("N");
        string path = await Task.Run(() =>
        {
            DeleteOld();
            var target = System.IO.Path.Combine(Folder(id), FileNames.Safe(DisplayName(resolver, uri)));
            Directory.CreateDirectory(Folder(id));
            try
            {
                using var from = resolver.OpenInputStream(uri) ?? throw new IOException(context.GetString(Resource.String.gone));
                using var to = File.Create(target);
                from.CopyTo(to, 1 << 17);
            }
            catch (Exception ex)
            {
                Delete(id);
                if (ex is Java.Lang.SecurityException or Java.IO.FileNotFoundException or FileNotFoundException or UnauthorizedAccessException)
                    throw new FileNotFoundException(context.GetString(Resource.String.gone), ex);
                throw;
            }
            return target;
        });
        return await Load(id, path, askPassword);
    }

    /// <summary>Opens the private copy of a session again after Android has restarted the app. Null when it is gone.</summary>
    public static async Task<DocumentSession?> Reopen(string id, Func<string, bool, Task<string?>> askPassword)
    {
        if (!Guid.TryParseExact(id, "N", out _) || !Directory.Exists(Folder(id))) return null;
        var path = Directory.EnumerateFiles(Folder(id)).FirstOrDefault();
        return path == null ? null : await Load(id, path, askPassword);
    }

    static async Task<DocumentSession?> Load(string id, string path, Func<string, bool, Task<string?>> askPassword)
    {
        string? password = null;
        while (true)
        {
            try
            {
                var doc = await Task.Run(() => PdfDoc.Open(path, password));
                return Sessions[id] = new DocumentSession(id, path, doc);
            }
            catch (PdfOpenException ex) when (ex.NeedsPassword)
            {
                password = await askPassword(System.IO.Path.GetFileName(path), password != null);
                if (password == null) { Delete(id); return null; }
            }
            catch { Delete(id); throw; }
        }
    }

    static string? DisplayName(ContentResolver resolver, Uri uri)
    {
        try
        {
            using var c = resolver.Query(uri, [IOpenableColumns.DisplayName], null, null, null);
            if (c != null && c.MoveToFirst() && !c.IsNull(0)) return c.GetString(0);
        }
        catch (Exception) { /* some apps answer nothing or fail: the link itself has to do */ }
        return uri.LastPathSegment;
    }

    /// <summary>A link other apps can read this document through, for as long as Android lets them.</summary>
    public Uri ShareUri(Context context)
    {
        _shared = true;
        Directory.SetLastWriteTimeUtc(Folder(Id), DateTime.UtcNow);
        return FileProvider.GetUriForFile(context, context.PackageName + ".files", new Java.IO.File(Path))!;
    }

    bool _shared;

    /// <summary>Ends the session. A shared copy stays for a day: a mail app may read the attachment much later.</summary>
    public void Close()
    {
        if (!Sessions.TryRemove(Id, out _)) return;
        Task.Run(() =>
        {
            Doc.Dispose();
            if (!_shared) Delete(Id);
        });
    }

    static void Delete(string id)
    {
        try { Directory.Delete(Folder(id), recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static void DeleteOld()
    {
        if (!Directory.Exists(Root)) return;
        foreach (var dir in Directory.EnumerateDirectories(Root))
        {
            var id = System.IO.Path.GetFileName(dir);
            if (!Sessions.ContainsKey(id) && DateTime.UtcNow - Directory.GetLastWriteTimeUtc(dir) > KeepFor) Delete(id);
        }
    }
}
