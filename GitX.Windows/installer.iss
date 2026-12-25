#ifndef AppVersion
  #define AppVersion "0.2.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\.build\publish\win-x64\Release"
#endif
#ifndef OutputDir
  #define OutputDir "..\.build\dist"
#endif

[Setup]
AppId={{9E5B2D4E-4A31-4C7D-9B72-6A0E1C4D8F10}}
AppName=GitX
AppVersion={#AppVersion}
AppPublisher=GitX
AppPublisherURL=https://github.com/zcnovice/GitX
DefaultDirName={autopf}\GitX
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename=GitX-v{#AppVersion}-Windows-x64
SetupIconFile=App\Assets\GitX.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=auto
LanguageDetectionMethod=uilanguage
CloseApplications=yes
RestartApplications=no
UninstallDisplayIcon={app}\GitX.exe

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Default.isl,Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
chinesesimplified.CreateDesktopShortcut=创建桌面快捷方式(&D)
chinesesimplified.AdditionalIcons=附加图标：
chinesesimplified.LaunchGitX=启动 GitX
english.CreateDesktopShortcut=Create a &desktop shortcut
english.AdditionalIcons=Additional icons:
english.LaunchGitX=Launch GitX

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopShortcut}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\GitX"; Filename: "{app}\GitX.exe"; IconFilename: "{app}\GitX.exe"
Name: "{autodesktop}\GitX"; Filename: "{app}\GitX.exe"; IconFilename: "{app}\GitX.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\GitX.exe"; Description: "{cm:LaunchGitX}"; Flags: nowait postinstall skipifsilent
