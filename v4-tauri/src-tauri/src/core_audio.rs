use serde::Serialize;
use std::collections::HashMap;
use std::ffi::c_void;

#[cfg(target_os = "windows")]
use windows::core::{Interface, GUID, HRESULT, PCWSTR};
#[cfg(target_os = "windows")]
use windows::Win32::Foundation::{CloseHandle, BOOL, HWND, LPARAM};
#[cfg(target_os = "windows")]
use windows::Win32::Media::Audio::Endpoints::{IAudioEndpointVolume, IAudioMeterInformation};
#[cfg(target_os = "windows")]
use windows::Win32::Media::Audio::{
    eCapture, eCommunications, eConsole, eMultimedia, eRender, AudioSessionStateActive,
    AudioSessionStateExpired, IAudioSessionControl2, IAudioSessionManager2, IMMDevice,
    IMMDeviceEnumerator, ISimpleAudioVolume, MMDeviceEnumerator, DEVICE_STATE_ACTIVE,
};
#[cfg(target_os = "windows")]
use windows::Win32::System::Com::{
    CoCreateInstance, CoInitializeEx, CoTaskMemFree, CLSCTX_ALL, COINIT_MULTITHREADED, STGM_READ,
};
#[cfg(target_os = "windows")]
use windows::Win32::System::Threading::{
    OpenProcess, QueryFullProcessImageNameW, PROCESS_NAME_WIN32, PROCESS_QUERY_LIMITED_INFORMATION,
};
#[cfg(target_os = "windows")]
use windows::Win32::UI::Shell::PropertiesSystem::PROPERTYKEY;
#[cfg(target_os = "windows")]
use windows::Win32::UI::WindowsAndMessaging::{
    EnumWindows, GetWindowTextW, GetWindowThreadProcessId, IsWindowVisible,
};

#[derive(Debug, Clone, Serialize)]
pub struct AudioDeviceInfo {
    pub id: String,
    pub friendly_name: String,
    pub short_name: String,
    pub sub_label: String,
    pub category: String, // headphone | speaker | laptop | bluetooth | other
    pub legacy_key: String,
}

#[derive(Debug, Clone, Serialize)]
pub struct AppSessionInfo {
    pub process_id: u32,
    pub process_name: String,
    pub display_name: String,
    pub window_title: String,
    pub volume_percent: i32,
    pub is_muted: bool,
    pub is_active: bool,
    pub peak_level: f32,
    pub category: String, // game | music | video | web | chat | tool
}

#[cfg(target_os = "windows")]
const PKEY_DEVICE_FRIENDLY_NAME: PROPERTYKEY = PROPERTYKEY {
    fmtid: GUID::from_u128(0xa45c254e_df1c_4efd_8020_67d146a850e0),
    pid: 14,
};

#[cfg(target_os = "windows")]
const CLSID_POLICY_CONFIG: GUID = GUID::from_u128(0x870af99c_171d_4f9e_af0d_e63df40c2bc9);
#[cfg(target_os = "windows")]
const IID_POLICY_CONFIG: GUID = GUID::from_u128(0xf8679f50_850a_41cf_9c72_430f290290c8);

#[cfg(target_os = "windows")]
#[repr(C)]
struct IPolicyConfigVtbl {
    query_interface: unsafe extern "system" fn(*mut c_void, *const GUID, *mut *mut c_void) -> HRESULT,
    add_ref: unsafe extern "system" fn(*mut c_void) -> u32,
    release: unsafe extern "system" fn(*mut c_void) -> u32,
    _slots: [*const c_void; 10], // slots 3..12
    set_default_endpoint: unsafe extern "system" fn(*mut c_void, *const u16, i32) -> HRESULT,
    _set_endpoint_visibility: unsafe extern "system" fn(*mut c_void, *const u16, i32) -> HRESULT,
}

#[cfg(target_os = "windows")]
pub fn ensure_com() {
    unsafe {
        let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
    }
}

