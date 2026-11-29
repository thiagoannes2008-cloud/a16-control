# Compila, prueba y publica A16 Control.
#   .\build.ps1             -> tests + dist\A16Control.exe (un solo archivo, no necesita instalar .NET)
#   .\build.ps1 -Small      -> además dist\small\A16Control.exe (pequeño, necesita .NET Desktop Runtime 10)
#   .\build.ps1 -Shots      -> además regenera las capturas de docs\img
param([switch]$Small, [switch]$Shots)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$cmd = Get-Command dotnet -ErrorAction SilentlyContinue
$dotnet = if ($cmd) { $cmd.Source } else { 'C:\Program Files\dotnet\dotnet.exe' }
$app = Join-Path $root 'src\A16Control.App'

& $dotnet test (Join-Path $root 'tests\A16Control.Tests') -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Los tests han fallado' }

& $dotnet publish $app -c Release -r win-x64 --self-contained true --nologo -v q `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o (Join-Path $root 'dist')
if ($LASTEXITCODE -ne 0) { throw 'Error al publicar' }

if ($Small) {
    & $dotnet publish $app -c Release -r win-x64 --self-contained false --nologo -v q `
        -p:PublishSingleFile=true -p:DebugType=none -o (Join-Path $root 'dist\small')
}

if ($Shots) {
    $img = Join-Path $root 'docs\img'
    & (Join-Path $root 'dist\A16Control.exe') --render $img | Out-Null
    Start-Process (Join-Path $root 'dist\A16Control.exe') -ArgumentList "--render `"$img`" --battery" -Wait
}

Get-ChildItem (Join-Path $root 'dist') -Filter *.exe -Recurse | ForEach-Object { '{0}  {1:N1} MB' -f $_.FullName, ($_.Length / 1MB) }
