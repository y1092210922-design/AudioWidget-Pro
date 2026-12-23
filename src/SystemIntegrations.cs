using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace AudioWidgetPro
{
    public static class Win11Native
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("shell32.dll")]
        private static extern int SHQueryUserNotificationState(out int pquns);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int awareness);

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("kernel32.dll")]
        private static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        private static DateTime _lastValProcScanUtc = DateTime.MinValue;
        private static bool _lastValProcFound = false;

        public static void TrimWorkingSet()
        {
            try
            {
                GC.Collect(2, GCCollectionMode.Optimized);
                GC.WaitForPendingFinalizers();
                SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
            }
            catch { }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS { public int Left, Right, Top, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public uint GradientColor; // ABGR
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPOS
        {
            public IntPtr hwnd;
            public IntPtr hwndInsertAfter;
            public int x;
            public int y;
            public int cx;
            public int cy;
            public uint flags;
        }

        private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        public const int WM_WINDOWPOSCHANGING = 0x0046;
        public const int WM_MOUSEACTIVATE = 0x0021;
        public const int MA_NOACTIVATE = 3;

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int HTCAPTION = 2;

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
        private const int DWMWCP_ROUND = 2;
        private const int WCA_ACCENT_POLICY = 19;
        private const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

        public static void EnablePerMonitorDpi()
        {
            try { SetProcessDpiAwareness(2); }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        /// <summary>
        /// Win11 常驻型 Acrylic 磨砂玻璃（支持 0%~100% 全幅透度，失焦依然保持实时模糊！）
        /// 注意：Win11 要求 alpha >= 1 才会激活磨砂（0 会退化成黑块），因此 0% 对应 alpha=1 极清透纯磨砂。
        /// </summary>
        public static void ApplyWin11AcrylicGlass(IntPtr hwnd, bool darkMode, System.Windows.Media.Color tintColor)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                DwmExtendFrameIntoClientArea(hwnd, ref margins);

                int corner = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

                int dark = darkMode ? 1 : 0;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

                int noneBackdrop = 1; // DWMSBT_NONE，避免与常驻 Accent 冲突
                DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref noneBackdrop, sizeof(int));

                byte a = tintColor.A < 1 ? (byte)1 : tintColor.A;
                uint abgr = ((uint)a << 24) | ((uint)tintColor.B << 16) | ((uint)tintColor.G << 8) | (uint)tintColor.R;

                var accent = new AccentPolicy
                {
                    AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND,
                    AccentFlags = 2,
                    GradientColor = abgr,
                    AnimationId = 0
                };
                int size = Marshal.SizeOf(accent);
                IntPtr ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(accent, ptr, false);
                    var data = new WindowCompositionAttributeData
                    {
                        Attribute = WCA_ACCENT_POLICY,
                        Data = ptr,
                        SizeOfData = size
                    };
                    SetWindowCompositionAttribute(hwnd, ref data);
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }
            catch (Exception ex)
            {
                Logger.Write("应用 Win11 常驻 Acrylic 失败: " + ex.Message);
            }
        }

        public static void ApplyToolWindowStyle(IntPtr hwnd, bool noActivate)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                ex |= WS_EX_TOOLWINDOW;
                if (noActivate) ex |= WS_EX_NOACTIVATE;
                else ex &= ~WS_EX_NOACTIVATE;
                SetWindowLong(hwnd, GWL_EXSTYLE, ex);
            }
            catch { }
        }

        /// <summary>
        /// 将窗口精准压入桌面 Z-Order 最底层（位于桌面壁纸之上、一切常规窗口与全屏游戏之下）
        /// </summary>
        public static void SendToDesktopBottom(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            catch { }
        }

        public static void ClearTopmostFlag(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            catch { }
        }

        /// <summary>
        /// 在 WndProc 的 WM_WINDOWPOSCHANGING 中拦截层级改动：
        /// 1) 死锁 HWND_BOTTOM + SWP_NOACTIVATE，杜绝打开游戏/全屏应用或重布局时自动弹到最顶面；
        /// 2) 拦截 Win+D 显示桌面引发的 -32000 移出屏幕，保持稳稳贴在桌面上。
        /// </summary>
        public static bool EnforceDesktopBottomInWindowPosChanging(IntPtr lParam)
        {
            if (lParam == IntPtr.Zero) return false;
            try
            {
                WINDOWPOS pos = (WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(WINDOWPOS));
                if (pos.x <= -30000 || pos.y <= -30000)
                {
                    pos.flags |= SWP_NOMOVE | SWP_NOSIZE;
                }
                pos.hwndInsertAfter = HWND_BOTTOM;
                pos.flags &= ~SWP_NOZORDER;
                pos.flags |= SWP_NOACTIVATE;
                Marshal.StructureToPtr(pos, lParam, false);
                return true;
            }
            catch
            {
                return false;
            }
        }

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        private const byte VK_MEDIA_NEXT_TRACK = 0xB0;
        private const byte VK_MEDIA_PLAY_PAUSE = 0xB3;
        private const uint KEYEVENTF_KEYUP = 0x0002;

        public static void SendMediaPlayPause()
        {
            try
            {
                keybd_event(VK_MEDIA_PLAY_PAUSE, 0, 0, UIntPtr.Zero);
                keybd_event(VK_MEDIA_PLAY_PAUSE, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
            catch { }
        }

        public static void SendMediaNext()
        {
            try
            {
                keybd_event(VK_MEDIA_NEXT_TRACK, 0, 0, UIntPtr.Zero);
                keybd_event(VK_MEDIA_NEXT_TRACK, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
            catch { }
        }

        public static void BeginDragWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            ReleaseCapture();
            SendMessage(hwnd, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }

        public static bool IsFullscreenGameRunning()
        {
            try
            {
                int state;
                if (SHQueryUserNotificationState(out state) == 0)
                {
                    if (state == 2 || state == 3 || state == 4) return true;
                }
            }
            catch { }
            return false;
        }

        private static readonly HashSet<string> FpsGameProcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "VALORANT-Win64-Shipping",
            "cs2",
            "r5apex",
            "TslGame",
            "Overwatch"
        };

        public static bool IsValorantRunning()
        {
            try
            {
                // 优先微秒级零分配 Win32 窗口检测
                if (FindWindow("UnrealWindow", "VALORANT  ") != IntPtr.Zero)
                {
                    _lastValProcFound = true;
                    return true;
                }
                // 未发现前台/后台窗口时，最多每 8 秒做一次常见 FPS 进程兜底扫描
                DateTime now = DateTime.UtcNow;
                if ((now - _lastValProcScanUtc).TotalSeconds < 8.0)
                {
                    return _lastValProcFound;
                }
                _lastValProcScanUtc = now;
                bool found = false;
                var all = Process.GetProcesses();
                foreach (var p in all)
                {
                    try
                    {
                        if (!found && FpsGameProcs.Contains(p.ProcessName)) found = true;
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
                _lastValProcFound = found;
                return found;
            }
            catch { }
            return false;
        }

        // ============================================================
        // 壁纸鲜明多主色提取（Material You / Monet 风格 4 色盘）
        // ============================================================
        public static string ResolveWallpaperPath()
        {
            try
            {
                string wpPath = null;
                using (var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                {
                    if (key != null) wpPath = key.GetValue("WallPaper") as string;
                }
                if (!string.IsNullOrEmpty(wpPath) && File.Exists(wpPath)) return wpPath;

                string fallback = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"Microsoft\Windows\Themes\TranscodedWallpaper");
                if (File.Exists(fallback)) return fallback;
            }
            catch { }
            return null;
        }

        public static string GetWallpaperSignature()
        {
            string p = ResolveWallpaperPath();
            if (string.IsNullOrEmpty(p)) return "";
            try
            {
                var fi = new FileInfo(p);
                return p + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
            }
            catch { return p; }
        }

        public static List<System.Windows.Media.Color> ExtractWallpaperPalette()
        {
            // 克制高级宝石兜底色盘（鎏金香槟 / 祖母绿 / 冰川铂蓝 / 勃艮第红宝）
            var fallback = new List<System.Windows.Media.Color>
            {
                System.Windows.Media.Color.FromRgb(230, 199, 139), // 鎏金香槟
                System.Windows.Media.Color.FromRgb(94, 208, 168),  // 祖母绿
                System.Windows.Media.Color.FromRgb(123, 184, 238), // 冰川铂蓝
                System.Windows.Media.Color.FromRgb(224, 107, 130)  // 勃艮第红宝
            };

            string wpPath = ResolveWallpaperPath();
            if (string.IsNullOrEmpty(wpPath)) return fallback;

            try
            {
                // 24 个精细色相桶（每 15° 一桶），卡片所在右侧区域 1.8x 加权，按鲜明度高次加权避开灰泥浊色
                const int bins = 24;
                double[] weights = new double[bins];
                double[] hSin = new double[bins];
                double[] hCos = new double[bins];
                double[] sSum = new double[bins];
                double[] lSum = new double[bins];

                using (var fs = new FileStream(wpPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var img = Image.FromStream(fs, false, false))
                using (var small = new Bitmap(80, 45))
                using (var g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.DrawImage(img, 0, 0, 80, 45);
                    for (int x = 0; x < 80; x++)
                    {
                        double regionWeight = (x >= 44) ? 1.8 : 1.0; // 右侧卡片背景区加权
                        for (int y = 0; y < 45; y++)
                        {
                            var px = small.GetPixel(x, y);
                            double h, s, l;
                            RgbToHsl(px.R, px.G, px.B, out h, out s, out l);
                            // 严格剔除灰蒙蒙、死黑、惨白与泥浊像素
                            if (s < 0.24 || l < 0.14 || l > 0.85) continue;

                            int b = (int)(h / (360.0 / bins)) % bins;
                            double chromaScore = Math.Pow(s, 2.0) * Math.Sin(l * Math.PI);
                            double w = chromaScore * regionWeight;
                            weights[b] += w;
                            double rad = h * Math.PI / 180.0;
                            hSin[b] += Math.Sin(rad) * w;
                            hCos[b] += Math.Cos(rad) * w;
                            sSum[b] += s * w;
                            lSum[b] += l * w;
                        }
                    }
                }

                var candidates = new List<Tuple<double, double, double, double>>();
                for (int i = 0; i < bins; i++)
                {
                    if (weights[i] <= 0.08) continue;
                    double avgH = Math.Atan2(hSin[i], hCos[i]) * 180.0 / Math.PI;
                    if (avgH < 0) avgH += 360.0;
                    double avgS = sSum[i] / weights[i];
                    double avgL = lSum[i] / weights[i];
                    candidates.Add(Tuple.Create(weights[i], avgH, avgS, avgL));
                }
                candidates.Sort(delegate(Tuple<double, double, double, double> a, Tuple<double, double, double, double> b)
                {
                    return b.Item1.CompareTo(a.Item1);
                });

                var chosenHues = new List<double>();
                var result = new List<System.Windows.Media.Color>();
                foreach (var c in candidates)
                {
                    double hue = c.Item2;
                    bool tooClose = false;
                    foreach (double prev in chosenHues)
                    {
                        double diff = Math.Abs(hue - prev);
                        if (diff > 180.0) diff = 360.0 - diff;
                        if (diff < 42.0) { tooClose = true; break; }
                    }
                    if (tooClose) continue;

                    result.Add(ToAppleVividP3Color(hue, c.Item3, c.Item4));
                    chosenHues.Add(hue);
                    if (result.Count >= 4) break;
                }

                if (result.Count == 0) return fallback;

                // 若单色壁纸不足 4 色，按宝石级和声色轮补满 4 颗克制高级色
                double baseH = chosenHues[0];
                double[] shifts = new double[] { 95.0, -58.0, 175.0 };
                int si = 0;
                while (result.Count < 4 && si < shifts.Length)
                {
                    double nh = (baseH + shifts[si] + 360.0) % 360.0;
                    result.Add(ToAppleVividP3Color(nh, 0.54, 0.60));
                    si++;
                }
                return result;
            }
            catch (Exception ex)
            {
                Logger.Write("壁纸取色异常，回退默认色盘: " + ex.Message);
                return fallback;
            }
        }

        /// <summary>
        /// 提纯为克制高级宝石/金属色（饱和度收敛至 44%~62% 黄金区间，不灰蒙也不荧光塑料）
        /// </summary>
        private static System.Windows.Media.Color ToAppleVividP3Color(double hue, double rawS, double rawL)
        {
            double cleanS = Math.Max(0.44, Math.Min(0.62, rawS * 0.86));
            // 感知明度补偿：呈现温润金属/珠宝通透光感
            double targetL = 0.62;
            if (hue >= 28 && hue < 68) targetL = 0.68;          // 温润香槟金 / 琥珀
            else if (hue >= 68 && hue < 165) targetL = 0.58;    // 深邃祖母绿 / 孔雀石
            else if (hue >= 165 && hue < 245) targetL = 0.67;   // 冰川铂蓝
            else if (hue >= 245 && hue < 315) targetL = 0.68;   // 雾紫晶石
            else targetL = 0.64;                                // 勃艮第红宝

            double cleanL = targetL * 0.82 + Math.Max(0.50, Math.Min(0.70, rawL)) * 0.18;
            return HslToColor(hue, cleanS, cleanL);
        }

        /// <summary>
        /// 加载桌面壁纸并做 Apple Liquid Glass 光学饱和度提亮（对应 CSS saturate(165%)），
        /// 供 WPF GPU 高斯模糊底板按屏幕坐标 1:1 实时裁剪折射。
        /// </summary>
        public static BitmapImage LoadEnhancedWallpaperBitmap(int maxWidth)
        {
            string wpPath = ResolveWallpaperPath();
            if (string.IsNullOrEmpty(wpPath)) return null;
            try
            {
                using (var fs = new FileStream(wpPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var srcImg = Image.FromStream(fs, false, false))
                {
                    int targetW = Math.Min(maxWidth, srcImg.Width);
                    if (targetW < 320) targetW = Math.Max(1, srcImg.Width);
                    int targetH = Math.Max(1, (int)Math.Round((double)srcImg.Height * targetW / Math.Max(1, srcImg.Width)));

                    using (var bmp = new Bitmap(targetW, targetH, PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(bmp))
                    using (var ia = new ImageAttributes())
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                        // 克制微提 1.14x 饱和度 + 轻压环境亮度，还原真 Apple Liquid Glass 自然通透折射（杜绝油画壁纸过曝）
                        float s = 1.14f;
                        float sr = (1f - s) * 0.2126f;
                        float sg = (1f - s) * 0.7152f;
                        float sb = (1f - s) * 0.0722f;
                        float lum = 0.98f;
                        var cm = new ColorMatrix(new float[][]
                        {
                            new float[] { (sr + s) * lum, sr * lum,       sr * lum,       0, 0 },
                            new float[] { sg * lum,       (sg + s) * lum, sg * lum,       0, 0 },
                            new float[] { sb * lum,       sb * lum,       (sb + s) * lum, 0, 0 },
                            new float[] { 0,              0,              0,              1, 0 },
                            new float[] { 0.0f,           0.0f,           0.0f,           0, 1 }
                        });
                        ia.SetColorMatrix(cm);

                        g.DrawImage(srcImg,
                            new Rectangle(0, 0, targetW, targetH),
                            0, 0, srcImg.Width, srcImg.Height,
                            GraphicsUnit.Pixel, ia);

                        using (var ms = new MemoryStream())
                        {
                            bmp.Save(ms, ImageFormat.Png);
                            ms.Position = 0;
                            var bi = new BitmapImage();
                            bi.BeginInit();
                            bi.CacheOption = BitmapCacheOption.OnLoad;
                            bi.StreamSource = ms;
                            bi.EndInit();
                            bi.Freeze();
                            return bi;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Write("加载光学折射壁纸失败: " + ex.Message);
                return null;
            }
        }

        private static void RgbToHsl(byte rByte, byte gByte, byte bByte, out double h, out double s, out double l)
        {
            double r = rByte / 255.0, g = gByte / 255.0, b = bByte / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2.0;
            if (Math.Abs(max - min) < 1e-6)
            {
                h = 0; s = 0;
                return;
            }
            double d = max - min;
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6.0 : 0.0);
            else if (max == g) h = (b - r) / d + 2.0;
            else h = (r - g) / d + 4.0;
            h *= 60.0;
        }

        private static System.Windows.Media.Color HslToColor(double h, double s, double l)
        {
            double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = l - c / 2.0;
            double r1 = 0, g1 = 0, b1 = 0;
            if (h < 60) { r1 = c; g1 = x; }
            else if (h < 120) { r1 = x; g1 = c; }
            else if (h < 180) { g1 = c; b1 = x; }
            else if (h < 240) { g1 = x; b1 = c; }
            else if (h < 300) { r1 = x; b1 = c; }
            else { r1 = c; b1 = x; }
            return System.Windows.Media.Color.FromRgb(
                (byte)Math.Max(0, Math.Min(255, (int)Math.Round((r1 + m) * 255))),
                (byte)Math.Max(0, Math.Min(255, (int)Math.Round((g1 + m) * 255))),
                (byte)Math.Max(0, Math.Min(255, (int)Math.Round((b1 + m) * 255))));
        }
    }

    /// <summary>
    /// Windows 原生多源 SMTC 媒体控制器（列出全部声音源，支持按 SessionId 精准暂停/播放/切歌）
    /// </summary>
    public class SmtcBridge
    {
        private GlobalSystemMediaTransportControlsSessionManager _manager;
        private readonly Dictionary<string, byte[]> _thumbCache = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        private static Task<T> AwaitWinRt<T>(Windows.Foundation.IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            if (op == null)
            {
                tcs.TrySetResult(default(T));
                return tcs.Task;
            }
            op.Completed = delegate(Windows.Foundation.IAsyncOperation<T> info, Windows.Foundation.AsyncStatus status)
            {
                try
                {
                    if (status == Windows.Foundation.AsyncStatus.Completed)
                        tcs.TrySetResult(info.GetResults());
                    else
                        tcs.TrySetException(info.ErrorCode ?? new Exception("WinRT status: " + status));
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            };
            return tcs.Task;
        }

        private async Task<GlobalSystemMediaTransportControlsSessionManager> EnsureManagerAsync()
        {
            if (_manager != null) return _manager;
            try
            {
                _manager = await AwaitWinRt(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            }
            catch (Exception ex)
            {
                Logger.Write("SMTC 初始化失败: " + ex.Message);
            }
            return _manager;
        }

        public async Task<List<MediaInfo>> GetAllMediaSessionsAsync()
        {
            var list = new List<MediaInfo>();
            try
            {
                var mgr = await EnsureManagerAsync();
                if (mgr == null) return list;

                var rawSessions = new List<GlobalSystemMediaTransportControlsSession>();
                var sessions = mgr.GetSessions();
                if (sessions != null)
                {
                    foreach (var s in sessions)
                    {
                        if (s != null) rawSessions.Add(s);
                    }
                }
                var curSess = mgr.GetCurrentSession();
                if (curSess != null && rawSessions.Count == 0)
                {
                    rawSessions.Add(curSess);
                }
                if (rawSessions.Count == 0) return list;

                var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int idx = 0;
                foreach (var session in rawSessions)
                {
                    idx++;
                    try
                    {
                        string rawSid = session.SourceAppUserModelId ?? "";
                        string sid = string.IsNullOrEmpty(rawSid) ? ("smtc_anon_" + idx) : rawSid;
                        if (!seenIds.Add(sid)) continue;

                        var pb = session.GetPlaybackInfo();
                        bool isPlaying = pb != null && pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                        bool isPaused = pb != null && pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;

                        string title = "";
                        string artist = "";
                        byte[] thumbBytes = null;

                        try
                        {
                            var props = await AwaitWinRt(session.TryGetMediaPropertiesAsync());
                            if (props != null)
                            {
                                title = (props.Title ?? "").Trim();
                                artist = (props.Artist ?? "").Trim();

                                if (props.Thumbnail != null)
                                {
                                    string cacheKey = sid + "|" + title + "|" + artist;
                                    byte[] cachedBytes;
                                    if (_thumbCache.TryGetValue(cacheKey, out cachedBytes))
                                    {
                                        thumbBytes = cachedBytes;
                                    }
                                    else
                                    {
                                        try
                                        {
                                            using (var stream = await AwaitWinRt(props.Thumbnail.OpenReadAsync()))
                                            {
                                                if (stream != null && stream.Size > 0 && stream.Size < 2 * 1024 * 1024)
                                                {
                                                    using (var reader = new DataReader(stream.GetInputStreamAt(0)))
                                                    {
                                                        uint len = (uint)stream.Size;
                                                        await AwaitWinRt(reader.LoadAsync(len));
                                                        byte[] buf = new byte[len];
                                                        reader.ReadBytes(buf);
                                                        thumbBytes = buf;
                                                        if (_thumbCache.Count >= 10) _thumbCache.Clear();
                                                        _thumbCache[cacheKey] = buf;
                                                    }
                                                }
                                            }
                                        }
                                        catch { }
                                    }
                                }
                            }
                        }
                        catch { }

                        string friendly = FriendlySmtcApp(rawSid);
                        if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(artist))
                        {
                            // 若既没歌名又没在播放/暂停，才忽略；正在播放或暂停中的会话保留
                            if (!isPlaying && !isPaused) continue;
                            title = friendly;
                        }

                        var info = new MediaInfo
                        {
                            SessionId = sid,
                            HasSession = true,
                            Title = string.IsNullOrEmpty(title) ? artist : title,
                            Artist = artist,
                            SourceApp = friendly,
                            IsPlaying = isPlaying,
                            ThumbnailBytes = thumbBytes,
                            IsFallbackAudio = false
                        };

                        list.Add(info);
                    }
                    catch { }
                }

                // 正在播放的源靠前，保持同类顺序稳定
                list.Sort(delegate(MediaInfo a, MediaInfo b)
                {
                    if (a.IsPlaying != b.IsPlaying) return a.IsPlaying ? -1 : 1;
                    return string.Compare(a.SessionId, b.SessionId, StringComparison.OrdinalIgnoreCase);
                });
            }
            catch { }
            return list;
        }

        private GlobalSystemMediaTransportControlsSession FindSessionById(GlobalSystemMediaTransportControlsSessionManager mgr, string sessionId)
        {
            if (mgr == null) return null;
            try
            {
                var sessions = mgr.GetSessions();
                if (sessions != null)
                {
                    if (!string.IsNullOrEmpty(sessionId))
                    {
                        foreach (var s in sessions)
                        {
                            if (string.Equals(s.SourceAppUserModelId, sessionId, StringComparison.OrdinalIgnoreCase))
                                return s;
                        }
                    }
                    foreach (var s in sessions)
                    {
                        var pb = s.GetPlaybackInfo();
                        if (pb != null && pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                            return s;
                    }
                }
            }
            catch { }
            return mgr.GetCurrentSession();
        }

        public async Task TogglePlayPauseAsync(string sessionId)
        {
            try
            {
                var mgr = await EnsureManagerAsync();
                var session = FindSessionById(mgr, sessionId);
                if (session != null) await AwaitWinRt(session.TryTogglePlayPauseAsync());
            }
            catch { }
        }

        public async Task SkipNextAsync(string sessionId)
        {
            try
            {
                var mgr = await EnsureManagerAsync();
                var session = FindSessionById(mgr, sessionId);
                if (session != null) await AwaitWinRt(session.TrySkipNextAsync());
            }
            catch { }
        }

        public async Task SkipPreviousAsync(string sessionId)
        {
            try
            {
                var mgr = await EnsureManagerAsync();
                var session = FindSessionById(mgr, sessionId);
                if (session != null) await AwaitWinRt(session.TrySkipPreviousAsync());
            }
            catch { }
        }

        private static string FriendlySmtcApp(string aumid)
        {
            string s = (aumid ?? "").ToLowerInvariant();
            if (s.Contains("cloudmusic")) return "网易云音乐";
            if (s.Contains("qqmusic")) return "QQ音乐";
            if (s.Contains("douyin")) return "抖音";
            if (s.Contains("bilibili")) return "哔哩哔哩";
            if (s.Contains("msedge")) return "Edge · 媒体";
            if (s.Contains("chrome")) return "Chrome · 媒体";
            if (s.Contains("potplayer")) return "PotPlayer";
            if (s.Contains("spotify")) return "Spotify";
            return "媒体源";
        }
    }
}