#[cfg(target_os = "windows")]
fn get_enumerator() -> Option<IMMDeviceEnumerator> {
    ensure_com();
    unsafe { CoCreateInstance(&MMDeviceEnumerator, None, CLSCTX_ALL).ok() }
}

#[cfg(target_os = "windows")]
fn read_device_id(dev: &IMMDevice) -> String {
    unsafe {
        if let Ok(pwstr) = dev.GetId() {
            let s = pwstr.to_string().unwrap_or_default();
            CoTaskMemFree(Some(pwstr.0 as *const c_void));
            return s;
        }
    }
    String::new()
}

#[cfg(target_os = "windows")]
fn read_device_friendly_name(dev: &IMMDevice) -> String {
    unsafe {
        if let Ok(store) = dev.OpenPropertyStore(STGM_READ) {
            if let Ok(val) = store.GetValue(&PKEY_DEVICE_FRIENDLY_NAME) {
                let s = val.to_string();
                if !s.trim().is_empty() {
                    return s.trim().to_string();
                }
            }
        }
    }
    String::new()
}

pub fn is_virtual_audio_device(name: &str) -> bool {
    let n = name.to_lowercase();
    n.contains("fxsound")
        || n.contains("dfx audio")
        || n.contains("vb-audio")
        || n.contains("voicemeeter")
        || n.contains("cable input")
        || n.contains("steam streaming")
}

fn is_handsfree_device(name: &str) -> bool {
    let n = name.to_lowercase();
    n.contains("hands-free") || n.contains("headset ag") || n.contains("ag audio")
}

fn classify_device(friendly: &str) -> (String, String, String, String) {
    let n = friendly.to_lowercase();
    // 耳机类（头戴/USB/无线接收器）
    if n.contains("headphone")
        || n.contains("headset")
        || n.contains("耳机")
        || n.contains("xiberia")
        || n.contains("k03s")
        || n.contains("hyperx")
        || n.contains("logitech")
        || n.contains("razer")
        || n.contains("steelseries")
        || n.contains("corsair")
        || n.contains("sennheiser")
        || n.contains("sony")
        || n.contains("airpods")
        || n.contains("beats")
        || n.contains("bose")
    {
        let sub = extract_paren_model(friendly, "耳机");
        return ("耳机".into(), sub, "headphone".into(), "headphone".into());
    }
    // 蓝牙类
    if n.contains("bluetooth") || n.contains("蓝牙") || n.contains("oppo") || n.contains("enco") || n.contains("buds") {
        let sub = extract_paren_model(friendly, "蓝牙音频");
        let lk = if n.contains("oppo") { "oppo".into() } else { String::new() };
        return ("蓝牙".into(), sub, "bluetooth".into(), lk);
    }
    // 显示器 / HDMI / DP 外接音响
    if n.contains("nvidia high definition")
        || n.contains("amd high definition")
        || n.contains("intel(r) display")
        || n.contains("hdmi")
        || n.contains("displayport")
        || n.contains("g24")
        || n.contains("monitor")
    {
        let short_model = friendly
            .split('(')
            .next()
            .unwrap_or(friendly)
            .trim()
            .to_string();
        let sub = if !short_model.is_empty() && short_model.len() <= 18 {
            format!("{} 显示器", short_model)
        } else {
            "显示器音频".into()
        };
        return ("音响".into(), sub, "speaker".into(), "speaker".into());
    }
    // 笔记本自带 / 板载外放
    if n.contains("realtek")
        || n.contains("high definition audio")
        || n.contains("senary")
        || n.contains("conexant")
        || n.contains("intel smart sound")
        || n.contains("扬声器")
        || n.contains("speakers")
    {
        return ("外放".into(), "扬声器".into(), "laptop".into(), "laptop".into());
    }
    let short = friendly
        .split('(')
        .next()
        .unwrap_or(friendly)
        .trim()
        .chars()
        .take(8)
        .collect::<String>();
    let sub = extract_paren_model(friendly, "音频输出");
    (
        if short.is_empty() { "输出设备".into() } else { short },
        sub,
        "other".into(),
        String::new(),
    )
}

