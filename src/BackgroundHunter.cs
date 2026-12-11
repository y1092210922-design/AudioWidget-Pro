using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace AudioWidgetPro
{
    public class BgProcessGroup
    {
        public string Key { get; set; }             // 小写无 .exe 规范进程键
        public string DisplayName { get; set; }     // 友好名称
        public string BadgeText { get; set; }       // 1 字矢量徽章
        public string ExePath { get; set; }         // 代表路径（提示用）
        public List<int> Pids { get; set; }
        public long MemoryBytes { get; set; }       // 合并物理内存（工作集字节）
        public bool EverHadWindow { get; set; }     // 是否曾开过窗口后关窗残留
        public bool RequiresAdmin { get; set; }     // 是否提权进程（普通权限无法结束）

        public BgProcessGroup()
        {
            Pids = new List<int>();
        }

        public int MemoryMb
        {
            get { return (int)Math.Max(1, Math.Round(MemoryBytes / (1024.0 * 1024.0))); }
        }
    }

    public class BgScanResult
    {
        public List<BgProcessGroup> Groups { get; set; }
        public int TotalProcessCount { get; set; }
        public long TotalMemoryBytes { get; set; }

        public BgScanResult()
        {
            Groups = new List<BgProcessGroup>();
        }

        public int TotalMemoryMb
        {
            get { return (int)Math.Round(TotalMemoryBytes / (1024.0 * 1024.0)); }
        }
    }

    public class BgKillResult
    {
        public int KilledGroups { get; set; }
        public int KilledProcesses { get; set; }
        public int SkippedAdmin { get; set; }
        public long FreedBytes { get; set; }

        public int FreedMb
        {
            get { return (int)Math.Round(FreedBytes / (1024.0 * 1024.0)); }
        }
    }

    /// <summary>
    /// 纯原生 Win32 后台残留扫描与手动清理引擎（零 WMI / 零 UIA / 永不自动背着用户杀进程）：
    /// 1) 完整识别前台可见窗口 + 任务栏最小化窗口(IsIconic) + UWP 子窗口(ApplicationFrameHost)；
    /// 2) 进程家族树(父/子孙) + 同应用安装目录连坐保护，绝不把开着窗口的软件子进程误当后台；
    /// 3) 仅展示“任务栏无窗、只能在任务管理器看到的第三方残留缓存”，纯手动点杀或一键全清；
    /// 4) 天然豁免系统核心、驱动、输入法、代理内核、发声软件、白名单与游戏联动伴侣。
    /// </summary>
    public class BackgroundHunter
    {
        private const uint TH32CS_SNAPPROCESS = 0x00000002;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint PROCESS_TERMINATE = 0x0001;
        private const int DWMWA_CLOAKED = 14;
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        private static readonly int SelfPid = Process.GetCurrentProcess().Id;
        private static readonly uint CurrentSessionId = GetCurrentSessionId();
        private static readonly string WindowsDirLower = (Environment.GetFolderPath(Environment.SpecialFolder.Windows) ?? @"C:\Windows").TrimEnd('\\').ToLowerInvariant() + "\\";
        private static readonly StringBuilder SharedPathBuf = new StringBuilder(520);
        private static readonly uint PmcStructSize = (uint)Marshal.SizeOf(typeof(PROCESS_MEMORY_COUNTERS_EX));

        // 向上追溯父进程时的“停靠根”（绝不把 explorer.exe 下所有启动的独立软件连坐）
        private static readonly HashSet<string> TreeStopRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "svchost", "services", "wininit", "winlogon", "userinit", "sihost", "taskhostw",
            "cmd", "powershell", "pwsh", "windowsterminal", "conhost", "openconsole", "runtimebroker", "dllhost"
        };

        // 不能作为“同目录连坐”的公共顶层目录
        private static readonly HashSet<string> SharedRootDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"c:\program files",
            @"c:\program files (x86)",
            @"c:\programdata",
            @"c:\windows",
            @"c:\windows\system32",
            @"c:\windows\syswow64",
            (Environment.GetFolderPath(Environment.SpecialFolder.Desktop) ?? "").TrimEnd('\\').ToLowerInvariant(),
            (Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) ?? "").TrimEnd('\\').ToLowerInvariant(),
            (Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) ?? "").TrimEnd('\\').ToLowerInvariant()
        };

        // 内置系统核心 / 驱动 / 输入法 / 安全 / 代理 / 游戏护栏（永不显示、永不误杀）
        private static readonly HashSet<string> BuiltInProtected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // 系统核心与桌面外壳
            "system", "idle", "registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost",
            "dwm", "explorer", "sihost", "taskhostw", "ctfmon", "fontdrvhost", "conhost", "runtimebroker",
            "shellexperiencehost", "startmenuexperiencehost", "searchhost", "searchapp", "searchindexer",
            "textinputhost", "applicationframehost", "systemsettings", "lockapp", "dllhost", "audiodg",
            "spoolsv", "wudfhost", "smartscreen", "securityhealthsystray", "securityhealthservice", "msmpeng",
            "nissrv", "dashost", "backgroundtaskhost", "wmiprvse", "trustedinstaller", "tiworker", "taskmgr",
            "perfmon", "mmc", "msiexec", "phoneexperiencehost", "widgetservice", "widgets", "crossdeviceresume",
            "msedgewebview2", "audiowidgetpro", "fxsound", "powershell", "pwsh", "cmd", "windowsterminal", "openconsole",
            // 显卡 / 声卡 / 外设 / 硬件驱动与主板服务
            "nvcontainer", "nvdisplay.container", "nvtelemetrycontainer", "nvidia web helper", "nvsphelper64",
            "nvbroadcast.container", "nvidia overlay", "nvidia share", "igfxem", "igfxhk", "igfxtray", "igcctray",
            "igcc", "radeonsoftware", "amdrsserv", "amdow", "rtkauduservice64", "ravcpl64", "ravbg64", "realtek",
            "nahimicservice", "lghub_agent", "lghub_updater", "lghub_system_tray", "logioptionsplus_agent",
            "razerappengine", "rzsynapse", "corsair.service", "icue", "steelseriesgg", "steelseriesengine",
            "armourycrate", "msi.centralserver", "lenovovantage", "omencommandcenter", "synaptics", "etdctrl",
            // 输入法（含微软、搜狗、微信输入法 WeType、百度、讯飞、小狼毫）
            "chsime", "sogoucloud", "sgtool", "sogouime", "qqpyconfig", "qqpyuser", "baiduime", "iflyime", "weaselserver",
            "wetype", "wetype_server", "wetype_update", "wetype_service", "wetype_renderer", "wetype_tip",
            // 常见安全软件
            "huorong", "usysdiag", "hipsdaemon", "hipstray", "360tray", "360sd", "zhudongfangyu",
            // 常见代理 / VPN 内核
            "clash", "clash-verge", "clash-meta", "mihomo", "clash.meta", "verge-mihomo", "flclash", "flclashcore",
            "v2ray", "v2rayn", "xray", "sing-box", "nekoray", "nekobox", "shadowsocks", "ssr", "tun2socks",
            "wireguard", "tailscaled", "tailscale-ipn", "zerotier-one", "openvpn", "wintun", "warp-svc", "cloudflare warp",
            // 常见网盘同步 / 桌面常驻效率工具
            "onedrive", "onedrive.sync.service", "onedrive.standaloneupdater", "everything", "utools",
            "snipaste", "pixpin", "ditto", "powertoys", "listary", "quicklook", "trafficmonitor",
            "translucenttb", "wallpaper32", "wallpaper64", "ui32",
            // FPS 游戏进程与反作弊
            "valorant", "valorant-win64-shipping", "riotclientservices", "riotclientux", "vgc", "vgtray",
            "cs2", "r5apex", "tslgame", "overwatch", "pubg", "steamservice", "easyanticheat", "beservice"
        };

        private static readonly string[] BuiltInProtectedPrefixes = new string[]
        {
            "wetype",
            "nvidia",
            "nvcontainer",
            "onedrive",
            "powertoys",
            "flclash",
            "clash",
            "mihomo",
            "v2ray",
            "sing-box",
            "lghub",
            "logioptions",
            "razer",
            "rtkaud",
            "sogou"
        };

        private static readonly Dictionary<string, string> FriendlyNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "msedge", "Microsoft Edge" },
            { "chrome", "Google Chrome" },
            { "firefox", "Firefox" },
            { "brave", "Brave 浏览器" },
            { "opera", "Opera 浏览器" },
            { "360chrome", "360 极速浏览器" },
            { "quark", "夸克浏览器" },
            { "wps", "WPS Office" },
            { "wpsoffice", "WPS Office" },
            { "wpscloudsvr", "WPS 云服务" },
            { "wpscenter", "WPS 驻留中心" },
            { "et", "WPS 表格" },
            { "wpp", "WPS 演示" },
            { "jianyingpro", "剪映专业版" },
            { "vedetector", "剪映驻留服务" },
            { "cloudmusic", "网易云音乐" },
            { "qqmusic", "QQ 音乐" },
            { "kugou", "酷狗音乐" },
            { "kwmusic", "酷我音乐" },
            { "spotify", "Spotify" },
            { "douyin", "抖音桌面端" },
            { "bilibili", "哔哩哔哩" },
            { "potplayermini64", "PotPlayer" },
            { "steam", "Steam" },
            { "steamwebhelper", "Steam 网页内核" },
            { "epicgameslauncher", "Epic Games" },
            { "epicwebhelper", "Epic 后台内核" },
            { "wegame", "WeGame" },
            { "tgp_daemon", "WeGame 守护" },
            { "rail", "WeGame 组件" },
            { "wechat", "微信" },
            { "weixin", "微信" },
            { "wechatappex", "微信小程序内核" },
            { "qq", "QQ" },
            { "tim", "TIM" },
            { "dingtalk", "钉钉" },
            { "feishu", "飞书" },
            { "lark", "Lark / 飞书" },
            { "discord", "Discord" },
            { "kook", "KOOK 语音" },
            { "oopz", "Oopz 语音" },
            { "baidunetdisk", "百度网盘" },
            { "baidunetdiskhost", "百度网盘后台" },
            { "aliyundrive", "阿里云盘" },
            { "thunder", "迅雷" },
            { "downloadsdkserver", "迅雷下载引擎" },
            { "creative cloud", "Adobe Creative Cloud" },
            { "ccxprocess", "Adobe CCX 驻留" },
            { "adobedesktopservice", "Adobe 桌面服务" },
            { "adobenotificationclient", "Adobe 通知后台" },
            { "photoshop", "Photoshop" },
            { "afterfx", "After Effects" },
            { "adobe premiere pro", "Premiere Pro" },
            { "code", "VS Code" },
            { "cursor", "Cursor" },
            { "notion", "Notion" },
            { "obsidian", "Obsidian" },
            { "obs64", "OBS Studio" },
            { "sunloginclient", "向日葵远程" },
            { "todesk", "ToDesk 远程" },
            { "uu", "UU 加速器" },
            { "leigod", "雷神加速器" }
        };

        private static readonly Dictionary<string, string> FamilyAlias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "steamwebhelper", "steam" },
            { "epicwebhelper", "epicgameslauncher" },
            { "baidunetdiskhost", "baidunetdisk" },
            { "baidunetdiskrender", "baidunetdisk" },
            { "wpscloudsvr", "wps" },
            { "wpscenter", "wps" },
            { "wpspdf", "wps" },
            { "wechatappex", "wechat" },
            { "wechatbrowser", "wechat" },
            { "qqexternal", "qq" },
            { "cloudmusic_reporter", "cloudmusic" },
            { "tgp_daemon", "wegame" },
            { "wegame_daemon", "wegame" }
        };

        private readonly HashSet<string> _everHadWindow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private struct RawProc
        {
            public int Pid;
            public int ParentPid;
            public string NormName;
            public string GroupKey;
        }

        private static bool IsBuiltInProtected(string normName)
        {
            if (string.IsNullOrEmpty(normName)) return true;
            if (BuiltInProtected.Contains(normName)) return true;
            for (int i = 0; i < BuiltInProtectedPrefixes.Length; i++)
            {
                if (normName.StartsWith(BuiltInProtectedPrefixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static string NormalizeProcName(string nameOrPath)
        {
            if (string.IsNullOrEmpty(nameOrPath)) return "";
            string s = nameOrPath.Trim();
            try
            {
                if (s.IndexOf('\\') >= 0 || s.IndexOf('/') >= 0)
                {
                    s = Path.GetFileNameWithoutExtension(s);
                }
            }
            catch { }
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 4);
            }
            return s.Trim().ToLowerInvariant();
        }

        public static string GetGroupKey(string normName)
        {
            if (string.IsNullOrEmpty(normName)) return "";
            string alias;
            if (FamilyAlias.TryGetValue(normName, out alias)) return alias;
            return normName;
        }

        public static string GetFriendlyName(string groupKey)
        {
            if (string.IsNullOrEmpty(groupKey)) return "未知进程";
            string fn;
            if (FriendlyNames.TryGetValue(groupKey, out fn)) return fn;
            if (groupKey.Length <= 2) return groupKey.ToUpperInvariant();
            return char.ToUpperInvariant(groupKey[0]) + groupKey.Substring(1);
        }

        public static string GetBadgeText(string displayName)
        {
            if (string.IsNullOrEmpty(displayName)) return "?";
            for (int i = 0; i < displayName.Length; i++)
            {
                char c = displayName[i];
                if (!char.IsWhiteSpace(c)) return char.ToUpperInvariant(c).ToString();
            }
            return "?";
        }

        /// <summary>
        /// 纯只读扫描：只抓“任务栏无窗口、非前台进程树、只能在任务管理器看到的后台残留缓存”，绝不自动杀进程。
        /// </summary>
        public BgScanResult ScanBackgroundResidues(AppConfig cfg, HashSet<string> activeAudioProcNames)
        {
            var result = new BgScanResult();
            var whitelist = BuildExemptSet(cfg, activeAudioProcNames);

            // 1) 一次 Toolhelp32 快照拿当前用户会话所有进程 + 建父子进程图
            var rawProcs = SnapshotCurrentSessionProcesses();
            var procByPid = new Dictionary<int, RawProc>(rawProcs.Count);
            var childrenByPid = new Dictionary<int, List<int>>(rawProcs.Count);
            for (int i = 0; i < rawProcs.Count; i++)
            {
                var rp = rawProcs[i];
                procByPid[rp.Pid] = rp;
                List<int> ch;
                if (!childrenByPid.TryGetValue(rp.ParentPid, out ch))
                {
                    ch = new List<int>(4);
                    childrenByPid[rp.ParentPid] = ch;
                }
                ch.Add(rp.Pid);
            }

            // 2) 枚举所有可见窗口 + 最小化在任务栏的窗口(IsIconic) + UWP 子窗口 PID
            var visibleWindowPids = GetForegroundAndTaskbarWindowPids(procByPid);

            // 3) 进程树连坐：把所有前台窗口进程的祖先（直到 explorer 等停靠根）与全部子孙 PID 标为「前台活跃」
            var activeForegroundPids = new HashSet<int>();
            var activeForegroundGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var activeAppDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var bfsQueue = new Queue<int>();
            foreach (int wp in visibleWindowPids)
            {
                // 向上追溯到所属软件根进程
                int cur = wp;
                int hop = 0;
                while (hop < 8)
                {
                    if (activeForegroundPids.Add(cur)) bfsQueue.Enqueue(cur);
                    RawProc curProc;
                    if (!procByPid.TryGetValue(cur, out curProc)) break;
                    int ppid = curProc.ParentPid;
                    RawProc parentProc;
                    if (ppid <= 4 || ppid == cur || !procByPid.TryGetValue(ppid, out parentProc)) break;
                    if (TreeStopRoots.Contains(parentProc.NormName)) break;
                    cur = ppid;
                    hop++;
                }
            }

            // 向下遍历整棵子孙树（如 Antigravity -> language_server / node / python / crashpad）
            while (bfsQueue.Count > 0)
            {
                int pid = bfsQueue.Dequeue();
                RawProc rp;
                if (procByPid.TryGetValue(pid, out rp))
                {
                    activeForegroundGroups.Add(rp.GroupKey);
                    _everHadWindow.Add(rp.GroupKey);
                }
                List<int> kids;
                if (childrenByPid.TryGetValue(pid, out kids))
                {
                    for (int k = 0; k < kids.Count; k++)
                    {
                        if (activeForegroundPids.Add(kids[k]))
                        {
                            bfsQueue.Enqueue(kids[k]);
                        }
                    }
                }
            }

            // 记录前台活跃进程的安装目录（用于同应用目录辅助进程连坐保护）
            foreach (int fpid in visibleWindowPids)
            {
                string fpath;
                long fmem;
                if (QueryProcessBasicInfo(fpid, out fpath, out fmem) && !string.IsNullOrEmpty(fpath))
                {
                    string dir = ExtractSafeAppDir(fpath);
                    if (!string.IsNullOrEmpty(dir)) activeAppDirs.Add(dir);
                }
            }

            // 4) 筛选真正“无窗口、脱离前台、只能在任务管理器看到的残留缓存”
            var grouped = new Dictionary<string, BgProcessGroup>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rawProcs.Count; i++)
            {
                var rp = rawProcs[i];
                if (rp.Pid == SelfPid) continue;
                if (activeForegroundPids.Contains(rp.Pid)) continue;
                if (activeForegroundGroups.Contains(rp.GroupKey)) continue;
                if (IsBuiltInProtected(rp.NormName) || IsBuiltInProtected(rp.GroupKey)) continue;
                if (whitelist.Contains(rp.NormName) || whitelist.Contains(rp.GroupKey)) continue;

                string exePath;
                long memBytes;
                if (!QueryProcessBasicInfo(rp.Pid, out exePath, out memBytes)) continue;

                if (!string.IsNullOrEmpty(exePath))
                {
                    string lowerPath = exePath.ToLowerInvariant();
                    if (lowerPath.StartsWith(WindowsDirLower)) continue;
                    if (lowerPath.IndexOf("\\windowsapps\\microsoft.", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (lowerPath.IndexOf("\\windows defender\\", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                    // 如果该进程位于某个正在前台运行软件的同一应用目录下，属于其配套组件，绝不误列
                    string dir = ExtractSafeAppDir(exePath);
                    if (!string.IsNullOrEmpty(dir) && IsUnderAnyActiveDir(dir, activeAppDirs))
                    {
                        continue;
                    }
                }

                BgProcessGroup g;
                if (!grouped.TryGetValue(rp.GroupKey, out g))
                {
                    string disp = GetFriendlyName(rp.GroupKey);
                    g = new BgProcessGroup
                    {
                        Key = rp.GroupKey,
                        DisplayName = disp,
                        BadgeText = GetBadgeText(disp),
                        ExePath = exePath ?? "",
                        EverHadWindow = _everHadWindow.Contains(rp.GroupKey),
                        RequiresAdmin = !CanTerminateProcess(rp.Pid)
                    };
                    grouped[rp.GroupKey] = g;
                }
                else
                {
                    if (string.IsNullOrEmpty(g.ExePath) && !string.IsNullOrEmpty(exePath)) g.ExePath = exePath;
                    if (!g.RequiresAdmin && !CanTerminateProcess(rp.Pid)) g.RequiresAdmin = true;
                }

                g.Pids.Add(rp.Pid);
                g.MemoryBytes += memBytes;
            }

            // 5) 过滤零碎小噪音（非刚关窗且总内存 < 12 MB 的极微弱小助手不打扰）
            var finalGroups = new List<BgProcessGroup>();
            foreach (var kv in grouped)
            {
                BgProcessGroup g = kv.Value;
                if (!g.EverHadWindow && g.MemoryBytes < 12L * 1024 * 1024) continue;
                finalGroups.Add(g);
            }

            // 排序：刚关窗残留优先，其次按占用内存从高到低
            finalGroups.Sort(delegate (BgProcessGroup a, BgProcessGroup b)
            {
                if (a.EverHadWindow != b.EverHadWindow) return a.EverHadWindow ? -1 : 1;
                return b.MemoryBytes.CompareTo(a.MemoryBytes);
            });

            result.Groups = finalGroups;
            for (int i = 0; i < finalGroups.Count; i++)
            {
                result.TotalProcessCount += finalGroups[i].Pids.Count;
                result.TotalMemoryBytes += finalGroups[i].MemoryBytes;
            }
            return result;
        }

        public BgKillResult KillGroup(BgProcessGroup g)
        {
            var r = new BgKillResult();
            if (g == null || g.Pids == null || g.Pids.Count == 0) return r;
            if (g.RequiresAdmin)
            {
                r.SkippedAdmin = 1;
                return r;
            }
            int cnt = KillPids(g.Pids);
            if (cnt > 0)
            {
                r.KilledGroups = 1;
                r.KilledProcesses = cnt;
                r.FreedBytes = g.MemoryBytes;
                Logger.Write("手动清理后台残留: " + g.DisplayName + " (" + cnt + " 进程, " + g.MemoryMb + " MB)");
            }
            return r;
        }

        public BgKillResult KillAllGroups(List<BgProcessGroup> groups)
        {
            var total = new BgKillResult();
            if (groups == null) return total;
            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                if (g.RequiresAdmin)
                {
                    total.SkippedAdmin++;
                    continue;
                }
                int cnt = KillPids(g.Pids);
                if (cnt > 0)
                {
                    total.KilledGroups++;
                    total.KilledProcesses += cnt;
                    total.FreedBytes += g.MemoryBytes;
                }
            }
            if (total.KilledGroups > 0)
            {
                Logger.Write("一键清理后台残留: " + total.KilledGroups + " 组 / " + total.KilledProcesses + " 进程, 释放约 " + total.FreedMb + " MB");
            }
            return total;
        }

        public static List<string> LaunchCompanions(List<GameCompanionApp> companions)
        {
            var launched = new List<string>();
            if (companions == null || companions.Count == 0) return launched;

            var runningNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var snap = SnapshotCurrentSessionProcesses();
                for (int i = 0; i < snap.Count; i++)
                {
                    runningNames.Add(snap[i].NormName);
                    runningNames.Add(snap[i].GroupKey);
                }
            }
            catch { }

            for (int i = 0; i < companions.Count; i++)
            {
                var app = companions[i];
                if (app == null || string.IsNullOrEmpty(app.ExePath)) continue;
                if (!File.Exists(app.ExePath))
                {
                    Logger.Write("游戏伴侣路径不存在，跳过: " + app.ExePath);
                    continue;
                }

                string procKey = NormalizeProcName(!string.IsNullOrEmpty(app.ProcessName) ? app.ProcessName : app.ExePath);
                if (!string.IsNullOrEmpty(procKey) && runningNames.Contains(procKey))
                {
                    Logger.Write("游戏伴侣已在运行，无需重复启动: " + (app.Name ?? procKey));
                    continue;
                }

                try
                {
                    string workDir = "";
                    try { workDir = Path.GetDirectoryName(app.ExePath) ?? ""; } catch { }
                    var psi = new ProcessStartInfo
                    {
                        FileName = app.ExePath,
                        WorkingDirectory = workDir,
                        UseShellExecute = true
                    };
                    Process.Start(psi);
                    string showName = !string.IsNullOrEmpty(app.Name) ? app.Name : Path.GetFileNameWithoutExtension(app.ExePath);
                    launched.Add(showName);
                    Logger.Write("游戏模式联动启动伴侣程序: " + showName + " (" + app.ExePath + ")");
                }
                catch (Exception ex)
                {
                    Logger.Write("联动启动伴侣失败(" + app.ExePath + "): " + ex.Message);
                }
            }
            return launched;
        }

        public static int CloseCompanions(List<GameCompanionApp> companions)
        {
            if (companions == null || companions.Count == 0) return 0;
            var targetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < companions.Count; i++)
            {
                var app = companions[i];
                if (app == null) continue;
                string k = NormalizeProcName(!string.IsNullOrEmpty(app.ProcessName) ? app.ProcessName : app.ExePath);
                if (!string.IsNullOrEmpty(k)) targetKeys.Add(k);
            }
            if (targetKeys.Count == 0) return 0;

            int closed = 0;
            try
            {
                var snap = SnapshotCurrentSessionProcesses();
                var pids = new List<int>();
                for (int i = 0; i < snap.Count; i++)
                {
                    if (snap[i].Pid == SelfPid) continue;
                    if (targetKeys.Contains(snap[i].NormName)) pids.Add(snap[i].Pid);
                }
                closed = KillPids(pids);
                if (closed > 0) Logger.Write("退出游戏已自动关闭伴侣进程数: " + closed);
            }
            catch { }
            return closed;
        }

        private static string ExtractSafeAppDir(string exePath)
        {
            try
            {
                string dir = Path.GetDirectoryName(exePath);
                if (string.IsNullOrEmpty(dir)) return "";
                dir = dir.TrimEnd('\\').ToLowerInvariant();
                if (dir.Length <= 3 || SharedRootDirs.Contains(dir)) return "";
                return dir;
            }
            catch { return ""; }
        }

        private static bool IsUnderAnyActiveDir(string dir, HashSet<string> activeDirs)
        {
            if (activeDirs.Count == 0) return false;
            if (activeDirs.Contains(dir)) return true;
            foreach (string ad in activeDirs)
            {
                if (dir.StartsWith(ad + "\\", StringComparison.OrdinalIgnoreCase) ||
                    ad.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static HashSet<string> BuildExemptSet(AppConfig cfg, HashSet<string> activeAudioProcNames)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (cfg != null && cfg.BgWhitelist != null)
            {
                for (int i = 0; i < cfg.BgWhitelist.Count; i++)
                {
                    string raw = NormalizeProcName(cfg.BgWhitelist[i]);
                    if (!string.IsNullOrEmpty(raw))
                    {
                        set.Add(raw);
                        set.Add(GetGroupKey(raw));
                    }
                }
            }

            if (cfg != null && cfg.GameModeCompanions != null)
            {
                for (int i = 0; i < cfg.GameModeCompanions.Count; i++)
                {
                    var app = cfg.GameModeCompanions[i];
                    if (app == null) continue;
                    string p1 = NormalizeProcName(app.ProcessName);
                    string p2 = NormalizeProcName(app.ExePath);
                    if (!string.IsNullOrEmpty(p1)) { set.Add(p1); set.Add(GetGroupKey(p1)); }
                    if (!string.IsNullOrEmpty(p2)) { set.Add(p2); set.Add(GetGroupKey(p2)); }
                }
            }

            if (activeAudioProcNames != null)
            {
                foreach (string ap in activeAudioProcNames)
                {
                    string n = NormalizeProcName(ap);
                    if (!string.IsNullOrEmpty(n))
                    {
                        set.Add(n);
                        set.Add(GetGroupKey(n));
                    }
                }
            }

            return set;
        }

        private static int KillPids(List<int> pids)
        {
            int killed = 0;
            if (pids == null) return 0;
            for (int i = 0; i < pids.Count; i++)
            {
                int pid = pids[i];
                if (pid <= 4 || pid == SelfPid) continue;
                IntPtr h = IntPtr.Zero;
                try
                {
                    h = OpenProcess(PROCESS_TERMINATE, false, (uint)pid);
                    if (h != IntPtr.Zero && TerminateProcess(h, 0)) killed++;
                }
                catch { }
                finally
                {
                    if (h != IntPtr.Zero) CloseHandle(h);
                }
            }
            return killed;
        }

        private static bool CanTerminateProcess(int pid)
        {
            if (pid <= 4 || pid == SelfPid) return false;
            IntPtr h = OpenProcess(PROCESS_TERMINATE, false, (uint)pid);
            if (h == IntPtr.Zero) return false;
            CloseHandle(h);
            return true;
        }

        private static bool QueryProcessBasicInfo(int pid, out string exePath, out long memoryBytes)
        {
            exePath = "";
            memoryBytes = 0;
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
            if (h == IntPtr.Zero) return false;
            try
            {
                SharedPathBuf.Length = 0;
                int cap = SharedPathBuf.Capacity;
                if (QueryFullProcessImageName(h, 0, SharedPathBuf, ref cap))
                {
                    exePath = SharedPathBuf.ToString();
                }

                PROCESS_MEMORY_COUNTERS_EX pmc = new PROCESS_MEMORY_COUNTERS_EX();
                pmc.cb = PmcStructSize;
                if (GetProcessMemoryInfo(h, out pmc, pmc.cb))
                {
                    long priv = (long)pmc.PrivateUsage.ToUInt64();
                    long ws = (long)pmc.WorkingSetSize.ToUInt64();
                    memoryBytes = (ws > 0) ? ws : priv;
                }
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                CloseHandle(h);
            }
        }

        private static List<RawProc> SnapshotCurrentSessionProcesses()
        {
            var list = new List<RawProc>(128);
            IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return list;
            try
            {
                var pe = new PROCESSENTRY32();
                pe.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32));
                if (Process32First(snap, ref pe))
                {
                    do
                    {
                        uint sessId;
                        if (!ProcessIdToSessionId(pe.th32ProcessID, out sessId)) continue;
                        if (sessId != CurrentSessionId) continue;

                        string norm = NormalizeProcName(pe.szExeFile);
                        if (string.IsNullOrEmpty(norm)) continue;
                        list.Add(new RawProc
                        {
                            Pid = (int)pe.th32ProcessID,
                            ParentPid = (int)pe.th32ParentProcessID,
                            NormName = norm,
                            GroupKey = GetGroupKey(norm)
                        });
                    }
                    while (Process32Next(snap, ref pe));
                }
            }
            catch { }
            finally
            {
                CloseHandle(snap);
            }
            return list;
        }

        private static HashSet<int> GetForegroundAndTaskbarWindowPids(Dictionary<int, RawProc> procByPid)
        {
            var pids = new HashSet<int>();
            EnumWindows(delegate (IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd)) return true;

                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if (pid <= 4) return true;

                // 关键修复：最小化到任务栏的窗口（IsIconic）一律属于活跃前台应用，绝不判成后台！
                bool iconic = IsIconic(hWnd);
                if (!iconic)
                {
                    int cloaked = 0;
                    if (DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0)
                    {
                        return true;
                    }

                    RECT rc;
                    if (!GetWindowRect(hWnd, out rc)) return true;
                    int w = rc.Right - rc.Left;
                    int h = rc.Bottom - rc.Top;
                    if (w < 32 || h < 32) return true;

                    int exStyle = GetWindowLong(hWnd, GWL_EXSTYLE);
                    int titleLen = GetWindowTextLength(hWnd);
                    if ((exStyle & WS_EX_TOOLWINDOW) != 0 && titleLen == 0) return true;
                }

                pids.Add((int)pid);

                // UWP 应用宿主窗口（ApplicationFrameHost）内部子窗口承载真正的进程 PID
                RawProc rp;
                if (procByPid.TryGetValue((int)pid, out rp) && rp.NormName == "applicationframehost")
                {
                    EnumChildWindows(hWnd, delegate (IntPtr child, IntPtr lp)
                    {
                        uint cpid;
                        GetWindowThreadProcessId(child, out cpid);
                        if (cpid > 4 && cpid != pid) pids.Add((int)cpid);
                        return true;
                    }, IntPtr.Zero);
                }

                return true;
            }, IntPtr.Zero);
            return pids;
        }

        private static uint GetCurrentSessionId()
        {
            uint sid;
            if (ProcessIdToSessionId((uint)SelfPid, out sid)) return sid;
            return 1;
        }

        // --- Win32 P/Invoke ---
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_MEMORY_COUNTERS_EX
        {
            public uint cb;
            public uint PageFaultCount;
            public UIntPtr PeakWorkingSetSize;
            public UIntPtr WorkingSetSize;
            public UIntPtr QuotaPeakPagedPoolUsage;
            public UIntPtr QuotaPagedPoolUsage;
            public UIntPtr QuotaPeakNonPagedPoolUsage;
            public UIntPtr QuotaNonPagedPoolUsage;
            public UIntPtr PagefileUsage;
            public UIntPtr PeakPagefileUsage;
            public UIntPtr PrivateUsage;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool Process32First(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool Process32Next(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ProcessIdToSessionId(uint dwProcessId, out uint pSessionId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool GetProcessMemoryInfo(IntPtr hProcess, out PROCESS_MEMORY_COUNTERS_EX ppsmemCounters, uint cb);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
    }
}
