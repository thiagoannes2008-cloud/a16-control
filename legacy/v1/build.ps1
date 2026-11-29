# Compila A16 Control con el compilador de C# que trae .NET Framework 4 (no hace falta instalar nada).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$out  = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $out | Out-Null

& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
    /out:"$out\A16Control.exe" `
    /win32manifest:"$root\src\app.manifest" `
    /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll /reference:System.Management.dll `
    "$root\src\Hardware.cs" "$root\src\Ui.cs"
if ($LASTEXITCODE -ne 0) { throw "Error de compilación" }
Write-Host "OK -> $out\A16Control.exe"