fn extract_paren_model(friendly: &str, fallback: &str) -> String {
    if let (Some(a), Some(b)) = (friendly.find('('), friendly.rfind(')')) {
        if b > a + 1 {
            let mut inner = friendly[a + 1..b].trim().to_string();
            if inner.starts_with("2- ") || inner.starts_with("3- ") {
                inner = inner[3..].trim().to_string();
            }
            if inner.chars().count() > 16 {
                inner = inner.chars().take(16).collect();
            }
            if !inner.is_empty() {
                return inner;
            }
        }
    }
    fallback.into()
}

pub fn list_real_render_devices() -> Vec<AudioDeviceInfo> {
    let mut out = Vec::new();
    #[cfg(target_os = "windows")]
    {
        let Some(en) = get_enumerator() else {
            return out;
        };
        unsafe {
            let Ok(coll) = en.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE) else {
                return out;
            };
            let count = coll.GetCount().unwrap_or(0);
            for i in 0..count {
                let Ok(dev) = coll.Item(i) else { continue };
                let id = read_device_id(&dev);
                let friendly = read_device_friendly_name(&dev);
                if id.is_empty() || friendly.is_empty() {
                    continue;
                }
                if is_virtual_audio_device(&friendly) || is_handsfree_device(&friendly) {
                    continue;
                }
                let (short_name, sub_label, category, legacy_key) = classify_device(&friendly);
                out.push(AudioDeviceInfo {
                    id,
                    friendly_name: friendly,
                    short_name,
                    sub_label,
                    category,
                    legacy_key,
                });
            }
        }
    }
    // 排序优先级：耳机 -> 音响 -> 外放 -> 蓝牙 -> 其他
    out.sort_by_key(|d| match d.category.as_str() {
        "headphone" => 0,
        "speaker" => 1,
        "laptop" => 2,
        "bluetooth" => 3,
        _ => 4,
    });
    // 如果同类短名重复（比如插了 2 副耳机），自动追加编号/型号区分
    let mut counts: HashMap<String, usize> = HashMap::new();
    for d in &out {
        *counts.entry(d.short_name.clone()).or_insert(0) += 1;
    }
    let mut seen: HashMap<String, usize> = HashMap::new();
    for d in &mut out {
        if *counts.get(&d.short_name).unwrap_or(&0) > 1 {
            let idx = seen.entry(d.short_name.clone()).or_insert(0);
            *idx += 1;
            d.short_name = format!("{} {}", d.short_name, *idx);
        }
    }
    out
}

pub fn find_fxsound_virtual_device_id() -> String {
    #[cfg(target_os = "windows")]
    {
        if let Some(en) = get_enumerator() {
            unsafe {
                if let Ok(coll) = en.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE) {
                    let count = coll.GetCount().unwrap_or(0);
                    for i in 0..count {
                        if let Ok(dev) = coll.Item(i) {
                            let name = read_device_friendly_name(&dev).to_lowercase();
                            if name.contains("fxsound") || name.contains("dfx audio") {
                                return read_device_id(&dev);
                            }
                        }
                    }
                }
            }
        }
    }
    String::new()
}

pub fn get_default_render_device_id() -> String {
    #[cfg(target_os = "windows")]
    {
        if let Some(en) = get_enumerator() {
            unsafe {
                if let Ok(dev) = en.GetDefaultAudioEndpoint(eRender, eMultimedia) {
                    return read_device_id(&dev);
                }
            }
        }
    }
    String::new()
}

