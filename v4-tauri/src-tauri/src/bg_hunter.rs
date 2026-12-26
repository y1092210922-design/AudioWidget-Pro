use crate::config::{log_line, GameCompanionApp};
use serde::Serialize;
use std::collections::{HashMap, HashSet, VecDeque};
use std::path::Path;

#[cfg(target_os = "windows")]
use windows::core::{w, PCWSTR, PWSTR};
#[cfg(target_os = "windows")]
use windows::Win32::Foundation::{CloseHandle, BOOL, HWND, LPARAM, RECT};
#[cfg(target_os = "windows")]
use windows::Win32::Graphics::Dwm::{DwmGetWindowAttribute, DWMWA_CLOAKED};
#[cfg(target_os = "windows")]
use windows::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, Process32FirstW, Process32NextW, PROCESSENTRY32W, TH32CS_SNAPPROCESS,
};
#[cfg(target_os = "windows")]
use windows::Win32::System::ProcessStatus::{K32GetProcessMemoryInfo, PROCESS_MEMORY_COUNTERS_EX};
#[cfg(target_os = "windows")]
use windows::Win32::System::RemoteDesktop::ProcessIdToSessionId;
#[cfg(target_os = "windows")]
use windows::Win32::System::Threading::{
    GetCurrentProcessId, OpenProcess, QueryFullProcessImageNameW,
    TerminateProcess, PROCESS_NAME_WIN32, PROCESS_QUERY_LIMITED_INFORMATION, PROCESS_TERMINATE,
};
#[cfg(target_os = "windows")]
use windows::Win32::UI::Shell::{SHQueryUserNotificationState, ShellExecuteW};
#[cfg(target_os = "windows")]
use windows::Win32::UI::WindowsAndMessaging::{
    EnumChildWindows, EnumWindows, FindWindowW, GetWindowLongW, GetWindowRect,
    GetWindowThreadProcessId, IsIconic, IsWindowVisible, GWL_EXSTYLE, SW_SHOWNORMAL,
    WS_EX_TOOLWINDOW,
};

#[derive(Debug, Clone, Serialize)]
pub struct BgProcessGroup {
    pub key: String,
    pub display_name: String,
    pub badge_text: String,
    pub exe_path: String,
    pub pids: Vec<u32>,
    pub memory_mb: i32,
    pub memory_bytes: u64,
    pub requires_admin: bool,
}

#[derive(Debug, Clone, Serialize, Default)]
pub struct BgScanResult {
    pub groups: Vec<BgProcessGroup>,
    pub total_process_count: usize,
    pub total_memory_mb: i32,
}

#[derive(Debug, Clone, Serialize, Default)]
pub struct BgKillResult {
    pub killed_groups: usize,
    pub killed_processes: usize,
    pub skipped_admin: usize,
    pub freed_mb: i32,
}

const TREE_STOP_ROOTS: &[&str] = &[
    "explorer",
    "svchost",
    "services",
    "wininit",
    "winlogon",
    "userinit",
    "sihost",
    "taskhostw",
    "cmd",
    "powershell",
    "pwsh",
    "windowsterminal",
    "conhost",
    "openconsole",
    "runtimebroker",
    "dllhost",
];

