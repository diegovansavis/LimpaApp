$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Join-Path $here '..\LimpaApp.csproj'
$pub  = Join-Path $here 'publish'
[xml]$projXml = Get-Content $proj -Raw -Encoding UTF8
$ver = ($projXml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
if (-not $ver) { throw 'Versao nao encontrada no csproj (<Version>)' }
if ($ver -notmatch '^\d+\.\d+\.\d+$') { throw "Versao invalida no csproj: $ver (use X.Y.Z)" }
Write-Host "Versao do LimpaApp: $ver"
if (Test-Path $pub) { Remove-Item -Recurse -Force $pub }
dotnet publish $proj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o $pub
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falhou ($LASTEXITCODE)" }

$iscc = @(
    (Join-Path $here '..\..\_build_tools\innosetup\ISCC.exe'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
    'C:\Program Files\Inno Setup 6\ISCC.exe'
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'ISCC.exe do Inno Setup nao encontrado. Instale o Inno Setup 6.' }

& $iscc "/DMyAppVersion=$ver" (Join-Path $here 'LimpaApp.iss')
if ($LASTEXITCODE -ne 0) { throw "ISCC falhou ($LASTEXITCODE)" }

$setup = Join-Path $here "Output\LimpaApp-Setup-$ver.exe"
Copy-Item $setup (Join-Path $here "..\..\LimpaApp-Setup-$ver.exe") -Force
Write-Host "Instalador gerado: $setup"
