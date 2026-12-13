# PDF Unplugged

**No AI. No cloud. No bloat. Just pages.**

A small, fast PDF reader for Windows, macOS (12 and later, Intel and Apple Silicon) and Linux.
It opens PDFs (including password-protected ones), zooms, searches and prints — with a full print dialog:
page ranges, fit/shrink/custom scale, posters, several pages per sheet, booklets, two-sided printing,
paper type and a live preview. It does not summarise, chat, suggest, sync or phone home.

Written entirely by an AI (Claude, by Anthropic). It's ironic.

## Download and install

Get the latest version from the [Releases page](https://github.com/kmazurki/PdfUnplugged/releases/latest):

| System | Download |
|---|---|
| Windows 10/11 (64-bit) | `…-win-x64-setup.exe` (installer) or `…-win-x64.zip` (portable) |
| macOS 12 or later | `…-osx-arm64.zip` (Apple Silicon) or `…-osx-x64.zip` (Intel) |
| Linux (64-bit) | `…-linux-x64.tar.gz` |

Each download contains a short README with install steps
([Windows](build/windows/README.txt), [macOS](build/macos/README.txt), [Linux](build/linux/README.txt)).

The downloads are not yet code-signed, so Windows and macOS warn the first time you run them:

- **Windows:** SmartScreen shows "Windows protected your PC": click **More info** > **Run anyway**.
- **macOS:** the app is not notarised by Apple. Open it once, then go to **System Settings** >
  **Privacy & Security** and click **Open Anyway**.

Windows signing is on its way through the SignPath Foundation; see the [code signing policy](CODE_SIGNING.md).

## Privacy

PDF Unplugged never connects to the internet. No telemetry, no update check, no accounts.

## Build

Requires the .NET 10 SDK.

```
dotnet test tests/PdfUnplugged.Tests
python build/package.py        # all packages into dist/ (the Windows installer needs Inno Setup 6)
```

The version lives in one place, `<Version>` in `src/PdfUnplugged/PdfUnplugged.csproj`, and follows
[semantic versioning](https://semver.org): patch for fixes, minor for new features, major when something
users rely on changes. To release:

```
python build/bump.py minor           # or patch / major: sets the version, commits, tags with your notes
git push origin main v1.2.0          # GitHub Actions builds, signs and publishes the release
```

## Licence

PDF Unplugged is released under the [MIT License](LICENSE).
It uses open-source components (PDFium, Avalonia, SkiaSharp, HarfBuzzSharp, .NET) under their own licences;
packages include their notices in `THIRD-PARTY-NOTICES.txt`.
