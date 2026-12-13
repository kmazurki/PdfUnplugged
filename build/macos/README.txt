PDF Unplugged — No AI. No cloud. No bloat. Just pages.

Requires macOS 12 Monterey or newer (Intel or Apple Silicon — pick the matching download:
osx-x64 = Intel, osx-arm64 = Apple Silicon).

First start (the app is not notarised by Apple):
  1. Drag "PDF Unplugged.app" to Applications (optional) and open it.
  2. macOS says it cannot verify the app: click Done, then go to
     System Settings -> Privacy & Security and click "Open Anyway". Needed only once.
  If macOS says the app "is damaged" instead, double-click "Open PDF Unplugged.command"
  (it clears the download flag, signs the app locally and starts it), or in Terminal:
     xattr -dr com.apple.quarantine "/Applications/PDF Unplugged.app"
     codesign --force --deep --sign - "/Applications/PDF Unplugged.app"

To open PDFs with it by default: Finder -> select a PDF -> Get Info -> Open with -> PDF Unplugged -> Change All.

Licence: PDF Unplugged is free software under the MIT License (LICENSE.txt).
Third-party components and their licences: THIRD-PARTY-NOTICES.txt.
