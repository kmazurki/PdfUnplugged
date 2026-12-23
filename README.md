# PDF Unplugged

**No AI. No cloud. No bloat. Just pages.**

A small, fast PDF reader for Windows, macOS (12 and later, Intel and Apple Silicon), Linux and Android.
It opens PDFs (including password-protected ones), zooms, searches, copies text and prints — with a full print dialog:
page ranges, fit/shrink/custom scale, posters, several pages per sheet, booklets, two-sided printing,
paper type and a live preview. It does not summarise, chat, suggest, sync or phone home.

The Android app has the same engine, search and print layouts, and a Share button.

To copy text, drag over it with the mouse (double-click takes a word, triple-click a line) and press Ctrl+C, or ⌘C on a
Mac. On Android, hold a finger on a word.

Written entirely by an AI (Claude, by Anthropic). It's ironic.

## Download and install

Get the latest version from the [Releases page](https://github.com/kmazurki/PdfUnplugged/releases/latest):

| System | Download |
|---|---|
| Windows 10/11 (64-bit) | `…-win-x64-setup.exe` (installer) or `…-win-x64.zip` (portable) |
| macOS 12 or later | `…-osx-arm64.zip` (Apple Silicon) or `…-osx-x64.zip` (Intel) |
| Linux (64-bit) | `…-linux-x64.tar.gz` |
| Android 8 or later (64-bit) | `…-android-arm64.apk` |

Each desktop download contains a short README with install steps
([Windows](build/windows/README.txt), [macOS](build/macos/README.txt), [Linux](build/linux/README.txt)).

The desktop downloads are not code-signed, so Windows and macOS warn the first time you run them:

- **Windows:** SmartScreen shows "Windows protected your PC": click **More info** > **Run anyway**.
- **macOS:** the app is not notarised by Apple. The first time you open it, macOS says it cannot verify
  the app: click **Done**, then go to **System Settings** > **Privacy & Security** and click **Open Anyway**.
  If macOS instead says the app "is damaged" (version 1.1.0, or an unzip tool that drops file attributes),
  double-click **Open PDF Unplugged.command** from the download, or run in Terminal:

  ```
  xattr -dr com.apple.quarantine "/Applications/PDF Unplugged.app"
  codesign --force --deep --sign - "/Applications/PDF Unplugged.app"
  ```

**Android:** the app is not in the Play Store. Download the package on the phone and open it; Android asks once whether
your browser or file manager may install apps. Newer versions install over older ones. Every release is signed with the
same key, whose certificate has this SHA-256 fingerprint:

```
8E:79:5C:70:1F:EE:9F:A8:EC:A6:FE:B0:2A:0E:51:44:B6:92:7C:00:47:F6:2F:A1:AC:56:D4:C0:72:A6:C3:48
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

Releases are built and published by GitHub Actions from a version tag. The Android package is built and signed on the
author's computer and added to the release, because its key is not on GitHub.

## Licence

PDF Unplugged is released under the [MIT License](LICENSE).
It uses open-source components (PDFium, Avalonia, SkiaSharp, HarfBuzzSharp, .NET; on Android also AndroidX and
Material Components) under their own licences; packages include their notices in `THIRD-PARTY-NOTICES.txt`, and the
Android app under **About** > **Open-source notices**.
