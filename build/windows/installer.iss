; Copyright (c) 2026 Krzysztof Mazurkiewicz
; SPDX-License-Identifier: MIT

; PDF Unplugged — Windows installer (Inno Setup 6). Built by build/package.py:
;   ISCC /DVersion=1.0.0 /DSourceDir=build\out\win-x64 /DOutputDir=dist build\windows\installer.iss
; Installs for the current user without admin rights by default; "Install for all users" is offered
; in the first page and then asks for elevation.

#ifndef Version
  #define Version "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\out\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\dist"
#endif
#define AppName "PDF Unplugged"
#define AppExe "PdfUnplugged.exe"
#define ProgId "PdfUnplugged.Document"

[Setup]
AppId={{6F1D2C83-58A4-4E1B-9C3E-2B7A0D5E4F91}
AppName={#AppName}
AppVersion={#Version}
AppVerName={#AppName} {#Version}
AppPublisher=Krzysztof Mazurkiewicz
AppComments=No AI. No cloud. No bloat. Just pages.
VersionInfoVersion={#Version}
VersionInfoDescription={#AppName} Setup
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
ChangesAssociations=yes
CloseApplications=yes
RestartApplications=no
SetupIconFile=..\..\src\PdfUnplugged\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
LicenseFile={#SourceDir}\LICENSE.txt
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename=PdfUnplugged-{#Version}-win-x64-setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
LicenseLabel3=PDF Unplugged is free software under the MIT License. The open-source components it uses are listed, with their licences, in THIRD-PARTY-NOTICES.txt in the installation folder.
LicenseAccepted=I &accept the licence
LicenseNotAccepted=I do &not accept the licence

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked
Name: "openwith"; Description: "Add PDF Unplugged to ""Open with"" and Default apps for PDF files"; GroupDescription: "PDF files:"

[InstallDelete]
; An update replaces the whole program: remove the previous version's files first, so none are left over.
; (Settings live in %AppData%, not here.)
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\*.json"
Type: files; Name: "{app}\*.txt"
Type: files; Name: "{app}\{#AppExe}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "Read PDFs. Nothing else."
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Lets Win+R "PdfUnplugged" start it.
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\{#AppExe}"; ValueType: string; ValueData: "{app}\{#AppExe}"; Flags: uninsdeletekey
; Document type, "Open with" entry and Default apps registration. Windows lets only the user pick the default.
Root: HKA; Subkey: "Software\Classes\{#ProgId}"; ValueType: string; ValueData: "PDF Document"; Flags: uninsdeletekey; Tasks: openwith
Root: HKA; Subkey: "Software\Classes\{#ProgId}\DefaultIcon"; ValueType: string; ValueData: "{app}\{#AppExe},0"; Tasks: openwith
Root: HKA; Subkey: "Software\Classes\{#ProgId}\shell\open\command"; ValueType: string; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: openwith
Root: HKA; Subkey: "Software\Classes\.pdf\OpenWithProgids"; ValueType: string; ValueName: "{#ProgId}"; ValueData: ""; Flags: uninsdeletevalue; Tasks: openwith
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#AppName}"; Flags: uninsdeletekey; Tasks: openwith
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".pdf"; ValueData: ""; Tasks: openwith
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\shell\open\command"; ValueType: string; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: openwith
; Listed before its subkeys: uninstall runs entries in reverse, so this runs once they are gone.
Root: HKA; Subkey: "Software\PdfUnplugged"; Flags: uninsdeletekeyifempty
Root: HKA; Subkey: "Software\PdfUnplugged\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#AppName}"; Flags: uninsdeletekey; Tasks: openwith
Root: HKA; Subkey: "Software\PdfUnplugged\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Lightweight PDF reader. No AI. No cloud. No bloat."; Tasks: openwith
Root: HKA; Subkey: "Software\PdfUnplugged\Capabilities"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: "{app}\{#AppExe},0"; Tasks: openwith
Root: HKA; Subkey: "Software\PdfUnplugged\Capabilities\FileAssociations"; ValueType: string; ValueName: ".pdf"; ValueData: "{#ProgId}"; Tasks: openwith
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "{#AppName}"; ValueData: "Software\PdfUnplugged\Capabilities"; Flags: uninsdeletevalue; Tasks: openwith

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent
Filename: "ms-settings:defaultapps?registeredAppUser={#AppName}"; Description: "Make it the default PDF viewer (opens Windows Settings)"; Flags: shellexec postinstall skipifsilent unchecked; Tasks: openwith; Check: not IsAdminInstallMode
Filename: "ms-settings:defaultapps?registeredAppMachine={#AppName}"; Description: "Make it the default PDF viewer (opens Windows Settings)"; Flags: shellexec postinstall skipifsilent unchecked; Tasks: openwith; Check: IsAdminInstallMode
