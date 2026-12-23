using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace AudioWidgetPro
{
    public class AppConfig
    {
        public double X { get; set; }
        public double Y { get; set; }
        public bool HasPosition { get; set; }
        public string Skin { get; set; }           // 旧版兼容字段
        public string BaseTheme { get; set; }      // "dark" | "light"
        public string AccentMode { get; set; }     // "default"（纯晶无色/大师色盘） | "wallpaper"（壁纸高级色）
        public int WallpaperSwatchIndex { get; set; } // 0..3
        public int MasterSwatchIndex { get; set; }    // 0..4（0=纯晶白默认，1=鎏金香槟，2=祖母绿，3=勃艮第，4=冰川蓝）
        public bool HasV26ClearTheme { get; set; }    // 首次升级 v2.6 默认切纯晶无色标记
        public double BgOpacity { get; set; }      // 0.00 .. 1.00（底板浓度）
        public double BgBlur { get; set; }         // 0.00 .. 1.00（磨砂模糊度）
        public bool HasBgBlur { get; set; }        // 首次升级 v2.4 初始化标记
        public string DefaultMode { get; set; }    // 旧版兼容（"headphone" | "speaker" | "laptop"）
        public string CurrentMode { get; set; }
        public string DefaultDeviceId { get; set; } // 通用开机默认设备 ID（跨设备/跨电脑）
        public string CurrentDeviceId { get; set; } // 上次选中真实设备 ID
        public string GameModePreset { get; set; }     // 游戏模式绑定预设名（默认内置「瓦」，可在游戏面板自由切换）
        public string GameModeDeviceId { get; set; }   // 游戏模式指定输出设备 ID（空 = 自动识别耳机）
        public bool GameModeAutoUnmuteMic { get; set; } // 进游戏模式是否自动取消静音开麦
        public bool GameModeCleanBg { get; set; }      // 进游戏模式是否顺手清理后台残留
        public List<GameCompanionApp> GameModeCompanions { get; set; } // 通用游戏伴侣联动启动列表（默认空，零硬编码）
        public bool GameModeCloseCompanionsOnExit { get; set; } // 退游后是否自动关闭伴侣程序（默认 false 保持运行）
        public bool BgHunterEnabled { get; set; }      // 全自动定时猎手开关（默认开启）
        public int BgHunterGraceSeconds { get; set; }  // 关窗残留宽限秒数（30 / 60 / 180）
        public string BgEntryStyle { get; set; }       // "badge"（顶栏微图标角标，默认） | "bar"（按需浮现灵动条）
        public List<string> BgAlwaysKill { get; set; } // 必杀名单（小写无 .exe 进程名）
        public List<string> BgWhitelist { get; set; }  // 用户永久白名单（小写无 .exe 进程名）
        public bool HasV32BgDefaults { get; set; }     // v3.2 后台猎手默认配置初始化标记
        public bool AutoValorant { get; set; }
        public bool TopMost { get; set; }
        public bool IsMiniMode { get; set; }           // 方案 B：极致袖珍悬浮岛折叠状态记忆
        public bool EnableSpectrum { get; set; }
        public Dictionary<string, int> DeviceVolumes { get; set; }
        public Dictionary<string, string> DevicePresets { get; set; }

        public AppConfig()
        {
            HasPosition = false;
            Skin = "dark";
            BaseTheme = "dark";
            AccentMode = "default";
            WallpaperSwatchIndex = 0;
            MasterSwatchIndex = 0;
            HasV26ClearTheme = true;
            BgOpacity = 0.16;
            BgBlur = 0.68;
            HasBgBlur = true;
            DefaultMode = "speaker";
            CurrentMode = "speaker";
            GameModePreset = "\u74e6";
            GameModeDeviceId = "";
            GameModeAutoUnmuteMic = true;
            GameModeCleanBg = true;
            GameModeCompanions = new List<GameCompanionApp>();
            GameModeCloseCompanionsOnExit = false;
            BgHunterEnabled = true;
            BgHunterGraceSeconds = 30;
            BgEntryStyle = "badge";
            BgAlwaysKill = new List<string>();
            BgWhitelist = new List<string>();
            HasV32BgDefaults = true;
            AutoValorant = true;
            TopMost = false;
            IsMiniMode = false;
            EnableSpectrum = true;
            DeviceVolumes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            DeviceVolumes["headphone"] = 76;
            DeviceVolumes["speaker"] = 68;
            DeviceVolumes["laptop"] = 32;
            DeviceVolumes["oppo"] = 55;

            DevicePresets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            DevicePresets["headphone"] = "\u74e6"; // 瓦
            DevicePresets["speaker"] = "General";
            DevicePresets["laptop"] = "General";
            DevicePresets["oppo"] = "Music";
        }
    }

    public class GameCompanionApp
    {
        public string Name { get; set; }
        public string ExePath { get; set; }
        public string ProcessName { get; set; }
    }

    public class AudioDeviceInfo
    {
        public string Id { get; set; }
        public string FriendlyName { get; set; }
        public string ShortName { get; set; }
        public string SubLabel { get; set; }
        public string Category { get; set; }   // "headphone" | "speaker" | "laptop" | "bluetooth" | "other"
        public string LegacyKey { get; set; }  // 兼容旧配置键名（可为空）
    }

    public class AppSessionInfo
    {
        public int ProcessId { get; set; }
        public string ProcessName { get; set; }
        public string DisplayName { get; set; }
        public string WindowTitle { get; set; }
        public int VolumePercent { get; set; }
        public bool IsMuted { get; set; }
        public bool IsActive { get; set; }
        public float PeakLevel { get; set; }
    }

    public class MediaInfo
    {
        public string SessionId { get; set; }
        public bool HasSession { get; set; }
        public bool IsPlaying { get; set; }
        public string Title { get; set; }
        public string Artist { get; set; }
        public string SourceApp { get; set; }
        public byte[] ThumbnailBytes { get; set; }
        public bool IsFallbackAudio { get; set; }
        public int FallbackProcessId { get; set; }
        public string FallbackProcessName { get; set; }
        public bool IsMuted { get; set; }
    }

    public static class AppPaths
    {
        public static string DataDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioSwitch"); }
        }
        public static string ProConfigFile
        {
            get { return Path.Combine(DataDir, "widget-pro.json"); }
        }
        public static string LegacyConfigFile
        {
            get { return Path.Combine(DataDir, "config.json"); }
        }
        public static string LogFile
        {
            get { return Path.Combine(DataDir, "widget-pro.log"); }
        }
        public static string CrashFile
        {
            get { return Path.Combine(DataDir, "widget-pro-error.log"); }
        }
    }

    public static class ConfigStore
    {
        private static readonly object SyncLock = new object();

        public static AppConfig Load()
        {
            lock (SyncLock)
            {
                try
                {
                    if (File.Exists(AppPaths.ProConfigFile))
                    {
                        string json = File.ReadAllText(AppPaths.ProConfigFile, Encoding.UTF8);
                        var ser = new JavaScriptSerializer();
                        var cfg = ser.Deserialize<AppConfig>(json);
                        if (cfg != null)
                        {
                            EnsureDefaults(cfg);
                            return cfg;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Write("读取配置失败，使用默认值: " + ex.Message);
                }

                var def = new AppConfig();
                // 兼容读取旧版默认模式
                try
                {
                    if (File.Exists(AppPaths.LegacyConfigFile))
                    {
                        string legacyJson = File.ReadAllText(AppPaths.LegacyConfigFile, Encoding.UTF8);
                        var ser = new JavaScriptSerializer();
                        var dict = ser.Deserialize<Dictionary<string, object>>(legacyJson);
                        if (dict != null && dict.ContainsKey("DefaultMode"))
                        {
                            string dm = Convert.ToString(dict["DefaultMode"]);
                            def.DefaultMode = LegacyNameToKey(dm);
                        }
                    }
                }
                catch { }
                return def;
            }
        }

        private static void EnsureDefaults(AppConfig cfg)
        {
            if (string.IsNullOrEmpty(cfg.BaseTheme))
            {
                cfg.BaseTheme = (cfg.Skin == "light") ? "light" : "dark";
            }
            if (string.IsNullOrEmpty(cfg.AccentMode))
            {
                cfg.AccentMode = "default";
            }
            if (!cfg.HasV26ClearTheme)
            {
                // 首次升级 v2.6：切为苹果纯晶无色默认视觉（保留位置、音量、预设与透明度）
                cfg.AccentMode = "default";
                cfg.MasterSwatchIndex = 0;
                cfg.HasV26ClearTheme = true;
            }
            if (cfg.MasterSwatchIndex < 0 || cfg.MasterSwatchIndex > 4)
            {
                cfg.MasterSwatchIndex = 0;
            }
            if (cfg.WallpaperSwatchIndex < 0 || cfg.WallpaperSwatchIndex > 3)
            {
                cfg.WallpaperSwatchIndex = 0;
            }
            if (cfg.BgOpacity < 0.0 || cfg.BgOpacity > 1.0 || double.IsNaN(cfg.BgOpacity))
            {
                cfg.BgOpacity = 0.16;
            }
            if (!cfg.HasBgBlur)
            {
                // 首次升级到 v2.4：默认落到黄金「液态玻璃」质感（16% 浓度 + 68% 磨砂）
                cfg.BgOpacity = 0.16;
                cfg.BgBlur = 0.68;
                cfg.HasBgBlur = true;
            }
            if (cfg.BgBlur < 0.0 || cfg.BgBlur > 1.0 || double.IsNaN(cfg.BgBlur))
            {
                cfg.BgBlur = 0.68;
            }
            if (string.IsNullOrEmpty(cfg.DefaultMode)) cfg.DefaultMode = "speaker";
            if (string.IsNullOrEmpty(cfg.CurrentMode)) cfg.CurrentMode = cfg.DefaultMode;
            if (cfg.DeviceVolumes == null) cfg.DeviceVolumes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (!cfg.DeviceVolumes.ContainsKey("headphone")) cfg.DeviceVolumes["headphone"] = 76;
            if (!cfg.DeviceVolumes.ContainsKey("speaker")) cfg.DeviceVolumes["speaker"] = 68;
            if (!cfg.DeviceVolumes.ContainsKey("laptop")) cfg.DeviceVolumes["laptop"] = 32;
            if (!cfg.DeviceVolumes.ContainsKey("oppo")) cfg.DeviceVolumes["oppo"] = 55;

            if (cfg.DevicePresets == null) cfg.DevicePresets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!cfg.DevicePresets.ContainsKey("headphone")) cfg.DevicePresets["headphone"] = "\u74e6";
            if (!cfg.DevicePresets.ContainsKey("speaker")) cfg.DevicePresets["speaker"] = "General";
            if (!cfg.DevicePresets.ContainsKey("laptop")) cfg.DevicePresets["laptop"] = "General";
            if (!cfg.DevicePresets.ContainsKey("oppo")) cfg.DevicePresets["oppo"] = "Music";

            if (!cfg.HasV32BgDefaults)
            {
                cfg.BgHunterEnabled = true;
                cfg.BgHunterGraceSeconds = 30;
                cfg.BgEntryStyle = "badge";
                cfg.GameModeCleanBg = true;
                cfg.GameModeCloseCompanionsOnExit = false;
                cfg.HasV32BgDefaults = true;
            }
            if (cfg.BgHunterGraceSeconds != 30 && cfg.BgHunterGraceSeconds != 60 && cfg.BgHunterGraceSeconds != 180)
            {
                cfg.BgHunterGraceSeconds = 30;
            }
            if (cfg.BgEntryStyle != "badge" && cfg.BgEntryStyle != "bar")
            {
                cfg.BgEntryStyle = "badge";
            }
            if (cfg.BgAlwaysKill == null) cfg.BgAlwaysKill = new List<string>();
            if (cfg.BgWhitelist == null) cfg.BgWhitelist = new List<string>();
            if (cfg.GameModeCompanions == null) cfg.GameModeCompanions = new List<GameCompanionApp>();
        }

        public static void Save(AppConfig cfg)
        {
            lock (SyncLock)
            {
                try
                {
                    Directory.CreateDirectory(AppPaths.DataDir);
                    var ser = new JavaScriptSerializer();
                    string json = ser.Serialize(cfg);
                    File.WriteAllText(AppPaths.ProConfigFile, json, new UTF8Encoding(false));

                    // 同步写回旧版 config.json 便于其他工具兼容
                    var legacy = new Dictionary<string, object>();
                    legacy["CurrentMode"] = KeyToLegacyName(cfg.CurrentMode);
                    legacy["DefaultMode"] = KeyToLegacyName(cfg.DefaultMode);
                    legacy["UpdatedAt"] = DateTime.Now.ToString("s");
                    File.WriteAllText(AppPaths.LegacyConfigFile, ser.Serialize(legacy), new UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    Logger.Write("保存配置失败: " + ex.Message);
                }
            }
        }

        public static string LegacyNameToKey(string name)
        {
            if (name == null) return "speaker";
            if (name.IndexOf("耳机", StringComparison.Ordinal) >= 0) return "headphone";
            if (name.IndexOf("外放", StringComparison.Ordinal) >= 0) return "laptop";
            if (name.IndexOf("蓝牙", StringComparison.Ordinal) >= 0 || name.IndexOf("OPPO", StringComparison.OrdinalIgnoreCase) >= 0) return "oppo";
            return "speaker";
        }

        public static string KeyToLegacyName(string key)
        {
            if (key == "headphone") return "耳机模式";
            if (key == "laptop") return "外放模式";
            if (key == "oppo") return "OPPO蓝牙模式";
            return "音响模式";
        }

        public static string KeyToShortName(string key)
        {
            if (key == "headphone") return "耳机";
            if (key == "laptop") return "笔记本外放";
            if (key == "oppo") return "蓝牙耳机";
            return "音响";
        }
    }

    public static class Logger
    {
        private static readonly object LogLock = new object();

        public static void Write(string message)
        {
            lock (LogLock)
            {
                try
                {
                    Directory.CreateDirectory(AppPaths.DataDir);
                    string line = DateTime.Now.ToString("MM-dd HH:mm:ss") + "  " + message;
                    File.AppendAllText(AppPaths.LogFile, line + Environment.NewLine, Encoding.UTF8);

                    var fi = new FileInfo(AppPaths.LogFile);
                    if (fi.Exists && fi.Length > 120 * 1024)
                    {
                        string[] lines = File.ReadAllLines(AppPaths.LogFile, Encoding.UTF8);
                        if (lines.Length > 500)
                        {
                            var kept = new string[300];
                            Array.Copy(lines, lines.Length - 300, kept, 0, 300);
                            File.WriteAllLines(AppPaths.LogFile, kept, Encoding.UTF8);
                        }
                    }
                }
                catch { }
            }
        }

        public static void WriteCrash(Exception ex)
        {
            lock (LogLock)
            {
                try
                {
                    Directory.CreateDirectory(AppPaths.DataDir);
                    var sb = new StringBuilder();
                    sb.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                    sb.AppendLine("PID : " + Process.GetCurrentProcess().Id);
                    sb.AppendLine(ex != null ? ex.ToString() : "Unknown Exception");
                    sb.AppendLine(new string('=', 60));
                    File.AppendAllText(AppPaths.CrashFile, sb.ToString(), Encoding.UTF8);
                }
                catch { }
            }
        }
    }
}