const BUILTIN_PROTECTED: &[&str] = &[
    "system", "idle", "registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass",
    "svchost", "dwm", "explorer", "sihost", "taskhostw", "ctfmon", "fontdrvhost", "conhost",
    "runtimebroker", "shellexperiencehost", "startmenuexperiencehost", "searchhost", "searchapp",
    "searchindexer", "textinputhost", "applicationframehost", "systemsettings", "lockapp",
    "dllhost", "audiodg", "spoolsv", "wudfhost", "smartscreen", "securityhealthsystray",
    "securityhealthservice", "msmpeng", "nissrv", "dashost", "backgroundtaskhost", "wmiprvse",
    "trustedinstaller", "tiworker", "taskmgr", "perfmon", "mmc", "msiexec", "phoneexperiencehost",
    "widgetservice", "widgets", "crossdeviceresume", "msedgewebview2", "audiowidgetpro",
    "audiowidget-pro-v4", "fxsound", "powershell", "pwsh", "cmd", "windowsterminal", "openconsole",
    "nvcontainer", "nvdisplay.container", "nvtelemetrycontainer", "nvidia web helper",
    "nvsphelper64", "nvbroadcast.container", "nvidia overlay", "nvidia share", "igfxem", "igfxhk",
    "igfxtray", "igcctray", "igcc", "radeonsoftware", "amdrsserv", "amdow", "rtkauduservice64",
    "ravcpl64", "ravbg64", "realtek", "nahimicservice", "lghub_agent", "lghub_updater",
    "lghub_system_tray", "logioptionsplus_agent", "razerappengine", "rzsynapse", "corsair.service",
    "icue", "steelseriesgg", "steelseriesengine", "armourycrate", "msi.centralserver",
    "lenovovantage", "omencommandcenter", "synaptics", "etdctrl", "chsime", "sogoucloud", "sgtool",
    "sogouime", "qqpyconfig", "qqpyuser", "baiduime", "iflyime", "weaselserver", "wetype",
    "wetype_server", "wetype_update", "wetype_service", "wetype_renderer", "wetype_tip", "huorong",
    "usysdiag", "hipsdaemon", "hipstray", "360tray", "360sd", "zhudongfangyu", "clash",
    "clash-verge", "clash-meta", "mihomo", "clash.meta", "verge-mihomo", "flclash", "flclashcore",
    "v2ray", "v2rayn", "xray", "sing-box", "nekoray", "nekobox", "shadowsocks", "ssr", "tun2socks",
    "wireguard", "tailscaled", "tailscale-ipn", "zerotier-one", "openvpn", "wintun", "warp-svc",
    "cloudflare warp", "onedrive", "onedrive.sync.service", "onedrive.standaloneupdater",
    "everything", "utools", "snipaste", "pixpin", "ditto", "powertoys", "listary", "quicklook",
    "trafficmonitor", "translucenttb", "wallpaper32", "wallpaper64", "ui32", "valorant",
    "valorant-win64-shipping", "riotclientservices", "riotclientux", "vgc", "vgtray", "cs2",
    "r5apex", "tslgame", "overwatch", "pubg", "steamservice", "easyanticheat", "beservice",
];

const BUILTIN_PROTECTED_PREFIXES: &[&str] = &[
    "wetype", "nvidia", "nvcontainer", "onedrive", "powertoys", "flclash", "clash", "mihomo",
    "v2ray", "sing-box", "lghub", "logioptions", "razer", "rtkaud", "sogou", "audiowidget",
];

const FPS_PROCS: &[&str] = &[
    "valorant-win64-shipping",
    "cs2",
    "r5apex",
    "tslgame",
    "overwatch",
];

fn is_protected(norm: &str) -> bool {
    if norm.is_empty() {
        return true;
    }
    if BUILTIN_PROTECTED.contains(&norm) {
        return true;
    }
    BUILTIN_PROTECTED_PREFIXES
        .iter()
        .any(|p| norm.starts_with(p))
}

fn map_family_alias(norm: &str) -> &str {
    match norm {
        "steamwebhelper" => "steam",
        "epicwebhelper" => "epicgameslauncher",
        "baidunetdiskhost" | "baidunetdiskrender" => "baidunetdisk",
        "wpscloudsvr" | "wpscenter" | "wpspdf" => "wps",
        "wechatappex" | "wechatbrowser" => "wechat",
        "qqexternal" => "qq",
        "cloudmusic_reporter" => "cloudmusic",
        "tgp_daemon" | "wegame_daemon" => "wegame",
        _ => norm,
    }
}

fn friendly_proc_name(key: &str) -> String {
    match key {
        "msedge" => "Microsoft Edge",
        "chrome" => "Google Chrome",
        "firefox" => "Firefox",
        "brave" => "Brave 浏览器",
        "quark" => "夸克浏览器",
        "wps" | "wpsoffice" => "WPS Office",
        "jianyingpro" => "剪映专业版",
        "cloudmusic" => "网易云音乐",
        "qqmusic" => "QQ 音乐",
        "kugou" => "酷狗音乐",
        "spotify" => "Spotify",
        "douyin" => "抖音桌面端",
        "bilibili" => "哔哩哔哩",
        "potplayermini64" => "PotPlayer",
        "steam" => "Steam",
        "epicgameslauncher" => "Epic Games",
        "wegame" => "WeGame",
        "wechat" | "weixin" => "微信",
        "qq" => "QQ",
        "dingtalk" => "钉钉",
        "feishu" | "lark" => "飞书",
        "discord" => "Discord",
        "kook" => "KOOK 语音",
        "baidunetdisk" => "百度网盘",
        "aliyundrive" => "阿里云盘",
        "thunder" => "迅雷",
        "code" => "VS Code",
        "cursor" => "Cursor",
        "obsidian" => "Obsidian",
        "obs64" => "OBS Studio",
        "uu" => "UU 加速器",
        "leigod" => "雷神加速器",
        _ => key,
    }
    .to_string()
}

