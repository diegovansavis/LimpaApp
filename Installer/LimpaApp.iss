#define MyAppName "LimpaApp"
#ifndef MyAppVersion
  #define MyAppVersion "1.2.1"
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

[InstallDelete]
Type: filesandordirs; Name: "{commonappdata}\LimpaApp\logs"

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
  ScriptPath, ErrorPath, PsCmd: String;
  ResultCode: Integer;
  ErrorLines: TArrayOfString;
begin
  Result := '';
  StagingDir := ExpandConstant('{tmp}\la_stage');
  ForceDirectories(StagingDir);
  ScriptPath := ExpandConstant('{tmp}\la_fetch.ps1');
  ErrorPath := ExpandConstant('{tmp}\la_error.txt');

  { Link direto do manifesto da versao mais nova, sem a API do GitHub:
    a API tem limite por IP e ja escondeu atualizacao com limite estourado.
    Baixa so os arquivos do manifesto, confere tamanho e SHA-256, tenta
    de novo e devolve a causa verdadeira se falhar. }
  SaveStringToFile(ScriptPath,
    '$ErrorActionPreference = "Stop"' + #13#10 +
    '[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12' + #13#10 +
    '$hdr = @{ "User-Agent" = "LimpaApp-Installer"; "Cache-Control" = "no-cache" }' + #13#10 +
    '$stage = "' + StagingDir + '"' + #13#10 +
    '$errFile = "' + ErrorPath + '"' + #13#10 +
    'try {' + #13#10 +
    '  $manifest = $null' + #13#10 +
    '  for ($i = 1; $i -le 3 -and -not $manifest; $i++) {' + #13#10 +
    '    try { $manifest = Invoke-RestMethod -Uri "https://github.com/diegovansavis/LimpaApp/releases/latest/download/manifest.json" -Headers $hdr -TimeoutSec 20 }' + #13#10 +
    '    catch { if ($i -eq 3) { throw }; Start-Sleep -Seconds $i }' + #13#10 +
    '  }' + #13#10 +
    '  if (-not $manifest.files) { throw "manifesto sem arquivos" }' + #13#10 +
    '  foreach ($f in $manifest.files) {' + #13#10 +
    '    if ($f.name -match "(^|[/\\])\.\.([/\\]|$)" -or [IO.Path]::IsPathRooted($f.name)) { throw "nome de arquivo invalido no manifesto" }' + #13#10 +
    '    $dst = Join-Path $stage $f.name' + #13#10 +
    '    New-Item -ItemType Directory -Force (Split-Path $dst) | Out-Null' + #13#10 +
    '    $ok = $false' + #13#10 +
    '    for ($i = 1; $i -le 3 -and -not $ok; $i++) {' + #13#10 +
    '      try {' + #13#10 +
    '        Invoke-WebRequest -Uri $f.url -OutFile $dst -UseBasicParsing -Headers $hdr -TimeoutSec 600' + #13#10 +
    '        $sz = (Get-Item $dst).Length' + #13#10 +
    '        $hash = (Get-FileHash $dst -Algorithm SHA256).Hash.ToLower()' + #13#10 +
    '        if ($sz -ne [int64]$f.size -or $hash -ne $f.sha256.ToLower()) { throw "tamanho ou SHA-256 nao confere: " + $f.name }' + #13#10 +
    '        $ok = $true' + #13#10 +
    '      } catch { if ($i -eq 3) { throw }; Start-Sleep -Seconds $i }' + #13#10 +
    '    }' + #13#10 +
    '  }' + #13#10 +
    '} catch {' + #13#10 +
    '  Set-Content -Path $errFile -Value $_.Exception.Message -Encoding UTF8' + #13#10 +
    '  exit 1' + #13#10 +
    '}' + #13#10,
    False);

  PsCmd := '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + ScriptPath + '"';
  if not Exec('powershell.exe', PsCmd, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
  begin
    Result := 'Não foi possível baixar os arquivos do LimpaApp agora.';
    if LoadStringsFromFile(ErrorPath, ErrorLines) and (GetArrayLength(ErrorLines) > 0) then
      Result := Result + ' Causa: ' + ErrorLines[0];
    Result := Result + ' Confira a internet e tente de novo.';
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
    PsCopy := '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command "$ErrorActionPreference = ''Stop''; Copy-Item -Path ''' + StagingDir + '\*'' -Destination ''' + ExpandConstant('{app}') + ''' -Recurse -Force; Remove-Item -Path ''' + StagingDir + ''' -Recurse -Force -ErrorAction SilentlyContinue"';
    if not Exec('powershell.exe', PsCopy, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0)
      or not FileExists(ExpandConstant('{app}\{#MyAppExeName}')) then
    begin
      MsgBox('A cópia dos arquivos do LimpaApp não foi concluída. Feche o LimpaApp, se estiver aberto, e execute o instalador de novo.', mbError, MB_OK);
      Exit;
    end;
    if WizardSilent() then
    begin
      Exec(ExpandConstant('{app}\{#MyAppExeName}'), '', '', SW_SHOWNORMAL, ewNoWait, ResultCode);
    end;
  end;
end;