pub fn set_default_render_all_roles(dev_id: &str) -> bool {
    if dev_id.is_empty() {
        return false;
    }
    #[cfg(target_os = "windows")]
    {
        ensure_com();
        let wid: Vec<u16> = dev_id.encode_utf16().chain(std::iter::once(0)).collect();
        unsafe {
            let unk: windows::core::Result<windows::core::IUnknown> =
                CoCreateInstance(&CLSID_POLICY_CONFIG, None, CLSCTX_ALL);
            if let Ok(unk) = unk {
                let mut raw: *mut c_void = std::ptr::null_mut();
                let hr = (unk.vtable().QueryInterface)(
                    unk.as_raw(),
                    &IID_POLICY_CONFIG,
                    &mut raw,
                );
                if hr.is_ok() && !raw.is_null() {
                    let vtbl = *(raw as *const *const IPolicyConfigVtbl);
                    let r0 = ((*vtbl).set_default_endpoint)(raw, wid.as_ptr(), 0);
                    let r1 = ((*vtbl).set_default_endpoint)(raw, wid.as_ptr(), 1);
                    let r2 = ((*vtbl).set_default_endpoint)(raw, wid.as_ptr(), 2);
                    ((*vtbl).release)(raw);
                    return r0.is_ok() || r1.is_ok() || r2.is_ok();
                }
            }
        }
    }
    false
}

pub fn set_device_unmuted_and_min_volume(dev_id: &str, min_percent: i32) {
    if dev_id.is_empty() {
        return;
    }
    #[cfg(target_os = "windows")]
    {
        let Some(en) = get_enumerator() else { return };
        let wid: Vec<u16> = dev_id.encode_utf16().chain(std::iter::once(0)).collect();
        unsafe {
            if let Ok(dev) = en.GetDevice(PCWSTR(wid.as_ptr())) {
                if let Ok(vol) = dev.Activate::<IAudioEndpointVolume>(CLSCTX_ALL, None) {
                    let _ = vol.SetMute(false, std::ptr::null());
                    if min_percent > 0 {
                        if let Ok(cur) = vol.GetMasterVolumeLevelScalar() {
                            let min_f = (min_percent as f32 / 100.0).clamp(0.0, 1.0);
                            if cur < min_f {
                                let _ = vol.SetMasterVolumeLevelScalar(min_f, std::ptr::null());
                            }
                        }
                    }
                }
            }
        }
    }
}

pub fn get_master_volume_and_mute() -> (i32, bool) {
    #[cfg(target_os = "windows")]
    {
        if let Some(en) = get_enumerator() {
            unsafe {
                if let Ok(dev) = en.GetDefaultAudioEndpoint(eRender, eMultimedia) {
                    if let Ok(vol) = dev.Activate::<IAudioEndpointVolume>(CLSCTX_ALL, None) {
                        let pct = vol
                            .GetMasterVolumeLevelScalar()
                            .map(|v| (v * 100.0).round() as i32)
                            .unwrap_or(50)
                            .clamp(0, 100);
                        let muted = vol.GetMute().map(|b| b.as_bool()).unwrap_or(false);
                        return (pct, muted);
                    }
                }
            }
        }
    }
    (50, false)
}

pub fn set_master_volume_percent(percent: i32) {
    #[cfg(target_os = "windows")]
    {
        let Some(en) = get_enumerator() else { return };
        let f = (percent.clamp(0, 100) as f32) / 100.0;
        unsafe {
            if let Ok(dev) = en.GetDefaultAudioEndpoint(eRender, eMultimedia) {
                if let Ok(vol) = dev.Activate::<IAudioEndpointVolume>(CLSCTX_ALL, None) {
                    let _ = vol.SetMasterVolumeLevelScalar(f, std::ptr::null());
                    if percent > 0 {
                        let _ = vol.SetMute(false, std::ptr::null());
                    }
                }
            }
        }
    }
}

pub fn set_master_muted(muted: bool) {
    #[cfg(target_os = "windows")]
    {
        let Some(en) = get_enumerator() else { return };
        unsafe {
            if let Ok(dev) = en.GetDefaultAudioEndpoint(eRender, eMultimedia) {
                if let Ok(vol) = dev.Activate::<IAudioEndpointVolume>(CLSCTX_ALL, None) {
                    let _ = vol.SetMute(muted, std::ptr::null());
                }
            }
        }
    }
}

pub fn get_mic_muted() -> bool {
    #[cfg(target_os = "windows")]
    {
        if let Some(en) = get_enumerator() {
            unsafe {
                let dev = en
                    .GetDefaultAudioEndpoint(eCapture, eCommunications)
                    .or_else(|_| en.GetDefaultAudioEndpoint(eCapture, eConsole));
                if let Ok(dev) = dev {
                    if let Ok(vol) = dev.Activate::<IAudioEndpointVolume>(CLSCTX_ALL, None) {
                        return vol.GetMute().map(|b| b.as_bool()).unwrap_or(false);
                    }
                }
            }
        }
    }
    false
}

