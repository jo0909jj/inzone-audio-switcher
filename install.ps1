param(
    [switch]$NoStartup,
    [switch]$NoLaunch
)

$ErrorActionPreference = 'Stop'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $dir "InzoneAudioSwitcher.exe"
$cfg = Join-Path $dir "config.json"
$exampleCfg = Join-Path $dir "config.example.json"

if (-not (Test-Path $cfg) -and (Test-Path $exampleCfg)) {
    Copy-Item $exampleCfg $cfg
    Write-Host "Created config.json from config.example.json (please verify device names)." -ForegroundColor Yellow
}

# Stop existing instance before compiling
Get-Process InzoneAudioSwitcher -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300

& (Join-Path $dir "build.ps1")

if (-not $NoStartup) {
    $lnk = Join-Path ([Environment]::GetFolderPath('Startup')) "INZONE Audio Switcher.lnk"
    $ws = New-Object -ComObject WScript.Shell
    $sc = $ws.CreateShortcut($lnk)
    $sc.TargetPath = $exe
    $sc.WorkingDirectory = $dir
    $sc.Description = "Auto-switch Windows audio based on Sony INZONE headset connection state"
    $sc.Save()
    Write-Host "Registered Windows Startup shortcut: $lnk" -ForegroundColor Green
}

if (-not $NoLaunch) {
    Start-Process -FilePath $exe -WorkingDirectory $dir
    Start-Sleep -Seconds 1
    $proc = Get-Process InzoneAudioSwitcher -ErrorAction SilentlyContinue
    if ($proc) {
        Write-Host "InzoneAudioSwitcher is running (PID: $($proc.Id))." -ForegroundColor Green
    } else {
        throw "InzoneAudioSwitcher failed to start."
    }
}
