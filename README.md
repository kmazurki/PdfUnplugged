# PDF Unplugged

**No AI. No cloud. No bloat. Just pages.**

A small, fast PDF reader for Windows, macOS (12 and later, Intel and Apple Silicon) and Linux.
It opens PDFs (including password-protected ones), zooms, searches and prints — with a full print dialog:
page ranges, fit/shrink/custom scale, posters, several pages per sheet, booklets, two-sided printing,
paper type and a live preview. It does not summarise, chat, suggest, sync or phone home.

There is also an Android version (Android 8 and later, 64-bit), with the same engine, search and print layouts, and a
Share button. It is not among the downloads yet: see [Build](#build).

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

The downloads are not code-signed, so Windows and macOS warn the first time you run them:

- **Windows:** SmartScreen shows "Windows protected your PC": click **More info** > **Run anyway**.
- **macOS:** the app is not notarised by Apple. The first time you open it, macOS says it cannot verify
  the app: click **Done**, then go to **System Settings** > **Privacy & Security** and click **Open Anyway**.
  If macOS instead says the app "is damaged" (version 1.1.0, or an unzip tool that drops file attributes),
  double-click **Open PDF Unplugged.command** from the download, or run in Terminal:

  ```
  xattr -dr com.apple.quarantine "/Applications/PDF Unplugged.app"
  codesign --force --deep --sign - "/Applications/PDF Unplugged.app"
  ```

## Privacy

PDF Unplugged never connects to the internet. No telemetry, no update check, no accounts.
The Android app does not even ask for permission to: it asks for no permissions at all.

## Build

Requires the .NET 10 SDK.

```
dotnet test tests/PdfUnplugged.Tests
python build/package.py        # all packages into dist/ (the Windows installer needs Inno Setup 6)
```

### Android

Requires the .NET 10 SDK with the Android workload, a JDK (17 or 21) and the Android SDK (platform and build-tools 36).

```
dotnet workload install android
python build/package_android.py       # dist/PdfUnplugged-<version>-android-arm64.apk
```

Without a signing key of your own the package gets your computer's debug key, which is fine for your own phone:
`adb install dist/<the package>`. The project is `src/PdfUnplugged.Android`; it is not part of the solution file, so
that everything else builds without the Android tools.

Releases are built and published by GitHub Actions from a version tag.

## Licence

PDF Unplugged is released under the [MIT License](LICENSE).
It uses open-source components (PDFium, Avalonia, SkiaSharp, HarfBuzzSharp, .NET; on Android also AndroidX and
Material Components) under their own licences; packages include their notices in `THIRD-PARTY-NOTICES.txt`, and the
Android app under **About** > **Open-source notices**.