pub fn set_mic_muted(muted: bool) -> bool {
    #[cfg(target_os = "windows")]
    {
        let Some(en) = get_enumerator() else {
            return false;
        };
        unsafe {
            let mut ok_any = false;
            if let Ok(coll) = en.EnumAudioEndpoints(eCapture, DEVICE_STATE_ACTIVE) {
                let count = coll.GetCount().unwrap_or(0);
                for i in 0..count {
                    if let Ok(dev) = coll.Item(i) {
                        if let Ok(vol) = dev.Activate::<IAudioEndpointVolume>(CLSCTX_ALL, None) {
                            if vol.SetMute(muted, std::ptr::null()).is_ok() {
                                ok_any = true;
                            }
                        }
                    }
                }
            }
            return ok_any;
        }
    }
    #[cfg(not(target_os = "windows"))]
    false
}

pub fn get_master_peak() -> f32 {
    #[cfg(target_os = "windows")]
    {
        if let Some(en) = get_enumerator() {
            unsafe {
                if let Ok(dev) = en.GetDefaultAudioEndpoint(eRender, eMultimedia) {
                    if let Ok(meter) = dev.Activate::<IAudioMeterInformation>(CLSCTX_ALL, None) {
                        if let Ok(pk) = meter.GetPeakValue() {
                            return pk.clamp(0.0, 1.0);
                        }
                    }
                }
            }
        }
    }
    0.0
}

#[cfg(target_os = "windows")]
fn query_proc_name_by_pid(pid: u32) -> String {
    if pid == 0 {
        return String::new();
    }
    unsafe {
        if let Ok(h) = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid) {
            let mut buf = vec![0u16; 320];
            let mut len = buf.len() as u32;
            let ok = QueryFullProcessImageNameW(
                h,
                PROCESS_NAME_WIN32,
                windows::core::PWSTR(buf.as_mut_ptr()),
                &mut len,
            )
            .is_ok();
            let _ = CloseHandle(h);
            if ok && len > 0 {
                let full = String::from_utf16_lossy(&buf[..len as usize]);
                if let Some(fname) = std::path::Path::new(&full).file_stem() {
                    return fname.to_string_lossy().to_string();
                }
            }
        }
    }
    String::new()
}

#[cfg(target_os = "windows")]
fn collect_visible_window_titles() -> HashMap<u32, String> {
    struct Ctx {
        map: HashMap<u32, String>,
    }
    unsafe extern "system" fn cb(hwnd: HWND, lp: LPARAM) -> BOOL {
        if IsWindowVisible(hwnd).as_bool() {
            let mut pid = 0u32;
            GetWindowThreadProcessId(hwnd, Some(&mut pid));
            if pid != 0 {
                let mut buf = [0u16; 256];
                let len = GetWindowTextW(hwnd, &mut buf);
                if len > 0 {
                    let title = String::from_utf16_lossy(&buf[..len as usize]).trim().to_string();
                    if !title.is_empty() {
                        let ctx = &mut *(lp.0 as *mut Ctx);
                        ctx.map.entry(pid).or_insert(title);
                    }
                }
            }
        }
        BOOL(1)
    }
    let mut ctx = Ctx {
        map: HashMap::new(),
    };
    unsafe {
        let _ = EnumWindows(Some(cb), LPARAM(&mut ctx as *mut Ctx as isize));
    }
    ctx.map
}

