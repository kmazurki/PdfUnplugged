PDF Unplugged — No AI. No cloud. No bloat. Just pages.

Two ways to get it on Windows 10/11 (64-bit). Pick one:

1. Installer (recommended): PdfUnplugged-<version>-win-x64-setup.exe
   - Installs for your user only, no admin rights needed ("for all users" is offered and asks for admin).
   - Adds a Start menu entry, optionally a desktop shortcut, and lists the app under "Open with" and
     Windows Settings > Default apps for PDF files.
   - To update, run the newer setup: it replaces the installed version in place.
   - Remove it like any app: Settings > Apps > PDF Unplugged > Uninstall.
   Windows SmartScreen may warn because the installer is not code-signed: "More info" > "Run anyway".

2. Portable: PdfUnplugged-<version>-win-x64.zip
   - Unzip anywhere and run PdfUnplugged.exe. Nothing is installed; delete the folder to remove it.
   - To open PDFs with it by default: right-click a PDF > Open with > Choose another app >
     Look for another app on this PC > pick PdfUnplugged.exe > Always.

Either way, settings (window size, page setup) live in %AppData%\PdfUnplugged\settings.json.

Licence: PDF Unplugged is free software under the MIT License (LICENSE.txt).
Third-party components and their licences: THIRD-PARTY-NOTICES.txt.
