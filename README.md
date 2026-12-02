# INZONE Audio Switcher

讓 **Sony INZONE 系列 2.4GHz 無線耳機（H9 / H7 / H5 / Buds 等）** 在 Windows 上像藍牙耳機一樣自動切換音訊輸出：

- **耳機開機連上訊號** → 自動切換預設輸出為耳機（例如 `Headphone Game (INZONE H9 / INZONE H7 - Game)`）
- **耳機關機／自動休眠／拔除 USB 接收器** → 自動切回喇叭或螢幕音效（例如 `LG ULTRAGEAR+` / `Realtek Speakers`）

---

## 為什麼需要這個工具？

Sony INZONE 的 2.4GHz USB 接收器插在電腦上時，Windows 會永遠認定該 USB 音效卡處於「已連接」狀態，不會因為耳機本體關機而自動切回喇叭。
同時，官方的 **INZONE Hub** 會獨佔接收器的虛擬序列埠（COM Port），導致多數第三方硬體輪詢工具與 INZONE Hub 衝突。

**INZONE Audio Switcher** 採用零衝突設計：
- 與 **INZONE Hub** 完美共存，不搶佔 COM Port，保留完整 EQ、空間音效、降噪與 Game/Chat 平衡功能。
- 即時監聽 `INZONE Hub` 寫入的 `ActionLog.log` 連線／斷線事件（毫秒級反應）＋ USB 接收器移除偵測。
- 透過 Windows Core Audio `IPolicyConfig` 即時切換預設播放裝置（`Console`、`Multimedia`、`Communications`）。
- 僅在「連線 ↔ 斷線」狀態轉換時觸發，不干擾平時手動切換輸出裝置。
- 內建 **Per-Monitor DPI Aware v2** + **Windows 11 DWM 原生抗鋸齒圓角**的 **1 秒輕量浮動提示框（OSD Toast）**，支援 4K/5K 高解析度螢幕，不搶焦點、可穿透點擊、不堆積 Windows 通知中心。
- **零外部相依套件**：純 C# 單檔原始碼，直接用 Windows 內建 `.NET Framework` 的 `csc.exe` 編譯成單一 `.exe`（約 30 KB）。

---

## 讓 AI 幫你在其他電腦一鍵部署

在其他 Windows 電腦上，只要把這個專案連結交給你的 AI 代理（Antigravity、GitHub Copilot、Claude Code、Codex、Cursor 等），貼上這句話即可全自動偵測裝置、設定並完成部署：

> 「請 clone 這個 repo，閱讀 `AI_DEPLOY.md` 並依步驟自動偵測這台電腦的音訊裝置、建立 `config.json`、編譯並設定開機自動啟動。」

完整機器可讀部署手冊請見：[**`AI_DEPLOY.md`**](./AI_DEPLOY.md)

---

## 手動快速安裝（Windows 10 / 11）

1. **取得程式碼**
   ```powershell
   git clone https://github.com/jo0909jj/inzone-audio-switcher.git
   cd inzone-audio-switcher
   ```
2. **查看本機所有啟用中的播放裝置名稱**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\list-audio-devices.ps1
   ```
3. **建立設定檔 `config.json`**
   複製 `config.example.json` 為 `config.json`，填入你的耳機與喇叭名稱（支援不區分大小寫的部分字串比對）：
   ```json
   {
     "headsetDeviceMatch": "Headphone Game (INZONE H9 / INZONE H7 - Game)",
     "fallbackDeviceMatch": "LG ULTRAGEAR+",
     "headsetDisplayName": "INZONE 耳機",
     "fallbackDisplayName": "LG ULTRAGEAR+",
     "inzoneLogPath": "%APPDATA%\\Sony\\INZONE Hub\\ActionLog.log",
     "switchCommunicationsRole": true,
     "showNotifications": true,
     "notificationDurationMs": 1000,
     "pollIntervalMs": 1000
   }
   ```
4. **編譯、設定開機自動啟動並執行**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1
   ```

---

## 系統匣操作說明

工作列右下角圖示狀態：
- **綠色 `H`**：INZONE 耳機已連線
- **藍色 `S`**：耳機未連線（使用備援喇叭／螢幕）
- **灰色 `P`**：已暫停自動切換

常用操作：
- **雙擊圖示**：快速在耳機與喇叭之間切換
- **右鍵選單**：啟用／暫停自動切換、切換 OSD 通知開關、開關「開機自動啟動」、手動立即切換、開啟 `switcher.log`

---

## 移除開機啟動與停止程式

```powershell
powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
```

## 授權條款

[MIT License](./LICENSE)
