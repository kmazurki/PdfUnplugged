# PDF Unplugged

**No AI. No cloud. No bloat. Just pages.**

A small, fast PDF reader for Windows, macOS (12 and later, Intel and Apple Silicon) and Linux.
It opens PDFs (including password-protected ones), zooms, searches and prints — with a full print dialog:
page ranges, fit/shrink/custom scale, posters, several pages per sheet, booklets, two-sided printing,
paper type and a live preview. It does not summarise, chat, suggest, sync or phone home.

Written entirely by an AI (Claude, by Anthropic). Yes, the irony is intentional.

## Download and install

Each release has a Windows installer and portable zip, a Linux tarball and macOS app bundles.
See `build/windows/README.txt`, `build/linux/README.txt` and `build/macos/README.txt` for details.

## Build

Requires the .NET 10 SDK.

```
dotnet test tests/PdfUnplugged.Tests
python build/package.py        # all packages into dist/ (the Windows installer needs Inno Setup 6)
```

## Licence

PDF Unplugged is released under the [MIT License](LICENSE).
It uses open-source components (PDFium, Avalonia, SkiaSharp, HarfBuzzSharp, .NET) under their own licences;
packages include their notices in `THIRD-PARTY-NOTICES.txt`.
