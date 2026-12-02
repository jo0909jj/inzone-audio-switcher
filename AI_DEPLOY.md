# AI Agent Universal Deployment Guide (`AI_DEPLOY.md`)

> **Target Audience**: AI Coding Agents (Antigravity, GitHub Copilot, Claude Code, Codex, Cursor, etc.) deploying `inzone-audio-switcher` onto any Windows 10/11 PC.
>
> **Goal**: Automatically detect the host PC's audio endpoints and Sony INZONE Hub log environment, generate a machine-specific `config.json`, compile `InzoneAudioSwitcher.exe` using Windows' built-in `.NET Framework` compiler (zero external SDK/NuGet dependencies), register Windows Startup, launch the tray utility, and verify live switching.

---

## 0. Pre-flight Environment Check

Run a single PowerShell command to verify prerequisites:

```powershell
[PSCustomObject]@{
    OS            = (Get-CimInstance Win32_OperatingSystem).Caption
    HasCsc        = Test-Path "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    InzoneHubProc = [bool](Get-Process INZONEHub -ErrorAction SilentlyContinue)
    ActionLog     = Test-Path "$env:APPDATA\Sony\INZONE Hub\ActionLog.log"
    InzoneUsb     = @(Get-PnpDevice | Where-Object { $_.FriendlyName -match 'INZONE' } | Select-Object -ExpandProperty FriendlyName)
} | Format-List
```

### Expected Conditions
- `HasCsc` MUST be `True` (present by default on Windows 10/11).
- `InzoneHubProc` should be `True` and `ActionLog` should be `True` for Sony INZONE 2.4GHz USB dongle headsets (H9, H7, H5, H9 II, INZONE Buds, etc.).
  - If **INZONE Hub is not running**, check if installed at `C:\Program Files\Sony\INZONE Hub\INZONEHub.exe` and launch it first, or check Section 6 for adapting to non-INZONE headsets.

---

## 1. Discover Audio Playback Devices on This Machine

Run the bundled enumerator script in JSON mode:

```powershell
powershell -ExecutionPolicy Bypass -File .\list-audio-devices.ps1 -Json
```

Inspect the returned `FriendlyName` list and identify two active playback endpoints:
1. **`headsetDeviceMatch`**: The primary wireless headset playback endpoint.
   - For Sony INZONE H9 / H7 / H5 / H9 II: ALWAYS pick the **`- Game`** endpoint (high-quality stereo), **NOT** `- Chat` (narrowband telephony).
     - Example: `Headphone Game (INZONE H9 / INZONE H7 - Game)` or `Speakers (INZONE H5 - Game)`.
   - For Sony INZONE Buds (`WF-G700N`): pick the INZONE Buds playback endpoint.
2. **`fallbackDeviceMatch`**: The speaker / monitor / soundbar endpoint to fall back to when the headset powers off.
   - Examples: `LG ULTRAGEAR+`, `Speakers (Realtek(R) Audio)`, `DELL U2723QE`, `Speakers (USB Audio Device)`.
   - **Rule**: If there are multiple plausible fallback devices (e.g., monitor audio AND desktop speakers AND Steam Streaming Speakers — always ignore virtual devices like `Steam Streaming Speakers` / `VB-Cable` / `NVIDIA Broadcast` unless the user explicitly uses them), ask the user one concise question to confirm which fallback output they prefer.

---

## 2. Verify Signal Source (`ActionLog.log`)

Check the last 20 lines of INZONE Hub's real-time JSONL action log:

```powershell
Get-Content "$env:APPDATA\Sony\INZONE Hub\ActionLog.log" -Tail 20
```

Confirm how this PC's INZONE Hub version logs headset events:
- **Connected signals** (already handled in `InzoneAudioSwitcher.cs` -> `ParseSignal`):
  - `actionTypeId == 23011` / `actionTypeName == "ConnectDevice"` (with `targetDeviceModelName` containing `INZONE`)
  - `actionTypeId == 23001` / `actionTypeName == "DisplayedScreen"` with `currentScreenId` in `["SoundQualitySettingsView", "HeadsetSettingsView"]` and `targetDeviceModelName` containing `INZONE`
  - `MdrStatus` / `MdrSetting` (`23014` / `23004`) when `targetDeviceModelName` contains `INZONE`
- **Disconnected signals** (already handled in `ParseSignal` + `CheckDonglePresence`):
  - `actionTypeId == 23012` / `actionTypeName == "DisconnectDevice"`
  - `DisplayedScreen` with `currentScreenId` in `["HeadsetErrorMessageView", "WelcomeToInzoneHubView"]`
  - Physical removal of the USB dongle (`CoreAudio.FindActiveDevice(headsetDeviceMatch) == null`)

> **If a newer INZONE Hub version or headset model** (e.g., INZONE Buds / H9 II) uses a different `targetDeviceModelName` string or `currentScreenId` name in `ActionLog.log`, update `ParseSignal()` in `InzoneAudioSwitcher.cs` to match the observed strings before compiling.

---

## 3. Generate Machine-Specific `config.json`