pub fn friendly_app_name(proc_name: &str, win_title: &str) -> String {
    let p = proc_name.to_lowercase();
    let wt = win_title.to_lowercase();
    if p.contains("cloudmusic") {
        return "网易云音乐".into();
    }
    if p.contains("qqmusic") {
        return "QQ音乐".into();
    }
    if p.contains("douyin") {
        return "抖音".into();
    }
    if p.contains("bilibili") {
        return "哔哩哔哩".into();
    }
    if p.contains("valorant") {
        return "无畏契约".into();
    }
    if p == "yuanshen" || p == "genshinimpact" {
        return "原神".into();
    }
    if p == "msedge" {
        if wt.contains("bilibili") || wt.contains("哔哩") {
            return "Edge · B站".into();
        }
        if wt.contains("youtube") {
            return "Edge · YouTube".into();
        }
        if wt.contains("抖音") {
            return "Edge · 抖音".into();
        }
        return "Microsoft Edge".into();
    }
    if p == "chrome" {
        if wt.contains("bilibili") || wt.contains("哔哩") {
            return "Chrome · B站".into();
        }
        return "Google Chrome".into();
    }
    if p == "firefox" {
        return "Firefox".into();
    }
    if p.contains("wechat") || p.contains("weixin") {
        return "微信".into();
    }
    if p == "qq" {
        return "QQ".into();
    }
    if p.contains("kook") {
        return "KOOK".into();
    }
    if p.contains("discord") {
        return "Discord".into();
    }
    if p.contains("potplayer") {
        return "PotPlayer".into();
    }
    if p.contains("spotify") {
        return "Spotify".into();
    }
    if p.contains("steam") {
        return "Steam".into();
    }
    if proc_name.is_empty() {
        "系统声音".into()
    } else {
        proc_name.to_string()
    }
}

pub fn classify_app_category(proc_name: &str, display_name: &str) -> String {
    let s = format!("{} {}", proc_name, display_name).to_lowercase();
    if s.contains("valorant")
        || s.contains("无畏契约")
        || s.contains("steam")
        || s.contains("cs2")
        || s.contains("genshin")
        || s.contains("yuanshen")
        || s.contains("原神")
        || s.contains("league")
        || s.contains("game")
    {
        return "game".into();
    }
    if s.contains("cloudmusic")
        || s.contains("网易云")
        || s.contains("qqmusic")
        || s.contains("spotify")
        || s.contains("kugou")
        || s.contains("音乐")
    {
        return "music".into();
    }
    if s.contains("douyin")
        || s.contains("抖音")
        || s.contains("bilibili")
        || s.contains("b站")
        || s.contains("哔哩")
        || s.contains("potplayer")
        || s.contains("vlc")
        || s.contains("mpv")
    {
        return "video".into();
    }
    if s.contains("msedge")
        || s.contains("chrome")
        || s.contains("firefox")
        || s.contains("brave")
        || s.contains("edge")
    {
        return "web".into();
    }
    if s.contains("wechat")
        || s.contains("weixin")
        || s.contains("微信")
        || s.contains("qq")
        || s.contains("kook")
        || s.contains("discord")
        || s.contains("feishu")
    {
        return "chat".into();
    }
    "tool".into()
}

