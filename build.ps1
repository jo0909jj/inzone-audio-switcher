$ErrorActionPreference = 'Stop'
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "Cannot find csc.exe at $csc"
}

$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $dir "InzoneAudioSwitcher.cs"
$out = Join-Path $dir "InzoneAudioSwitcher.exe"

& $csc /nologo /target:winexe /optimize+ /out:"$out" `
    /r:System.dll `
    /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Web.Extensions.dll `
    /r:Microsoft.CSharp.dll `
    "$src"

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Built successfully: $out" -ForegroundColor Green