Create `config.json` in the repository root (note: `config.json` is `.gitignore`d so machine-specific names won't dirty the repo).

Template:

```json
{
  "headsetDeviceMatch": "<EXACT_OR_UNIQUE_SUBSTRING_OF_HEADSET_GAME_ENDPOINT>",
  "fallbackDeviceMatch": "<EXACT_OR_UNIQUE_SUBSTRING_OF_SPEAKER_OR_MONITOR>",
  "headsetDisplayName": "<SHORT_LABEL_FOR_TOAST_AND_TRAY>",
  "fallbackDisplayName": "<SHORT_LABEL_FOR_TOAST_AND_TRAY>",
  "inzoneLogPath": "%APPDATA%\\Sony\\INZONE Hub\\ActionLog.log",
  "switchCommunicationsRole": true,
  "showNotifications": true,
  "notificationDurationMs": 1000,
  "pollIntervalMs": 1000
}
```

### Field Guidelines
- `headsetDeviceMatch` / `fallbackDeviceMatch`: Matched dynamically by case-insensitive substring against active Windows Core Audio `FriendlyName` (never hardcoded GUIDs, so GPU/USB driver updates won't break it).
- `headsetDisplayName` / `fallbackDisplayName`: Short human-readable labels shown in the 1-second High-DPI OSD Toast and system tray menu.
- `switchCommunicationsRole`: Keep `true` so apps like Discord/Teams using "Default" follow the switch; set `false` only if the user explicitly wants `Headphone Chat` pinned as Default Communications Device.
- `notificationDurationMs`: Duration in milliseconds for the bottom-right OSD Toast (default `1000` ms).

---

## 4. Build, Register Startup, and Launch

Run the one-shot installer script:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

What `install.ps1` does automatically:
1. Stops any existing `InzoneAudioSwitcher` instance.
2. Compiles `InzoneAudioSwitcher.cs` -> `InzoneAudioSwitcher.exe` via `build.ps1` (using `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`).
3. Creates a Windows Startup shortcut at `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\INZONE Audio Switcher.lnk` (pass `-NoStartup` to skip).
4. Starts `InzoneAudioSwitcher.exe` in the background and confirms the process is running.

---

## 5. Verification Checklist (MANDATORY)

After `install.ps1` completes, run these checks before reporting success to the user:

```powershell
Get-Process InzoneAudioSwitcher -ErrorAction SilentlyContinue | Select-Object ProcessName, Id, WorkingSet64
Get-Content .\switcher.log -Tail 10
```

Verify ALL of the following:
1. `InzoneAudioSwitcher` process is running.
2. `switcher.log` shows:
   - `Watching: C:\Users\<user>\AppData\Roaming\Sony\INZONE Hub\ActionLog.log`
   - `Headset match:` and `Fallback match:` match the intended devices.
   - No `Target audio device not found` or unhandled error lines.
3. Ask the user to verify in real time:
   - **Double-click** the system tray icon (`H` / `S`) to confirm manual toggle + crisp High-DPI 1-second OSD Toast.
   - **Power OFF** the headset -> confirm automatic switch to `fallbackDeviceMatch` within 1–2 seconds.
   - **Power ON** the headset -> confirm automatic switch back to `headsetDeviceMatch` within 1–2 seconds.

If the user's power-off or power-on does not trigger a switch:
- Read the newest lines of `%APPDATA%\Sony\INZONE Hub\ActionLog.log` and `.\switcher.log`.
- Compare the actual `actionTypeName` / `currentScreenId` emitted by INZONE Hub against `ParseSignal()` in `InzoneAudioSwitcher.cs`, patch it, and re-run `.\install.ps1`.

---

## 6. Adapting for Other Brands / Non-INZONE Wireless Headsets

The core architecture (`CoreAudio` `IPolicyConfig` switcher + High-DPI `QuickToastForm` OSD + WinForms System Tray) is completely brand-agnostic. To adapt this project for another USB wireless dongle headset (e.g., SteelSeries Arctis, Logitech G PRO X / G733, Razer BlackShark, Corsair HS80, ASUS ROG):

1. **Keep intact**: `CoreAudio`, `QuickToastForm`, `SwitcherAppContext` tray/startup/config logic.
2. **Replace only the signal source** (`ProcessLogUpdates` + `ParseSignal`):
   - **Companion app log**: Tail the vendor software's log file (e.g., SteelSeries GG, G HUB, Synapse, iCUE) with `FileShare.ReadWrite | FileShare.Delete` so you never conflict with the official software.
   - **USB HID / Serial**: If the vendor software is NOT installed (or exposes a shared HID collection), query the headset's wireless link status / battery feature report on a timer (e.g., via `HidD_*` or `HeadsetControl --battery`).
   - **Windows Endpoint State**: If the headset dongle properly toggles `DEVICE_STATE_ACTIVE` vs `DEVICE_STATE_UNPLUGGED`, `CheckDonglePresence()` already handles it out of the box — simply trigger `OnSignalChanged(true, "Endpoint active")` when `activeNow` transitions `false -> true`.
3. Rebuild with `.\install.ps1`.

---

## 7. Uninstall / Cleanup

```powershell
powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
```

This stops the running process and removes the Windows Startup shortcut cleanly.
