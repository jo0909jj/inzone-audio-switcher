using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace InzoneAudioSwitcher
{
    public class AppConfig
    {
        public string headsetDeviceMatch = "Headphone Game (INZONE H9 / INZONE H7 - Game)";
        public string fallbackDeviceMatch = "Speakers";
        public string headsetDisplayName = "";
        public string fallbackDisplayName = "";
        public string inzoneLogPath = @"%APPDATA%\Sony\INZONE Hub\ActionLog.log";
        public bool switchCommunicationsRole = true;
        public bool showNotifications = true;
        public int notificationDurationMs = 1000;
        public int pollIntervalMs = 1000;

        public string GetHeadsetLabel()
        {
            return !string.IsNullOrWhiteSpace(headsetDisplayName) ? headsetDisplayName : "INZONE 耳機";
        }

        public string GetFallbackLabel()
        {
            return !string.IsNullOrWhiteSpace(fallbackDisplayName)
                ? fallbackDisplayName
                : (!string.IsNullOrWhiteSpace(fallbackDeviceMatch) ? fallbackDeviceMatch : "預設喇叭");
        }
    }

    internal static class CoreAudio
    {
        private const int eRender = 0;
        private const int DEVICE_STATE_ACTIVE = 0x00000001;

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            int GetCount(out uint pcDevices);
            int Item(uint nDevice, out IMMDevice ppDevice);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            int GetState(out uint pdwState);
        }

        [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            int GetCount(out uint cProps);
            int GetAt(uint iProp, out PROPERTYKEY pkey);
            int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct PROPVARIANT
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public IntPtr ptr;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
        private class PolicyConfigClient { }

        [Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
            int GetDeviceFormat(string pszDeviceName, int bDefault, IntPtr ppFormat);
            int ResetDeviceFormat(string pszDeviceName);
            int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr MixFormat);
            int GetProcessingPeriod(string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
            int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
            int GetShareMode(string pszDeviceName, IntPtr pMode);
            int SetShareMode(string pszDeviceName, IntPtr mode);
            int GetPropertyValue(string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);
            int SetPropertyValue(string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);
            int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int role);
            int SetEndpointVisibility(string pszDeviceName, int bVisible);
        }

        public class AudioEndpoint
        {
            public string Id;
            public string FriendlyName;
        }

        private static string GetFriendlyName(IMMDevice dev)
        {
            IPropertyStore store;
            if (dev.OpenPropertyStore(0, out store) != 0 || store == null) return "";
            try
            {
                var pkey = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                PROPVARIANT pv;
                if (store.GetValue(ref pkey, out pv) != 0) return "";
                try
                {
                    if (pv.vt == 31 && pv.ptr != IntPtr.Zero)
                        return Marshal.PtrToStringUni(pv.ptr) ?? "";
                    return "";
                }
                finally
                {
                    PropVariantClear(ref pv);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(store);
            }
        }

        public static List<AudioEndpoint> GetActivePlaybackDevices()
        {
            var result = new List<AudioEndpoint>();
            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection collection = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                if (enumerator.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, out collection) != 0 || collection == null)
                    return result;

                uint count;
                collection.GetCount(out count);
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev = null;
                    try
                    {
                        if (collection.Item(i, out dev) == 0 && dev != null)
                        {
                            string id;
                            dev.GetId(out id);
                            string name = GetFriendlyName(dev);
                            result.Add(new AudioEndpoint { Id = id, FriendlyName = name });
                        }
                    }
                    finally
                    {
                        if (dev != null) Marshal.ReleaseComObject(dev);
                    }
                }
            }
            finally
            {
                if (collection != null) Marshal.ReleaseComObject(collection);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
            return result;
        }

        public static AudioEndpoint GetDefaultPlaybackDevice()
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice dev = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                if (enumerator.GetDefaultAudioEndpoint(eRender, 0, out dev) != 0 || dev == null)
                    return null;
                string id;
                dev.GetId(out id);
                string name = GetFriendlyName(dev);
                return new AudioEndpoint { Id = id, FriendlyName = name };
            }
            catch
            {
                return null;
            }
            finally
            {
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        public static AudioEndpoint FindActiveDevice(string match)
        {
            if (string.IsNullOrWhiteSpace(match)) return null;
            var devices = GetActivePlaybackDevices();
            foreach (var d in devices)
            {
                if (string.Equals(d.FriendlyName, match, StringComparison.OrdinalIgnoreCase))
                    return d;
            }
            foreach (var d in devices)
            {
                if (d.FriendlyName != null && d.FriendlyName.IndexOf(match, StringComparison.OrdinalIgnoreCase) >= 0)
                    return d;
            }
            return null;
        }

        public static bool SetDefaultPlaybackDevice(string deviceId, bool includeCommunications)
        {
            object client = null;
            try
            {
                client = new PolicyConfigClient();
                var policy = (IPolicyConfig)client;
                int hr0 = policy.SetDefaultEndpoint(deviceId, 0); // eConsole
                int hr1 = policy.SetDefaultEndpoint(deviceId, 1); // eMultimedia
                int hr2 = includeCommunications ? policy.SetDefaultEndpoint(deviceId, 2) : 0; // eCommunications
                return hr0 == 0 && hr1 == 0 && hr2 == 0;
            }
            finally
            {
                if (client != null) Marshal.ReleaseComObject(client);
            }
        }
    }

    internal enum HeadsetSignal
    {
        None,
        Connected,
        Disconnected
    }

    internal class QuickToastForm : Form
    {
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        private const int SW_SHOWNOACTIVATE = 4;

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;
        private const int DWMWA_BORDER_COLOR = 34;

        private string _title = "";
        private string _body = "";
        private string _badgeText = "H";
        private Color _accentColor = Color.FromArgb(34, 197, 94);
        private float _scale = 1f;
        private bool _dwmInitialized = false;

        private readonly System.Windows.Forms.Timer _holdTimer;
        private readonly System.Windows.Forms.Timer _fadeTimer;

        public QuickToastForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.FromArgb(28, 28, 34);
            Size = new Size(340, 72);
            Opacity = 0.96;

            _holdTimer = new System.Windows.Forms.Timer();
            _holdTimer.Tick += (s, e) =>
            {
                _holdTimer.Stop();
                _fadeTimer.Start();
            };

            _fadeTimer = new System.Windows.Forms.Timer { Interval = 15 };
            _fadeTimer.Tick += (s, e) =>
            {
                if (Opacity > 0.08)
                {
                    Opacity -= 0.12;
                }
                else
                {
                    _fadeTimer.Stop();
                    Hide();
                }
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
                return cp;
            }
        }

        private float GetCurrentScale()
        {
            try
            {
                uint dpi = GetDpiForWindow(Handle);
                if (dpi >= 96) return dpi / 96f;
            }
            catch { }
            using (var g = CreateGraphics())
            {
                return g.DpiX / 96f;
            }
        }

        private void ApplyDwmStyling()
        {
            if (_dwmInitialized) return;
            try
            {
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
                int borderColor = 0x004A443E; // Subtle dark border (COLORREF 0x00BBGGRR)
                DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
                _dwmInitialized = true;
            }
            catch { }
        }

        public void ShowToast(string title, string body, Color accentColor, string badgeText, int durationMs)
        {
            _title = title ?? "";
            _body = body ?? "";
            _accentColor = accentColor;
            _badgeText = badgeText ?? "";

            _fadeTimer.Stop();
            _holdTimer.Stop();

            // Ensure handle is created and query actual monitor DPI
            var _ = Handle;
            ApplyDwmStyling();

            Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
            _scale = GetCurrentScale();
            int w = (int)Math.Round(350 * _scale);
            int h = (int)Math.Round(74 * _scale);
            int margin = (int)Math.Round(16 * _scale);

            Size = new Size(w, h);
            Location = new Point(workArea.Right - w - margin, workArea.Bottom - h - margin);

            Opacity = 0.96;
            Invalidate();

            if (!Visible)
            {
                ShowWindow(Handle, SW_SHOWNOACTIVATE);
                Visible = true;
            }

            _holdTimer.Interval = Math.Max(300, durationMs);
            _holdTimer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            float s = _scale > 0 ? _scale : 1f;

            // Accent badge circle
            float badgeSize = 38f * s;
            float badgeX = 16f * s;
            float badgeY = (Height - badgeSize) / 2f;
            var badgeRect = new RectangleF(badgeX, badgeY, badgeSize, badgeSize);
            using (var brush = new SolidBrush(_accentColor))
            {
                g.FillEllipse(brush, badgeRect);
            }
            using (var badgeFont = new Font("Segoe UI", 17f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.DrawString(_badgeText, badgeFont, Brushes.White, new RectangleF(badgeX, badgeY + 0.5f * s, badgeSize, badgeSize), sf);
            }

            // Title & body (pixel-sized scaled by exact DPI for razor-sharp rendering)
            float textX = 66f * s;
            float textW = Width - textX - 14f * s;
            using (var titleFont = new Font("Microsoft JhengHei UI", 15f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var bodyFont = new Font("Segoe UI", 12f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var bodyBrush = new SolidBrush(Color.FromArgb(205, 210, 220)))
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawString(_title, titleFont, Brushes.White, new RectangleF(textX, 15f * s, textW, 24f * s), sf);
                g.DrawString(_body, bodyFont, bodyBrush, new RectangleF(textX, 41f * s, textW, 20f * s), sf);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _holdTimer.Dispose();
                _fadeTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal class SwitcherAppContext : ApplicationContext
    {
        private readonly string _appDir;
        private readonly string _configPath;
        private readonly string _logPath;
        private readonly string _startupShortcutPath;
        private AppConfig _config;
        private string _inzoneActionLogPath;

        private NotifyIcon _trayIcon;
        private ToolStripMenuItem _statusItem;
        private ToolStripMenuItem _currentDeviceItem;
        private ToolStripMenuItem _autoSwitchItem;
        private ToolStripMenuItem _notifyItem;
        private ToolStripMenuItem _startupItem;

        private Icon _iconConnected;
        private Icon _iconDisconnected;
        private Icon _iconPaused;

        private FileSystemWatcher _watcher;
        private System.Windows.Forms.Timer _pollTimer;
        private readonly Control _uiControl;
        private QuickToastForm _toastForm;
        private readonly object _syncLock = new object();

        private long _lastFileOffset = 0;
        private bool _autoSwitchEnabled = true;
        private bool? _headsetConnected = null;
        private bool _donglePresent = true;

        private static readonly Regex RxActionTypeName = new Regex("\"actionTypeName\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex RxActionTypeId = new Regex("\"actionTypeId\"\\s*:\\s*(\\d+)", RegexOptions.Compiled);
        private static readonly Regex RxCurrentScreenId = new Regex("\"currentScreenId\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex RxModelName = new Regex("\"targetDeviceModelName\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);

        public SwitcherAppContext()
        {
            _appDir = AppDomain.CurrentDomain.BaseDirectory;
            _configPath = Path.Combine(_appDir, "config.json");
            _logPath = Path.Combine(_appDir, "switcher.log");
            _startupShortcutPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                "INZONE Audio Switcher.lnk");

            _uiControl = new Control();
            var _ = _uiControl.Handle; // Force handle creation on UI thread

            LoadConfig();
            _inzoneActionLogPath = Environment.ExpandEnvironmentVariables(_config.inzoneLogPath);

            _iconConnected = CreateStatusIcon(Color.FromArgb(34, 197, 94), "H");     // Green = Headset
            _iconDisconnected = CreateStatusIcon(Color.FromArgb(59, 130, 246), "S"); // Blue = Speaker
            _iconPaused = CreateStatusIcon(Color.FromArgb(156, 163, 175), "P");      // Gray = Paused

            InitTray();
            Log("INZONE Audio Switcher started.");
            Log("Watching: " + _inzoneActionLogPath);
            Log("Headset match: " + _config.headsetDeviceMatch);
            Log("Fallback match: " + _config.fallbackDeviceMatch);

            InitializeStateFromExistingLog();
            StartWatching();
        }

        private void LoadConfig()
        {
            _config = new AppConfig();
            try
            {
                if (File.Exists(_configPath))
                {
                    string json = File.ReadAllText(_configPath, Encoding.UTF8);
                    var ser = new JavaScriptSerializer();
                    var loaded = ser.Deserialize<AppConfig>(json);
                    if (loaded != null) _config = loaded;
                }
                else
                {
                    SaveConfig();
                }
            }
            catch (Exception ex)
            {
                Log("Config load error (using defaults): " + ex.Message);
            }
        }

        private void SaveConfig()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine("  \"headsetDeviceMatch\": \"" + EscapeJson(_config.headsetDeviceMatch) + "\",");
                sb.AppendLine("  \"fallbackDeviceMatch\": \"" + EscapeJson(_config.fallbackDeviceMatch) + "\",");
                sb.AppendLine("  \"headsetDisplayName\": \"" + EscapeJson(_config.headsetDisplayName) + "\",");
                sb.AppendLine("  \"fallbackDisplayName\": \"" + EscapeJson(_config.fallbackDisplayName) + "\",");
                sb.AppendLine("  \"inzoneLogPath\": \"" + EscapeJson(_config.inzoneLogPath) + "\",");
                sb.AppendLine("  \"switchCommunicationsRole\": " + (_config.switchCommunicationsRole ? "true" : "false") + ",");
                sb.AppendLine("  \"showNotifications\": " + (_config.showNotifications ? "true" : "false") + ",");
                sb.AppendLine("  \"notificationDurationMs\": " + _config.notificationDurationMs + ",");
                sb.AppendLine("  \"pollIntervalMs\": " + _config.pollIntervalMs);
                sb.AppendLine("}");
                File.WriteAllText(_configPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        private static string EscapeJson(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private void InitTray()
        {
            var menu = new ContextMenuStrip();

            _statusItem = new ToolStripMenuItem("狀態：初始化中...") { Enabled = false };
            _currentDeviceItem = new ToolStripMenuItem("目前輸出：讀取中...") { Enabled = false };

            _autoSwitchItem = new ToolStripMenuItem("啟用自動切換") { Checked = true, CheckOnClick = true };
            _autoSwitchItem.CheckedChanged += (s, e) =>
            {
                _autoSwitchEnabled = _autoSwitchItem.Checked;
                Log("Auto-switch " + (_autoSwitchEnabled ? "enabled" : "paused"));
                UpdateTrayVisuals();
            };

            _notifyItem = new ToolStripMenuItem("切換時顯示通知") { Checked = _config.showNotifications, CheckOnClick = true };
            _notifyItem.CheckedChanged += (s, e) =>
            {
                _config.showNotifications = _notifyItem.Checked;
                SaveConfig();
            };

            var switchHeadsetItem = new ToolStripMenuItem("立即切到 " + _config.GetHeadsetLabel(), null, (s, e) =>
            {
                SwitchAudio(true, "手動切換");
            });

            var switchSpeakerItem = new ToolStripMenuItem("立即切回 " + _config.GetFallbackLabel(), null, (s, e) =>
            {
                SwitchAudio(false, "手動切換");
            });

            _startupItem = new ToolStripMenuItem("開機自動啟動") { Checked = File.Exists(_startupShortcutPath), CheckOnClick = true };
            _startupItem.CheckedChanged += (s, e) =>
            {
                SetStartup(_startupItem.Checked);
            };

            var openLogItem = new ToolStripMenuItem("開啟紀錄檔 (switcher.log)", null, (s, e) =>
            {
                try
                {
                    if (!File.Exists(_logPath)) File.WriteAllText(_logPath, "", Encoding.UTF8);
                    Process.Start("notepad.exe", "\"" + _logPath + "\"");
                }
                catch { }
            });

            var exitItem = new ToolStripMenuItem("結束", null, (s, e) => ExitApp());

            menu.Items.Add(_statusItem);
            menu.Items.Add(_currentDeviceItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_autoSwitchItem);
            menu.Items.Add(_notifyItem);
            menu.Items.Add(_startupItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(switchHeadsetItem);
            menu.Items.Add(switchSpeakerItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(openLogItem);
            menu.Items.Add(exitItem);

            menu.Opening += (s, e) => RefreshCurrentDeviceMenuText();

            _trayIcon = new NotifyIcon
            {
                Icon = _iconDisconnected,
                ContextMenuStrip = menu,
                Visible = true,
                Text = "INZONE Audio Switcher"
            };
            _trayIcon.DoubleClick += (s, e) =>
            {
                var def = CoreAudio.GetDefaultPlaybackDevice();
                var headset = CoreAudio.FindActiveDevice(_config.headsetDeviceMatch);
                bool isOnHeadset = def != null && headset != null && string.Equals(def.Id, headset.Id, StringComparison.OrdinalIgnoreCase);
                SwitchAudio(!isOnHeadset, "雙擊切換");
            };
        }

        private static Icon CreateStatusIcon(Color bg, string letter)
        {
            using (var bmp = new Bitmap(64, 64))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                using (var brush = new SolidBrush(bg))
                {
                    g.FillEllipse(brush, 4, 4, 56, 56);
                }
                using (var pen = new Pen(Color.White, 4f))
                {
                    g.DrawEllipse(pen, 4, 4, 56, 56);
                }
                using (var font = new Font("Segoe UI", 30f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(letter, font, Brushes.White, new RectangleF(0, 2, 64, 64), sf);
                }
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    return (Icon)Icon.FromHandle(hIcon).Clone();
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private void InitializeStateFromExistingLog()
        {
            lock (_syncLock)
            {
                HeadsetSignal latest = HeadsetSignal.None;
                try
                {
                    if (File.Exists(_inzoneActionLogPath))
                    {
                        using (var fs = new FileStream(_inzoneActionLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var sr = new StreamReader(fs, Encoding.UTF8))
                        {
                            string line;
                            while ((line = sr.ReadLine()) != null)
                            {
                                var sig = ParseSignal(line);
                                if (sig != HeadsetSignal.None) latest = sig;
                            }
                            _lastFileOffset = fs.Position;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log("Init log read error: " + ex.Message);
                }

                bool dongleActive = CoreAudio.FindActiveDevice(_config.headsetDeviceMatch) != null;
                _donglePresent = dongleActive;

                if (!dongleActive)
                {
                    _headsetConnected = false;
                    Log("Initial state: Disconnected (USB dongle endpoint not active)");
                }
                else if (latest == HeadsetSignal.Connected)
                {
                    _headsetConnected = true;
                    Log("Initial state from ActionLog: Connected");
                }
                else if (latest == HeadsetSignal.Disconnected)
                {
                    _headsetConnected = false;
                    Log("Initial state from ActionLog: Disconnected");
                }
                else
                {
                    _headsetConnected = false;
                    Log("Initial state: Unknown (defaulting to Disconnected until signal arrives)");
                }

                // Sync audio endpoint on startup if auto-switch is enabled and state is known
                if (_autoSwitchEnabled && latest != HeadsetSignal.None)
                {
                    SyncAudioToState(_headsetConnected.Value, "啟動同步");
                }
                UpdateTrayVisuals();
            }
        }

        private void StartWatching()
        {
            try
            {
                string dir = Path.GetDirectoryName(_inzoneActionLogPath);
                string file = Path.GetFileName(_inzoneActionLogPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    _watcher = new FileSystemWatcher(dir, file)
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime | NotifyFilters.FileName,
                        EnableRaisingEvents = true
                    };
                    _watcher.Changed += (s, e) => ScheduleProcessLogUpdates();
                    _watcher.Created += (s, e) => ScheduleProcessLogUpdates();
                }
            }
            catch (Exception ex)
            {
                Log("FileSystemWatcher error (fallback to polling): " + ex.Message);
            }

            _pollTimer = new System.Windows.Forms.Timer
            {
                Interval = Math.Max(300, _config.pollIntervalMs)
            };
            _pollTimer.Tick += (s, e) =>
            {
                ProcessLogUpdates();
                CheckDonglePresence();
            };
            _pollTimer.Start();
        }

        private void ScheduleProcessLogUpdates()
        {
            try
            {
                if (_uiControl != null && _uiControl.IsHandleCreated && !_uiControl.IsDisposed)
                {
                    _uiControl.BeginInvoke((MethodInvoker)ProcessLogUpdates);
                }
            }
            catch { }
        }

        private void CheckDonglePresence()
        {
            try
            {
                bool activeNow = CoreAudio.FindActiveDevice(_config.headsetDeviceMatch) != null;
                if (_donglePresent && !activeNow)
                {
                    _donglePresent = false;
                    Log("USB dongle endpoint disappeared -> treating as Disconnected.");
                    OnSignalChanged(false, "接收器移除");
                }
                else if (!_donglePresent && activeNow)
                {
                    _donglePresent = true;
                    Log("USB dongle endpoint reappeared.");
                }
            }
            catch { }
        }

        private void ProcessLogUpdates()
        {
            lock (_syncLock)
            {
                try
                {
                    if (!File.Exists(_inzoneActionLogPath))
                    {
                        _lastFileOffset = 0;
                        return;
                    }

                    using (var fs = new FileStream(_inzoneActionLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        if (fs.Length < _lastFileOffset)
                        {
                            Log("ActionLog rotated/truncated (" + _lastFileOffset + " -> " + fs.Length + "), resetting offset.");
                            _lastFileOffset = 0;
                        }
                        if (fs.Length == _lastFileOffset) return;

                        fs.Seek(_lastFileOffset, SeekOrigin.Begin);
                        using (var sr = new StreamReader(fs, Encoding.UTF8))
                        {
                            string line;
                            HeadsetSignal latestSignal = HeadsetSignal.None;
                            string reason = "";
                            while ((line = sr.ReadLine()) != null)
                            {
                                string detail;
                                var sig = ParseSignal(line, out detail);
                                if (sig != HeadsetSignal.None)
                                {
                                    latestSignal = sig;
                                    reason = detail;
                                }
                            }
                            _lastFileOffset = fs.Position;

                            if (latestSignal == HeadsetSignal.Connected)
                            {
                                OnSignalChanged(true, reason);
                            }
                            else if (latestSignal == HeadsetSignal.Disconnected)
                            {
                                OnSignalChanged(false, reason);
                            }
                        }
                    }
                }
                catch (IOException)
                {
                    // Transient write contention; next poll will pick it up.
                }
                catch (Exception ex)
                {
                    Log("ProcessLogUpdates error: " + ex.Message);
                }
            }
        }

        private static HeadsetSignal ParseSignal(string line)
        {
            string unused;
            return ParseSignal(line, out unused);
        }

        private static HeadsetSignal ParseSignal(string line, out string detail)
        {
            detail = "";
            if (string.IsNullOrWhiteSpace(line)) return HeadsetSignal.None;

            string actionTypeName = "";
            var mName = RxActionTypeName.Match(line);
            if (mName.Success) actionTypeName = mName.Groups[1].Value;

            int actionTypeId = 0;
            var mId = RxActionTypeId.Match(line);
            if (mId.Success) int.TryParse(mId.Groups[1].Value, out actionTypeId);

            string modelName = "";
            var mModel = RxModelName.Match(line);
            if (mModel.Success) modelName = mModel.Groups[1].Value;

            // 1. Explicit ConnectDevice (23011)
            if (actionTypeId == 23011 || string.Equals(actionTypeName, "ConnectDevice", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(modelName) || modelName.IndexOf("INZONE", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    detail = "ConnectDevice (" + (string.IsNullOrEmpty(modelName) ? "INZONE" : modelName) + ")";
                    return HeadsetSignal.Connected;
                }
            }

            // 2. Explicit DisconnectDevice (23012)
            if (actionTypeId == 23012 || string.Equals(actionTypeName, "DisconnectDevice", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(modelName) || modelName.IndexOf("INZONE", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    detail = "DisconnectDevice";
                    return HeadsetSignal.Disconnected;
                }
            }

            // 3. DisplayedScreen transitions (fallback signal used by INZONE Hub UI)
            if (actionTypeId == 23001 || string.Equals(actionTypeName, "DisplayedScreen", StringComparison.OrdinalIgnoreCase))
            {
                var mScr = RxCurrentScreenId.Match(line);
                if (mScr.Success)
                {
                    string screen = mScr.Groups[1].Value;
                    if (string.Equals(screen, "HeadsetErrorMessageView", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(screen, "WelcomeToInzoneHubView", StringComparison.OrdinalIgnoreCase))
                    {
                        detail = "Screen:" + screen;
                        return HeadsetSignal.Disconnected;
                    }
                    if ((string.Equals(screen, "SoundQualitySettingsView", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(screen, "HeadsetSettingsView", StringComparison.OrdinalIgnoreCase)) &&
                        modelName.IndexOf("INZONE", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        detail = "Screen:" + screen;
                        return HeadsetSignal.Connected;
                    }
                }
            }

            // 4. Active MDR telemetry/setting while INZONE headset model is populated
            if ((actionTypeId == 23014 || actionTypeId == 23004 ||
                 string.Equals(actionTypeName, "MdrStatus", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(actionTypeName, "MdrSetting", StringComparison.OrdinalIgnoreCase)) &&
                modelName.IndexOf("INZONE", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                detail = actionTypeName + " (" + modelName + ")";
                return HeadsetSignal.Connected;
            }

            return HeadsetSignal.None;
        }

        private void OnSignalChanged(bool connected, string reason)
        {
            if (_headsetConnected.HasValue && _headsetConnected.Value == connected)
                return;

            _headsetConnected = connected;
            Log("State changed -> " + (connected ? "CONNECTED" : "DISCONNECTED") + " [" + reason + "]");

            if (_autoSwitchEnabled)
            {
                SyncAudioToState(connected, reason);
            }
            UpdateTrayVisuals();
        }

        private void SyncAudioToState(bool toHeadset, string reason)
        {
            var current = CoreAudio.GetDefaultPlaybackDevice();
            string targetPattern = toHeadset ? _config.headsetDeviceMatch : _config.fallbackDeviceMatch;
            var target = CoreAudio.FindActiveDevice(targetPattern);

            if (target == null)
            {
                Log("Target audio device not found/active: " + targetPattern);
                return;
            }

            if (current != null && string.Equals(current.Id, target.Id, StringComparison.OrdinalIgnoreCase))
            {
                Log("Already on target device: " + target.FriendlyName);
                return;
            }

            SwitchAudio(toHeadset, reason);
        }

        private void SwitchAudio(bool toHeadset, string reason)
        {
            string targetPattern = toHeadset ? _config.headsetDeviceMatch : _config.fallbackDeviceMatch;
            var target = CoreAudio.FindActiveDevice(targetPattern);
            if (target == null)
            {
                Log("Switch failed - device not found: " + targetPattern);
                ShowBalloon("切換失敗", "找不到啟用中的音訊裝置：" + targetPattern, ToolTipIcon.Warning);
                return;
            }

            bool ok = CoreAudio.SetDefaultPlaybackDevice(target.Id, _config.switchCommunicationsRole);
            Log((ok ? "Switched default audio -> " : "Failed switching -> ") + target.FriendlyName + " (" + reason + ")");
            if (ok)
            {
                ShowBalloon(
                    toHeadset ? ("已切換至 " + _config.GetHeadsetLabel()) : ("已切回 " + _config.GetFallbackLabel()),
                    target.FriendlyName,
                    ToolTipIcon.Info,
                    toHeadset);
            }
            UpdateTrayVisuals();
        }

        private void ShowBalloon(string title, string text, ToolTipIcon icon, bool isHeadset = false)
        {
            if (!_config.showNotifications) return;
            try
            {
                if (_toastForm == null || _toastForm.IsDisposed)
                {
                    _toastForm = new QuickToastForm();
                }
                Color accent = icon == ToolTipIcon.Warning
                    ? Color.FromArgb(245, 158, 11)
                    : (isHeadset
                        ? Color.FromArgb(34, 197, 94)
                        : Color.FromArgb(59, 130, 246));
                string badge = icon == ToolTipIcon.Warning
                    ? "!"
                    : (isHeadset ? "H" : "S");
                _toastForm.ShowToast(title, text, accent, badge, _config.notificationDurationMs);
            }
            catch { }
        }

        private void UpdateTrayVisuals()
        {
            if (_trayIcon == null) return;
            try
            {
                bool connected = _headsetConnected.HasValue && _headsetConnected.Value;
                string fallbackName = _config.GetFallbackLabel();
                string headsetName = _config.GetHeadsetLabel();
                string tip;
                if (!_autoSwitchEnabled)
                {
                    _trayIcon.Icon = _iconPaused;
                    _statusItem.Text = "狀態：已暫停 (" + (connected ? "耳機已連線" : "耳機未連線") + ")";
                    tip = "INZONE Switcher (已暫停)";
                }
                else if (connected)
                {
                    _trayIcon.Icon = _iconConnected;
                    _statusItem.Text = "狀態：" + headsetName + " 已連線";
                    tip = "INZONE Switcher - " + headsetName;
                }
                else
                {
                    _trayIcon.Icon = _iconDisconnected;
                    _statusItem.Text = "狀態：耳機未連線 (" + fallbackName + ")";
                    tip = "INZONE Switcher - " + fallbackName;
                }
                _trayIcon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
                RefreshCurrentDeviceMenuText();
            }
            catch { }
        }

        private void RefreshCurrentDeviceMenuText()
        {
            try
            {
                var def = CoreAudio.GetDefaultPlaybackDevice();
                _currentDeviceItem.Text = "目前輸出：" + (def != null ? def.FriendlyName : "(未知)");
            }
            catch { }
        }

        private void SetStartup(bool enable)
        {
            try
            {
                if (enable)
                {
                    string exePath = Process.GetCurrentProcess().MainModule.FileName;
                    Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                    dynamic shell = Activator.CreateInstance(shellType);
                    dynamic shortcut = shell.CreateShortcut(_startupShortcutPath);
                    shortcut.TargetPath = exePath;
                    shortcut.WorkingDirectory = _appDir;
                    shortcut.Description = "Auto-switch Windows audio based on Sony INZONE headset connection state";
                    shortcut.Save();
                    Log("Startup shortcut created: " + _startupShortcutPath);
                }
                else
                {
                    if (File.Exists(_startupShortcutPath))
                    {
                        File.Delete(_startupShortcutPath);
                        Log("Startup shortcut removed.");
                    }
                }
            }
            catch (Exception ex)
            {
                Log("SetStartup error: " + ex.Message);
            }
        }

        private void Log(string msg)
        {
            try
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " | " + msg + Environment.NewLine;
                if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 512 * 1024)
                {
                    File.WriteAllText(_logPath, "[Log rotated]" + Environment.NewLine, Encoding.UTF8);
                }
                File.AppendAllText(_logPath, line, Encoding.UTF8);
            }
            catch { }
        }

        private void ExitApp()
        {
            Log("Exiting INZONE Audio Switcher.");
            try { if (_pollTimer != null) _pollTimer.Stop(); } catch { }
            try { if (_watcher != null) _watcher.Dispose(); } catch { }
            try { if (_toastForm != null) _toastForm.Dispose(); } catch { }
            try { if (_uiControl != null) _uiControl.Dispose(); } catch { }
            try
            {
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                }
            }
            catch { }
            ExitThread();
        }
    }

    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiFlag);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        private static void EnableHighDpi()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4)))
                {
                    SetProcessDPIAware();
                }
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        [STAThread]
        private static void Main()
        {
            EnableHighDpi();
            bool createdNew;
            using (var mutex = new Mutex(true, @"Global\InzoneAudioSwitcher_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new SwitcherAppContext());
            }
        }
    }
}