pub fn get_app_audio_sessions() -> Vec<AppSessionInfo> {
    let mut by_key: HashMap<String, AppSessionInfo> = HashMap::new();
    #[cfg(target_os = "windows")]
    {
        let Some(en) = get_enumerator() else {
            return Vec::new();
        };
        let titles = collect_visible_window_titles();
        unsafe {
            let Ok(dev) = en.GetDefaultAudioEndpoint(eRender, eMultimedia) else {
                return Vec::new();
            };
            let Ok(mgr) = dev.Activate::<IAudioSessionManager2>(CLSCTX_ALL, None) else {
                return Vec::new();
            };
            let Ok(se) = mgr.GetSessionEnumerator() else {
                return Vec::new();
            };
            let count = se.GetCount().unwrap_or(0);
            for i in 0..count {
                let Ok(ctrl) = se.GetSession(i) else { continue };
                let state = ctrl.GetState().unwrap_or(AudioSessionStateExpired);
                if state == AudioSessionStateExpired {
                    continue;
                }
                let Ok(ctrl2) = ctrl.cast::<IAudioSessionControl2>() else {
                    continue;
                };
                if ctrl2.IsSystemSoundsSession() == HRESULT(0) {
                    continue;
                }
                let pid = ctrl2.GetProcessId().unwrap_or(0);
                if pid == 0 {
                    continue;
                }
                let proc_name = query_proc_name_by_pid(pid);
                if proc_name.is_empty() {
                    continue;
                }
                let lower = proc_name.to_lowercase();
                if lower.contains("fxsound")
                    || lower.contains("audiowidget")
                    || lower == "audiodg"
                {
                    continue;
                }

                let (vol_pct, muted) = if let Ok(sav) = ctrl.cast::<ISimpleAudioVolume>() {
                    let v = sav
                        .GetMasterVolume()
                        .map(|x| (x * 100.0).round() as i32)
                        .unwrap_or(100)
                        .clamp(0, 100);
                    let m = sav.GetMute().map(|b| b.as_bool()).unwrap_or(false);
                    (v, m)
                } else {
                    (100, false)
                };

                let peak = if let Ok(meter) = ctrl.cast::<IAudioMeterInformation>() {
                    meter.GetPeakValue().unwrap_or(0.0).clamp(0.0, 1.0)
                } else {
                    0.0
                };

                let win_title = titles.get(&pid).cloned().unwrap_or_default();
                let display_name = friendly_app_name(&proc_name, &win_title);
                let category = classify_app_category(&proc_name, &display_name);
                let is_active = state == AudioSessionStateActive;

                let entry = by_key.entry(lower).or_insert(AppSessionInfo {
                    process_id: pid,
                    process_name: proc_name.clone(),
                    display_name,
                    window_title: win_title,
                    volume_percent: vol_pct,
                    is_muted: muted,
                    is_active,
                    peak_level: peak,
                    category,
                });
                if peak > entry.peak_level {
                    entry.peak_level = peak;
                }
                if is_active {
                    entry.is_active = true;
                }
            }
        }
    }
    let mut list: Vec<AppSessionInfo> = by_key.into_values().collect();
    list.sort_by(|a, b| {
        b.is_active
            .cmp(&a.is_active)
            .then_with(|| {
                b.peak_level
                    .partial_cmp(&a.peak_level)
                    .unwrap_or(std::cmp::Ordering::Equal)
            })
            .then_with(|| a.display_name.cmp(&b.display_name))
    });
    list
}

pub fn set_app_volume(proc_name_or_pid: &str, pid_hint: u32, percent: Option<i32>, set_mute: Option<bool>) {
    #[cfg(target_os = "windows")]
    {
        let Some(en) = get_enumerator() else { return };
        let target_lower = proc_name_or_pid.to_lowercase();
        unsafe {
            let Ok(dev) = en.GetDefaultAudioEndpoint(eRender, eMultimedia) else {
                return;
            };
            let Ok(mgr) = dev.Activate::<IAudioSessionManager2>(CLSCTX_ALL, None) else {
                return;
            };
            let Ok(se) = mgr.GetSessionEnumerator() else {
                return;
            };
            let count = se.GetCount().unwrap_or(0);
            for i in 0..count {
                let Ok(ctrl) = se.GetSession(i) else { continue };
                let Ok(ctrl2) = ctrl.cast::<IAudioSessionControl2>() else {
                    continue;
                };
                let pid = ctrl2.GetProcessId().unwrap_or(0);
                let pname = query_proc_name_by_pid(pid).to_lowercase();
                let matched = (pid_hint != 0 && pid == pid_hint)
                    || (!target_lower.is_empty() && pname == target_lower);
                if !matched {
                    continue;
                }
                if let Ok(sav) = ctrl.cast::<ISimpleAudioVolume>() {
                    if let Some(p) = percent {
                        let f = (p.clamp(0, 100) as f32) / 100.0;
                        let _ = sav.SetMasterVolume(f, std::ptr::null());
                        if p > 0 && set_mute.is_none() {
                            let _ = sav.SetMute(false, std::ptr::null());
                        }
                    }
                    if let Some(m) = set_mute {
                        let _ = sav.SetMute(m, std::ptr::null());
                    }
                }
            }
        }
    }
}
