#define MyAppName "LimpaApp"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "LimpaApp"
#define MyAppExeName "LimpaApp.exe"

[Setup]
AppId={{D0A0E2E3-64BE-4627-8BA3-4C876B476EE0}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=Output
OutputBaseFilename=LimpaApp-Setup-{#MyAppVersion}
SetupIconFile=..\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
InfoBeforeFile=TUTORIAL.txt
VersionInfoVersion=1.0.0.0
VersionInfoProductName={#MyAppName}
VersionInfoDescription=Instalador do {#MyAppName} - guia rápido incluso
VersionInfoCopyright={#MyAppPublisher}

[Languages]
Name: "brazilian"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "Criar atalho na área de trabalho"; GroupDescription: "Atalhos:"

[Files]
Source: "publish\LimpaApp.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "TUTORIAL.txt"; DestDir: "{app}\doc"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Comment: "Desinstalar programas, limpar e gerenciar drivers"
Name: "{autoprograms}\Tutorial do {#MyAppName}"; Filename: "{app}\doc\TUTORIAL.txt"; Comment: "Guia rapido do LimpaApp"
Name: "{autoprograms}\Desinstalar o {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Abrir o {#MyAppName} agora"; Flags: shellexec nowait postinstall skipifsilent
Filename: "{app}\doc\TUTORIAL.txt"; Description: "Abrir o tutorial do {#MyAppName}"; Flags: shellexec nowait postinstall skipifsilent unchecked
