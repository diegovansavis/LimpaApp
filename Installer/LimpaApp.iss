#define MyAppName "LimpaApp"
#ifndef MyAppVersion
  #define MyAppVersion "1.2.0"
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
VersionInfoDescription={#MyAppName} setup - instalador pequeno (baixa do GitHub)
VersionInfoCopyright={#MyAppPublisher}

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
spanish.DesktopIcon=Crear un acceso directo en el escritorio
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
Source: "TUTORIAL.txt"; DestDir: "{app}\doc"; DestName: "TUTORIAL.txt"; Flags: ignoreversion; Languages: brazilian
Source: "TUTORIAL.en.txt"; DestDir: "{app}\doc"; DestName: "TUTORIAL.txt"; Flags: ignoreversion; Languages: english
Source: "TUTORIAL.es.txt"; DestDir: "{app}\doc"; DestName: "TUTORIAL.txt"; Flags: ignoreversion; Languages: spanish

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Comment: "{cm:AppComment}"
Name: "{autoprograms}\{cm:TutorialName}"; Filename: "{app}\doc\TUTORIAL.txt"; Comment: "{cm:TutorialComment}"
Name: "{autoprograms}\{cm:UninstallName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchApp}"; Flags: shellexec nowait postinstall skipifsilent
Filename: "{app}\doc\TUTORIAL.txt"; Description: "{cm:LaunchTutorial}"; Flags: shellexec nowait postinstall skipifsilent unchecked

[Code]
var
  StagingDir: String;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ScriptPath, PsCmd: String;
  ResultCode: Integer;
begin
  Result := '';
  StagingDir := ExpandConstant('{tmp}\la_stage');
  ForceDirectories(StagingDir);
  ScriptPath := ExpandConstant('{tmp}\la_fetch.ps1');

  SaveStringToFile(ScriptPath,
    '$ErrorActionPreference = "Stop"' + #13#10 +
    '[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12' + #13#10 +
    '$hdr = @{ "User-Agent" = "LimpaApp-Installer"; "Accept" = "application/vnd.github+json" }' + #13#10 +
    '$rel = Invoke-RestMethod -Uri "https://api.github.com/repos/diegovansavis/LimpaApp/releases/latest" -Headers $hdr -TimeoutSec 15' + #13#10 +
    '$mAsset = $rel.assets | Where-Object { $_.name -eq "manifest.json" } | Select-Object -First 1' + #13#10 +
    'if (-not $mAsset) { throw "manifest_missing" }' + #13#10 +
    '$manifest = Invoke-RestMethod -Uri $mAsset.browser_download_url -Headers $hdr -TimeoutSec 15' + #13#10 +
    '$stage = "' + StagingDir + '"' + #13#10 +
    'foreach ($f in $manifest.files) {' + #13#10 +
    '  $dst = Join-Path $stage $f.name' + #13#10 +
    '  New-Item -ItemType Directory -Force (Split-Path $dst) | Out-Null' + #13#10 +
    '  Invoke-WebRequest -Uri $f.url -OutFile $dst -UseBasicParsing -TimeoutSec 120' + #13#10 +
    '  $sz = (Get-Item $dst).Length' + #13#10 +
    '  $hash = (Get-FileHash $dst -Algorithm SHA256).Hash.ToLower()' + #13#10 +
    '  if ($sz -ne [int64]$f.size -or $hash -ne $f.sha256.ToLower()) { throw "integrity_fail" }' + #13#10 +
    '}' + #13#10,
    False);

  PsCmd := '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + ScriptPath + '"';
  if not Exec('powershell.exe', PsCmd, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
  begin
    Result := 'Sem internet ou não foi possível baixar os arquivos do GitHub agora. Conecte-se à internet e tente de novo.';
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  PsCopy: String;
begin
  if CurStep = ssInstall then
  begin
    Exec('taskkill.exe', '/F /IM LimpaApp.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(800);
  end
  else if CurStep = ssPostInstall then
  begin
    ForceDirectories(ExpandConstant('{app}'));
    PsCopy := '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command "Copy-Item -Path ''' + StagingDir + '\*'' -Destination ''' + ExpandConstant('{app}') + ''' -Recurse -Force; Remove-Item -Path ''' + StagingDir + ''' -Recurse -Force -ErrorAction SilentlyContinue"';
    Exec('powershell.exe', PsCopy, '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    if WizardSilent() then
    begin
      Exec(ExpandConstant('{app}\{#MyAppExeName}'), '', '', SW_SHOWNORMAL, ewNoWait, ResultCode);
    end;
  end;
end;