pub fn is_fullscreen_game_running() -> bool {
    #[cfg(target_os = "windows")]
    unsafe {
        if let Ok(st) = SHQueryUserNotificationState() {
            // QUNS_BUSY(2), QUNS_RUNNING_D3D_FULL_SCREEN(3), QUNS_PRESENTATION_MODE(4)
            return st.0 == 2 || st.0 == 3 || st.0 == 4;
        }
    }
    false
}

pub fn is_fps_game_running() -> bool {
    #[cfg(target_os = "windows")]
    unsafe {
        if let Ok(h) = FindWindowW(w!("UnrealWindow"), w!("VALORANT  ")) {
            if !h.0.is_null() {
                return true;
            }
        }
        if let Ok(snap) = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) {
            let mut pe = PROCESSENTRY32W::default();
            pe.dwSize = std::mem::size_of::<PROCESSENTRY32W>() as u32;
            let mut found = false;
            if Process32FirstW(snap, &mut pe).is_ok() {
                loop {
                    let nul = pe
                        .szExeFile
                        .iter()
                        .position(|&c| c == 0)
                        .unwrap_or(pe.szExeFile.len());
                    let raw = String::from_utf16_lossy(&pe.szExeFile[..nul]);
                    let norm = raw
                        .trim_end_matches(".exe")
                        .trim_end_matches(".EXE")
                        .to_lowercase();
                    if FPS_PROCS.contains(&norm.as_str()) {
                        found = true;
                        break;
                    }
                    if Process32NextW(snap, &mut pe).is_err() {
                        break;
                    }
                }
            }
            let _ = CloseHandle(snap);
            return found;
        }
    }
    false
}

#[cfg(target_os = "windows")]
fn collect_visible_window_pids() -> HashSet<u32> {
    unsafe extern "system" fn child_cb(hwnd: HWND, lp: LPARAM) -> BOOL {
        let mut pid = 0u32;
        GetWindowThreadProcessId(hwnd, Some(&mut pid));
        if pid != 0 {
            let set = &mut *(lp.0 as *mut HashSet<u32>);
            set.insert(pid);
        }
        BOOL(1)
    }

    unsafe extern "system" fn top_cb(hwnd: HWND, lp: LPARAM) -> BOOL {
        if !IsWindowVisible(hwnd).as_bool() {
            return BOOL(1);
        }
        let ex = GetWindowLongW(hwnd, GWL_EXSTYLE);
        if (ex & (WS_EX_TOOLWINDOW.0 as i32)) != 0 {
            return BOOL(1);
        }
        let mut cloaked = 0i32;
        let _ = DwmGetWindowAttribute(
            hwnd,
            DWMWA_CLOAKED,
            &mut cloaked as *mut i32 as *mut _,
            std::mem::size_of::<i32>() as u32,
        );
        if cloaked != 0 {
            return BOOL(1);
        }

        let iconic = IsIconic(hwnd).as_bool();
        if !iconic {
            let mut r = RECT::default();
            if GetWindowRect(hwnd, &mut r).is_ok() {
                if (r.right - r.left) < 32 || (r.bottom - r.top) < 32 {
                    return BOOL(1);
                }
            }
        }
        let mut pid = 0u32;
        GetWindowThreadProcessId(hwnd, Some(&mut pid));
        if pid != 0 {
            let set = &mut *(lp.0 as *mut HashSet<u32>);
            set.insert(pid);
            let _ = EnumChildWindows(hwnd, Some(child_cb), lp);
        }
        BOOL(1)
    }

    let mut set = HashSet::new();
    unsafe {
        let _ = EnumWindows(Some(top_cb), LPARAM(&mut set as *mut HashSet<u32> as isize));
    }
    set
}

