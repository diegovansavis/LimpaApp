#define MyAppName "LimpaApp"
#ifndef MyAppVersion
  #define MyAppVersion "1.1.0"
#endif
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
ShowLanguageDialog=no
VersionInfoVersion={#MyAppVersion}.0
VersionInfoProductName={#MyAppName}
VersionInfoDescription={#MyAppName} setup - quick guide included
VersionInfoCopyright={#MyAppPublisher}

; English is listed first so it is the fallback for unsupported Windows languages.
[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"; InfoBeforeFile: "TUTORIAL.en.txt"
Name: "brazilian"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"; InfoBeforeFile: "TUTORIAL.txt"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"; InfoBeforeFile: "TUTORIAL.es.txt"

[CustomMessages]
english.DesktopIcon=Create a desktop shortcut
english.ShortcutsGroup=Shortcuts:
english.AppComment=Uninstall programs, clean up and manage drivers
english.TutorialName={#MyAppName} tutorial
english.TutorialComment=LimpaApp quick guide
english.UninstallName=Uninstall {#MyAppName}
english.LaunchApp=Launch {#MyAppName} now
english.LaunchTutorial=Open the {#MyAppName} tutorial
brazilian.DesktopIcon=Criar atalho na área de trabalho
brazilian.ShortcutsGroup=Atalhos:
brazilian.AppComment=Desinstalar programas, limpar e gerenciar drivers
brazilian.TutorialName=Tutorial do {#MyAppName}
brazilian.TutorialComment=Guia rápido do LimpaApp
brazilian.UninstallName=Desinstalar o {#MyAppName}
brazilian.LaunchApp=Abrir o {#MyAppName} agora
brazilian.LaunchTutorial=Abrir o tutorial do {#MyAppName}
spanish.DesktopIcon=Criar un acceso directo en el escritorio
spanish.ShortcutsGroup=Accesos directos:
spanish.AppComment=Desinstalar programas, limpiar y administrar controladores
spanish.TutorialName=Tutorial de {#MyAppName}
spanish.TutorialComment=Guía rápida de LimpaApp
spanish.UninstallName=Desinstalar {#MyAppName}
spanish.LaunchApp=Abrir {#MyAppName} ahora
spanish.LaunchTutorial=Abrir el tutorial de {#MyAppName}

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; GroupDescription: "{cm:ShortcutsGroup}"

[Files]
Source: "publish\LimpaApp.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "TUTORIAL.txt"; DestDir: "{app}\doc"; DestName: "TUTORIAL.txt"; Flags: ignoreversion; Languages: brazilian
Source: "TUTORIAL.en.txt"; DestDir: "{app}\doc"; DestName: "TUTORIAL.txt"; Flags: ignoreversion; Languages: english
Source: "TUTORIAL.es.txt"; DestDir: "{app}\doc"; DestName: "TUTORIAL.txt"; Flags: ignoreversion; Languages: spanish

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Comment: "{cm:AppComment}"
Name: "{autoprograms}\{cm:TutorialName}"; Filename: "{app}\doc\TUTORIAL.txt"; Comment: "{cm:TutorialComment}"
Name: "{autoprograms}\{cm:UninstallName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchApp}"; Flags: shellexec nowait postinstall skipifsilent
Filename: "{app}\doc\TUTORIAL.txt"; Description: "{cm:LaunchTutorial}"; Flags: shellexec nowait postinstall skipifsilent unchecked
