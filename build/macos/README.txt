PDF Unplugged — No AI. No cloud. No bloat. Just pages.

Requires macOS 12 Monterey or newer (Intel or Apple Silicon — pick the matching download:
osx-x64 = Intel, osx-arm64 = Apple Silicon).

First start (the app is not signed by Apple, so macOS may call it "damaged" - it is not):
  1. Drag "PDF Unplugged.app" to Applications (optional).
  2. Double-click "Open PDF Unplugged.command". If macOS refuses to open it, go to
     System Settings -> Privacy & Security and click "Open Anyway" next to its name
     (macOS 14 and older: right-click it -> Open -> Open).
     It clears the download flag, signs the app locally and starts it. Needed only once.
  Or in Terminal:
     xattr -dr com.apple.quarantine "/Applications/PDF Unplugged.app"
     codesign --force --deep --sign - "/Applications/PDF Unplugged.app"

To open PDFs with it by default: Finder -> select a PDF -> Get Info -> Open with -> PDF Unplugged -> Change All.

Licence: PDF Unplugged is free software under the MIT License (LICENSE.txt).
Third-party components and their licences: THIRD-PARTY-NOTICES.txt.
