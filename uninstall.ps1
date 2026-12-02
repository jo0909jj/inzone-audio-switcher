$ErrorActionPreference = 'Stop'

Get-Process InzoneAudioSwitcher -ErrorAction SilentlyContinue | Stop-Process -Force
$lnk = Join-Path ([Environment]::GetFolderPath('Startup')) "INZONE Audio Switcher.lnk"
if (Test-Path $lnk) {
    Remove-Item $lnk -Force
    Write-Host "Removed Windows Startup shortcut: $lnk" -ForegroundColor Green
} else {
    Write-Host "No startup shortcut found."
}
Write-Host "InzoneAudioSwitcher stopped and uninstalled from startup." -ForegroundColor Green