#[cfg(target_os = "windows")]
fn query_exe_path_and_mem(pid: u32) -> (String, u64, bool) {
    unsafe {
        let Ok(h) = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid) else {
            return (String::new(), 0, true);
        };
        let mut buf = vec![0u16; 400];
        let mut len = buf.len() as u32;
        let path = if QueryFullProcessImageNameW(
            h,
            PROCESS_NAME_WIN32,
            PWSTR(buf.as_mut_ptr()),
            &mut len,
        )
        .is_ok()
            && len > 0
        {
            String::from_utf16_lossy(&buf[..len as usize])
        } else {
            String::new()
        };

        let mut pmc = PROCESS_MEMORY_COUNTERS_EX::default();
        pmc.cb = std::mem::size_of::<PROCESS_MEMORY_COUNTERS_EX>() as u32;
        let mem = if K32GetProcessMemoryInfo(
            h,
            &mut pmc as *mut PROCESS_MEMORY_COUNTERS_EX as *mut _,
            pmc.cb,
        )
        .as_bool()
        {
            pmc.WorkingSetSize as u64
        } else {
            0
        };
        let _ = CloseHandle(h);

        // 检查普通权限是否可结束
        let req_admin = match OpenProcess(PROCESS_TERMINATE, false, pid) {
            Ok(th) => {
                let _ = CloseHandle(th);
                false
            }
            Err(_) => true,
        };
        (path, mem, req_admin)
    }
}

