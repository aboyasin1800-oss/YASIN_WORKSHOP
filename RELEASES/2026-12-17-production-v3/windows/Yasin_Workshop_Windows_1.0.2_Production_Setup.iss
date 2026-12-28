; Yasin Workshop production Windows installer - version 1.0.2+3
#define AppName "معمل ياسين"
#define AppVersion "1.0.2+3"
#define AppId "YasinWorkshopMobileProductionSignedV1"
#define SourceDir "d:\YASIN_WORKSHOP\src\yasin_workshop_mobile\build\windows\x64\runner\Release"
#define OutputDir "d:\YASIN_WORKSHOP\RELEASES\2026-12-17-production-v3\windows"
#define AppIcon "d:\YASIN_WORKSHOP\src\yasin_workshop_mobile\windows\runner\resources\app_icon.ico"

[Setup]
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=معمل ياسين
AppId={#AppId}
DefaultDirName={commonpf64}\Yasin Workshop
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Uninstallable=yes
CreateUninstallRegKey=yes
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\yasin_workshop_mobile.exe
SetupIconFile={#AppIcon}
OutputDir={#OutputDir}
OutputBaseFilename=Yasin_Workshop_Windows_1.0.2_Production_Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"

[Files]
Source: "{#SourceDir}\yasin_workshop_mobile.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\flutter_windows.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\dartjni.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\sqlite3.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\native_assets.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\file_selector_windows_plugin.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\share_plus_plugin.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\speech_to_text_windows_plugin.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\url_launcher_windows_plugin.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\data\*"; DestDir: "{app}\data"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\معمل ياسين"; Filename: "{app}\yasin_workshop_mobile.exe"; IconFilename: "{#AppIcon}"
Name: "{autodesktop}\معمل ياسين"; Filename: "{app}\yasin_workshop_mobile.exe"; IconFilename: "{#AppIcon}"