pub fn scan_background_residues(
    user_whitelist: &[String],
    active_audio_procs: &HashSet<String>,
    companions: &[GameCompanionApp],
) -> BgScanResult {
    let mut res = BgScanResult::default();
    #[cfg(target_os = "windows")]
    {
        let self_pid = unsafe { GetCurrentProcessId() };
        let mut cur_sess = 0u32;
        unsafe {
            let _ = ProcessIdToSessionId(self_pid, &mut cur_sess);
        }
        let win_dir = std::env::var("WINDIR")
            .unwrap_or_else(|_| r"C:\Windows".into())
            .trim_end_matches('\\')
            .to_lowercase()
            + "\\";

        let wl: HashSet<String> = user_whitelist
            .iter()
            .map(|s| s.trim().to_lowercase())
            .collect();
        let comp_procs: HashSet<String> = companions
            .iter()
            .map(|c| c.process_name.trim().to_lowercase())
            .collect();

        let visible_pids = collect_visible_window_pids();

        struct RawP {
            pid: u32,
            ppid: u32,
            norm: String,
            group_key: String,
        }
        let mut procs: HashMap<u32, RawP> = HashMap::new();
        let mut children: HashMap<u32, Vec<u32>> = HashMap::new();

        unsafe {
            let Ok(snap) = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) else {
                return res;
            };
            let mut pe = PROCESSENTRY32W::default();
            pe.dwSize = std::mem::size_of::<PROCESSENTRY32W>() as u32;
            if Process32FirstW(snap, &mut pe).is_ok() {
                loop {
                    let pid = pe.th32ProcessID;
                    let ppid = pe.th32ParentProcessID;
                    let nul = pe
                        .szExeFile
                        .iter()
                        .position(|&c| c == 0)
                        .unwrap_or(pe.szExeFile.len());
                    let raw = String::from_utf16_lossy(&pe.szExeFile[..nul]);
                    let norm = raw
                        .trim_end_matches(".exe")
                        .trim_end_matches(".EXE")
                        .to_lowercase();
                    let gkey = map_family_alias(&norm).to_string();
                    procs.insert(
                        pid,
                        RawP {
                            pid,
                            ppid,
                            norm,
                            group_key: gkey,
                        },
                    );
                    children.entry(ppid).or_default().push(pid);
                    if Process32NextW(snap, &mut pe).is_err() {
                        break;
                    }
                }
            }
            let _ = CloseHandle(snap);
        }

        // 进程树连坐保护：有窗口进程 -> 向上追溯非系统根祖先 + 向下 BFS 保护全部子孙进程
        let mut fg_pids: HashSet<u32> = HashSet::new();
        let mut fg_group_keys: HashSet<String> = HashSet::new();
        let mut fg_dirs: HashSet<String> = HashSet::new();

        let mut bfs: VecDeque<u32> = VecDeque::new();
        for &vpid in &visible_pids {
            if fg_pids.insert(vpid) {
                bfs.push_back(vpid);
            }
            // 向上追溯
            let mut cur = vpid;
            for _ in 0..8 {
                let Some(rp) = procs.get(&cur) else { break };
                let ppid = rp.ppid;
                let Some(parent) = procs.get(&ppid) else {
                    break;
                };
                if TREE_STOP_ROOTS.contains(&parent.norm.as_str()) {
                    break;
                }
                if fg_pids.insert(ppid) {
                    bfs.push_back(ppid);
                }
                cur = ppid;
            }
        }
        // 向下保护全部子孙
        while let Some(pid) = bfs.pop_front() {
            if let Some(rp) = procs.get(&pid) {
                fg_group_keys.insert(rp.group_key.clone());
                let (p, _, _) = query_exe_path_and_mem(pid);
                if let Some(dir) = Path::new(&p).parent() {
                    let dl = dir.to_string_lossy().trim_end_matches('\\').to_lowercase();
                    if !is_shared_root_dir(&dl) {
                        fg_dirs.insert(dl);
                    }
                }
            }
            if let Some(ch) = children.get(&pid) {
                for &cpid in ch {
                    if fg_pids.insert(cpid) {
                        bfs.push_back(cpid);
                    }
                }
            }
        }

        // 同时保护自身及所有子进程（如 WebView2 子进程）
        let mut self_tree = HashSet::new();
        let mut sq = VecDeque::new();
        self_tree.insert(self_pid);
        sq.push_back(self_pid);
        while let Some(p) = sq.pop_front() {
            if let Some(ch) = children.get(&p) {
                for &cp in ch {
                    if self_tree.insert(cp) {
                        sq.push_back(cp);
                    }
                }
            }
        }

        // 汇总真正的第三方无窗残留组
        let mut groups: HashMap<String, BgProcessGroup> = HashMap::new();
        for rp in procs.values() {
            if rp.pid <= 4 || self_tree.contains(&rp.pid) {
                continue;
            }
            let mut psess = 0u32;
            unsafe {
                if ProcessIdToSessionId(rp.pid, &mut psess).is_err() || psess != cur_sess {
                    continue;
                }
            }
            if fg_pids.contains(&rp.pid) || fg_group_keys.contains(&rp.group_key) {
                continue;
            }
            if is_protected(&rp.norm) || is_protected(&rp.group_key) {
                continue;
            }
            if wl.contains(&rp.norm) || wl.contains(&rp.group_key) {
                continue;
            }
            if comp_procs.contains(&rp.norm) || comp_procs.contains(&rp.group_key) {
                continue;
            }
            if active_audio_procs.contains(&rp.norm) || active_audio_procs.contains(&rp.group_key) {
                continue;
            }

            let (exe_path, mem, req_admin) = query_exe_path_and_mem(rp.pid);
            let path_lower = exe_path.to_lowercase();
            if path_lower.starts_with(&win_dir) {
                continue;
            }
            if let Some(dir) = Path::new(&exe_path).parent() {
                let dl = dir.to_string_lossy().trim_end_matches('\\').to_lowercase();
                if fg_dirs.contains(&dl) {
                    continue;
                }
            }

            let disp = friendly_proc_name(&rp.group_key);
            let badge = disp
                .chars()
                .next()
                .map(|c| c.to_uppercase().to_string())
                .unwrap_or_else(|| "?".into());

            let ent = groups
                .entry(rp.group_key.clone())
                .or_insert_with(|| BgProcessGroup {
                    key: rp.group_key.clone(),
                    display_name: disp,
                    badge_text: badge,
                    exe_path: exe_path.clone(),
                    pids: Vec::new(),
                    memory_mb: 1,
                    memory_bytes: 0,
                    requires_admin: false,
                });
            ent.pids.push(rp.pid);
            ent.memory_bytes += mem;
            if req_admin {
                ent.requires_admin = true;
            }
            if ent.exe_path.is_empty() && !exe_path.is_empty() {
                ent.exe_path = exe_path;
            }
        }

        let mut list: Vec<BgProcessGroup> = groups
            .into_values()
            .filter(|g| g.memory_bytes >= 3 * 1024 * 1024) // 过滤不足 3MB 的极小系统辅助
            .map(|mut g| {
                g.memory_mb = ((g.memory_bytes as f64) / (1024.0 * 1024.0))
                    .round()
                    .max(1.0) as i32;
                g
            })
            .collect();
        list.sort_by(|a, b| b.memory_bytes.cmp(&a.memory_bytes));

        let total_procs: usize = list.iter().map(|g| g.pids.len()).sum();
        let total_bytes: u64 = list.iter().map(|g| g.memory_bytes).sum();
        res.groups = list;
        res.total_process_count = total_procs;
        res.total_memory_mb = ((total_bytes as f64) / (1024.0 * 1024.0)).round() as i32;
    }
    res
}

fn is_shared_root_dir(dl: &str) -> bool {
    dl.is_empty()
        || dl == r"c:\program files"
        || dl == r"c:\program files (x86)"
        || dl == r"c:\programdata"
        || dl == r"c:\windows"
        || dl == r"c:\windows\system32"
        || dl == r"c:\windows\syswow64"
}

pub fn kill_group(group: &BgProcessGroup) -> BgKillResult {
    let mut r = BgKillResult::default();
    #[cfg(target_os = "windows")]
    unsafe {
        for &pid in &group.pids {
            match OpenProcess(PROCESS_TERMINATE, false, pid) {
                Ok(h) => {
                    if TerminateProcess(h, 0).is_ok() {
                        r.killed_processes += 1;
                    }
                    let _ = CloseHandle(h);
                }
                Err(_) => {
                    r.skipped_admin += 1;
                }
            }
        }
    }
    if r.killed_processes > 0 {
        r.killed_groups = 1;
        r.freed_mb = group.memory_mb;
    }
    r
}

pub fn kill_all_groups(groups: &[BgProcessGroup]) -> BgKillResult {
    let mut total = BgKillResult::default();
    for g in groups {
        let sub = kill_group(g);
        total.killed_groups += sub.killed_groups;
        total.killed_processes += sub.killed_processes;
        total.skipped_admin += sub.skipped_admin;
        total.freed_mb += sub.freed_mb;
    }
    total
}

pub fn launch_companions(companions: &[GameCompanionApp]) -> Vec<String> {
    let mut launched = Vec::new();
    #[cfg(target_os = "windows")]
    {
        let running = get_running_proc_names();
        for c in companions {
            let pnorm = c.process_name.trim().to_lowercase();
            if !pnorm.is_empty() && running.contains(&pnorm) {
                continue;
            }
            if c.exe_path.trim().is_empty() || !Path::new(&c.exe_path).exists() {
                continue;
            }
            let wpath: Vec<u16> = c.exe_path.encode_utf16().chain(std::iter::once(0)).collect();
            unsafe {
                let rc = ShellExecuteW(
                    HWND::default(),
                    w!("open"),
                    PCWSTR(wpath.as_ptr()),
                    PCWSTR::null(),
                    PCWSTR::null(),
                    SW_SHOWNORMAL,
                );
                if (rc.0 as isize) > 32 {
                    launched.push(c.name.clone());
                    log_line(&format!("游戏模式自动拉起伴侣程序 -> {}", c.name));
                }
            }
        }
    }
    launched
}

pub fn close_companions(companions: &[GameCompanionApp]) {
    #[cfg(target_os = "windows")]
    unsafe {
        let targets: HashSet<String> = companions
            .iter()
            .map(|c| c.process_name.trim().to_lowercase())
            .filter(|s| !s.is_empty())
            .collect();
        if targets.is_empty() {
            return;
        }
        if let Ok(snap) = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) {
            let mut pe = PROCESSENTRY32W::default();
            pe.dwSize = std::mem::size_of::<PROCESSENTRY32W>() as u32;
            if Process32FirstW(snap, &mut pe).is_ok() {
                loop {
                    let nul = pe
                        .szExeFile
                        .iter()
                        .position(|&c| c == 0)
                        .unwrap_or(pe.szExeFile.len());
                    let raw = String::from_utf16_lossy(&pe.szExeFile[..nul]);
                    let norm = raw
                        .trim_end_matches(".exe")
                        .trim_end_matches(".EXE")
                        .to_lowercase();
                    if targets.contains(&norm) {
                        if let Ok(h) = OpenProcess(PROCESS_TERMINATE, false, pe.th32ProcessID) {
                            let _ = TerminateProcess(h, 0);
                            let _ = CloseHandle(h);
                        }
                    }
                    if Process32NextW(snap, &mut pe).is_err() {
                        break;
                    }
                }
            }
            let _ = CloseHandle(snap);
        }
    }
}

#[cfg(target_os = "windows")]
fn get_running_proc_names() -> HashSet<String> {
    let mut set = HashSet::new();
    unsafe {
        if let Ok(snap) = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) {
            let mut pe = PROCESSENTRY32W::default();
            pe.dwSize = std::mem::size_of::<PROCESSENTRY32W>() as u32;
            if Process32FirstW(snap, &mut pe).is_ok() {
                loop {
                    let nul = pe
                        .szExeFile
                        .iter()
                        .position(|&c| c == 0)
                        .unwrap_or(pe.szExeFile.len());
                    let raw = String::from_utf16_lossy(&pe.szExeFile[..nul]);
                    let norm = raw
                        .trim_end_matches(".exe")
                        .trim_end_matches(".EXE")
                        .to_lowercase();
                    set.insert(norm);
                    if Process32NextW(snap, &mut pe).is_err() {
                        break;
                    }
                }
            }
            let _ = CloseHandle(snap);
        }
    }
    set
}
