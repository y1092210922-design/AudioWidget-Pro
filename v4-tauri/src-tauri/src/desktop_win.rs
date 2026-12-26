use base64::Engine;
use image::imageops::FilterType;
use image::{GenericImageView, ImageFormat};
use serde::Serialize;
use std::io::Cursor;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, AtomicI32, Ordering};
use std::time::{Duration, UNIX_EPOCH};

#[cfg(target_os = "windows")]
use windows::core::{PCWSTR, PWSTR};
#[cfg(target_os = "windows")]
use windows::Win32::Foundation::{HWND, LPARAM, LRESULT, POINT, RECT, WPARAM};
#[cfg(target_os = "windows")]
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_CURRENT_USER, KEY_READ, REG_VALUE_TYPE,
};
#[cfg(target_os = "windows")]
use windows::Win32::System::Threading::{GetCurrentProcess, SetProcessWorkingSetSize};
#[cfg(target_os = "windows")]
use windows::Win32::UI::Controls::Dialogs::{
    GetOpenFileNameW, OFN_FILEMUSTEXIST, OFN_NOCHANGEDIR, OFN_PATHMUSTEXIST, OPENFILENAMEW,
};
#[cfg(target_os = "windows")]
use windows::Win32::UI::Shell::{DefSubclassProc, SetWindowSubclass};
#[cfg(target_os = "windows")]
use windows::Win32::UI::WindowsAndMessaging::{
    GetCursorPos, GetSystemMetrics, GetWindowLongW, GetWindowRect, IsWindow, SetWindowLongW,
    SetWindowPos, GWL_EXSTYLE, HWND_BOTTOM, HWND_NOTOPMOST, HWND_TOPMOST, MA_NOACTIVATE,
    SM_CXSCREEN, SM_CYSCREEN, SWP_NOACTIVATE, SWP_NOMOVE, SWP_NOSIZE, SWP_NOZORDER, WINDOWPOS,
    WM_DISPLAYCHANGE, WM_MOUSEACTIVATE, WM_POWERBROADCAST, WM_WINDOWPOSCHANGING, WS_EX_NOACTIVATE,
    WS_EX_TOOLWINDOW, WS_EX_TRANSPARENT,
};

static PIN_TO_DESKTOP: AtomicBool = AtomicBool::new(true);
static ALLOW_TEXT_INPUT: AtomicBool = AtomicBool::new(false);
static WAKE_HEAL_PENDING: AtomicBool = AtomicBool::new(false);
static HIT_LEFT: AtomicI32 = AtomicI32::new(18);
static HIT_TOP: AtomicI32 = AtomicI32::new(18);
static HIT_RIGHT: AtomicI32 = AtomicI32::new(310);
static HIT_BOTTOM: AtomicI32 = AtomicI32::new(430);
static SCALE_X1000: AtomicI32 = AtomicI32::new(1000);
const SUBCLASS_ID: usize = 0x4157_5634;

#[derive(Serialize, Clone)]
pub struct WallpaperPayload {
    pub data_url: String,
    pub screen_w: f64,
    pub screen_h: f64,
    pub img_w: u32,
    pub img_h: u32,
    pub win_x: f64,
    pub win_y: f64,
    pub palette: Vec<String>,
    pub signature: String,
}

#[derive(Serialize, Clone)]
pub struct PickedAppInfo {
    pub name: String,
    pub exe_path: String,
    pub process_name: String,
}

pub fn take_wake_heal_flag() -> bool {
    WAKE_HEAL_PENDING.swap(false, Ordering::AcqRel)
}

#[cfg(target_os = "windows")]
unsafe extern "system" fn desktop_subclass_proc(
    hwnd: HWND,
    u_msg: u32,
    w_param: WPARAM,
    l_param: LPARAM,
    _uid_subclass: usize,
    _dw_ref_data: usize,
) -> LRESULT {
    if u_msg == WM_POWERBROADCAST || u_msg == WM_DISPLAYCHANGE {
        WAKE_HEAL_PENDING.store(true, Ordering::Release);
        if PIN_TO_DESKTOP.load(Ordering::Relaxed) {
            let _ = SetWindowPos(
                hwnd,
                HWND_BOTTOM,
                0,
                0,
                0,
                0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE,
            );
        }
    }

    if PIN_TO_DESKTOP.load(Ordering::Relaxed) {
        if u_msg == WM_WINDOWPOSCHANGING {
            let wp = l_param.0 as *mut WINDOWPOS;
            if !wp.is_null() {
                if (*wp).x <= -30000 || (*wp).y <= -30000 {
                    (*wp).flags |= SWP_NOMOVE | SWP_NOSIZE;
                }
                (*wp).hwndInsertAfter = HWND_BOTTOM;
                (*wp).flags &= !SWP_NOZORDER;
                (*wp).flags |= SWP_NOACTIVATE;
            }
        } else if u_msg == WM_MOUSEACTIVATE && !ALLOW_TEXT_INPUT.load(Ordering::Relaxed) {
            return LRESULT(MA_NOACTIVATE as isize);
        }
    }
    DefSubclassProc(hwnd, u_msg, w_param, l_param)
}

#[cfg(target_os = "windows")]
pub fn install_desktop_pin(hwnd_raw: isize, pin: bool) {
    PIN_TO_DESKTOP.store(pin, Ordering::Relaxed);
    let hwnd = HWND(hwnd_raw as *mut std::ffi::c_void);
    unsafe {
        let mut ex = GetWindowLongW(hwnd, GWL_EXSTYLE);
        ex |= WS_EX_TOOLWINDOW.0 as i32;
        if pin {
            ex |= WS_EX_NOACTIVATE.0 as i32;
        } else {
            ex &= !(WS_EX_NOACTIVATE.0 as i32);
        }
        SetWindowLongW(hwnd, GWL_EXSTYLE, ex);
        let _ = SetWindowSubclass(hwnd, Some(desktop_subclass_proc), SUBCLASS_ID, 0);
        let z = if pin { HWND_BOTTOM } else { HWND_TOPMOST };
        let _ = SetWindowPos(
            hwnd,
            z,
            0,
            0,
            0,
            0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE,
        );
    }
}

#[cfg(target_os = "windows")]
pub fn set_pin_to_desktop(hwnd_raw: isize, pin: bool) {
    PIN_TO_DESKTOP.store(pin, Ordering::Relaxed);
    let hwnd = HWND(hwnd_raw as *mut std::ffi::c_void);
    unsafe {
        let mut ex = GetWindowLongW(hwnd, GWL_EXSTYLE);
        ex |= WS_EX_TOOLWINDOW.0 as i32;
        if pin && !ALLOW_TEXT_INPUT.load(Ordering::Relaxed) {
            ex |= WS_EX_NOACTIVATE.0 as i32;
        } else {
            ex &= !(WS_EX_NOACTIVATE.0 as i32);
        }
        SetWindowLongW(hwnd, GWL_EXSTYLE, ex);

        if pin {
            let _ = SetWindowPos(
                hwnd,
                HWND_NOTOPMOST,
                0,
                0,
                0,
                0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE,
            );
            let _ = SetWindowPos(
                hwnd,
                HWND_BOTTOM,
                0,
                0,
                0,
                0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE,
            );
        } else {
            let _ = SetWindowPos(
                hwnd,
                HWND_TOPMOST,
                0,
                0,
                0,
                0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE,
            );
        }
    }
}

#[cfg(target_os = "windows")]
pub fn set_allow_text_input(hwnd_raw: isize, allow: bool) {
    ALLOW_TEXT_INPUT.store(allow, Ordering::Relaxed);
    let hwnd = HWND(hwnd_raw as *mut std::ffi::c_void);
    let pin = PIN_TO_DESKTOP.load(Ordering::Relaxed);
    unsafe {
        let mut ex = GetWindowLongW(hwnd, GWL_EXSTYLE);
        if pin && !allow {
            ex |= WS_EX_NOACTIVATE.0 as i32;
        } else {
            ex &= !(WS_EX_NOACTIVATE.0 as i32);
        }
        SetWindowLongW(hwnd, GWL_EXSTYLE, ex);
    }
}

#[cfg(target_os = "windows")]
pub fn send_to_bottom(hwnd_raw: isize) {
    if !PIN_TO_DESKTOP.load(Ordering::Relaxed) {
        return;
    }
    let hwnd = HWND(hwnd_raw as *mut std::ffi::c_void);
    unsafe {
        let _ = SetWindowPos(
            hwnd,
            HWND_BOTTOM,
            0,
            0,
            0,
            0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE,
        );
    }
}

pub fn update_hit_rect(left: f64, top: f64, right: f64, bottom: f64, scale_factor: f64) {
    HIT_LEFT.store(left.floor() as i32, Ordering::Relaxed);
    HIT_TOP.store(top.floor() as i32, Ordering::Relaxed);
    HIT_RIGHT.store(right.ceil() as i32, Ordering::Relaxed);
    HIT_BOTTOM.store(bottom.ceil() as i32, Ordering::Relaxed);
    let sf = if scale_factor > 0.1 {
        (scale_factor * 1000.0).round() as i32
    } else {
        1000
    };
    SCALE_X1000.store(sf, Ordering::Relaxed);
}

#[cfg(target_os = "windows")]
fn apply_click_through_style(hwnd: HWND, ignore: bool) {
    unsafe {
        let mut ex = GetWindowLongW(hwnd, GWL_EXSTYLE);
        if ignore {
            ex |= WS_EX_TRANSPARENT.0 as i32;
        } else {
            ex &= !(WS_EX_TRANSPARENT.0 as i32);
        }
        SetWindowLongW(hwnd, GWL_EXSTYLE, ex);
    }
}

#[cfg(target_os = "windows")]
pub fn start_hit_test_guard(hwnd_raw: isize, initial_scale: f64) {
    let sf = if initial_scale > 0.1 {
        (initial_scale * 1000.0).round() as i32
    } else {
        1000
    };
    SCALE_X1000.store(sf, Ordering::Relaxed);

    std::thread::spawn(move || {
        let hwnd = HWND(hwnd_raw as *mut std::ffi::c_void);
        let mut last_ignore = false;
        loop {
            std::thread::sleep(Duration::from_millis(20));
            unsafe {
                if !IsWindow(hwnd).as_bool() {
                    break;
                }
                let mut pt = POINT::default();
                let mut rect = RECT::default();
                if GetCursorPos(&mut pt).is_ok() && GetWindowRect(hwnd, &mut rect).is_ok() {
                    let s = (SCALE_X1000.load(Ordering::Relaxed) as f64 / 1000.0).max(0.5);
                    let lx = (pt.x - rect.left) as f64 / s;
                    let ly = (pt.y - rect.top) as f64 / s;

                    let pad = 4.0;
                    let l = HIT_LEFT.load(Ordering::Relaxed) as f64 - pad;
                    let t = HIT_TOP.load(Ordering::Relaxed) as f64 - pad;
                    let r = HIT_RIGHT.load(Ordering::Relaxed) as f64 + pad;
                    let b = HIT_BOTTOM.load(Ordering::Relaxed) as f64 + pad;

                    let inside = lx >= l && lx <= r && ly >= t && ly <= b;
                    let want_ignore = !inside;
                    if want_ignore != last_ignore {
                        apply_click_through_style(hwnd, want_ignore);
                        last_ignore = want_ignore;
                    }
                }
            }
        }
    });
}

#[cfg(target_os = "windows")]
pub fn trim_working_set() {
    unsafe {
        let _ = SetProcessWorkingSetSize(GetCurrentProcess(), usize::MAX, usize::MAX);
    }
}

#[cfg(target_os = "windows")]
pub fn pick_companion_exe() -> Option<PickedAppInfo> {
    let mut file_buf = vec![0u16; 1024];
    let filter: Vec<u16> = "应用程序与快捷方式 (*.exe;*.lnk)\0*.exe;*.lnk\0所有文件 (*.*)\0*.*\0\0"
        .encode_utf16()
        .collect();
    let title: Vec<u16> = "选择游戏伴侣程序（加速器 / 语音 / 工具）\0"
        .encode_utf16()
        .collect();

    let mut ofn = OPENFILENAMEW::default();
    ofn.lStructSize = std::mem::size_of::<OPENFILENAMEW>() as u32;
    ofn.lpstrFilter = PCWSTR(filter.as_ptr());
    ofn.lpstrFile = PWSTR(file_buf.as_mut_ptr());
    ofn.nMaxFile = file_buf.len() as u32;
    ofn.lpstrTitle = PCWSTR(title.as_ptr());
    ofn.Flags = OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR;

    let ok = unsafe { GetOpenFileNameW(&mut ofn).as_bool() };
    if !ok {
        return None;
    }
    let nul = file_buf
        .iter()
        .position(|&c| c == 0)
        .unwrap_or(file_buf.len());
    let path_str = String::from_utf16_lossy(&file_buf[..nul]).trim().to_string();
    if path_str.is_empty() {
        return None;
    }
    let stem = Path::new(&path_str)
        .file_stem()
        .map(|s| s.to_string_lossy().to_string())
        .unwrap_or_else(|| "伴侣程序".into());
    Some(PickedAppInfo {
        name: stem.clone(),
        exe_path: path_str,
        process_name: stem.to_lowercase(),
    })
}

#[cfg(target_os = "windows")]
pub fn get_primary_screen_physical() -> (i32, i32) {
    unsafe {
        let w = GetSystemMetrics(SM_CXSCREEN);
        let h = GetSystemMetrics(SM_CYSCREEN);
        (w.max(800), h.max(600))
    }
}

#[cfg(target_os = "windows")]
fn read_wallpaper_from_registry() -> Option<PathBuf> {
    let subkey: Vec<u16> = "Control Panel\\Desktop\0".encode_utf16().collect();
    let value_name: Vec<u16> = "WallPaper\0".encode_utf16().collect();
    unsafe {
        let mut hkey = HKEY::default();
        if RegOpenKeyExW(
            HKEY_CURRENT_USER,
            PCWSTR(subkey.as_ptr()),
            0,
            KEY_READ,
            &mut hkey,
        )
        .is_err()
        {
            return None;
        }
        let mut buf = vec![0u16; 520];
        let mut byte_len = (buf.len() * 2) as u32;
        let mut val_type = REG_VALUE_TYPE(0);
        let ok = RegQueryValueExW(
            hkey,
            PCWSTR(value_name.as_ptr()),
            None,
            Some(&mut val_type),
            Some(buf.as_mut_ptr() as *mut u8),
            Some(&mut byte_len),
        )
        .is_ok();
        let _ = RegCloseKey(hkey);
        if !ok || byte_len < 2 {
            return None;
        }
        let u16_len = (byte_len as usize / 2).min(buf.len());
        let nul_pos = buf[..u16_len]
            .iter()
            .position(|&c| c == 0)
            .unwrap_or(u16_len);
        let s = String::from_utf16_lossy(&buf[..nul_pos]).trim().to_string();
        if s.is_empty() {
            return None;
        }
        let p = PathBuf::from(s);
        if p.exists() {
            Some(p)
        } else {
            None
        }
    }
}

pub fn resolve_wallpaper_path() -> Option<PathBuf> {
    #[cfg(target_os = "windows")]
    if let Some(p) = read_wallpaper_from_registry() {
        return Some(p);
    }
    if let Ok(appdata) = std::env::var("APPDATA") {
        let fallback = PathBuf::from(appdata)
            .join("Microsoft")
            .join("Windows")
            .join("Themes")
            .join("TranscodedWallpaper");
        if fallback.exists() {
            return Some(fallback);
        }
    }
    None
}

pub fn get_wallpaper_signature() -> String {
    let Some(p) = resolve_wallpaper_path() else {
        return String::new();
    };
    if let Ok(meta) = std::fs::metadata(&p) {
        let ts = meta
            .modified()
            .ok()
            .and_then(|t| t.duration_since(UNIX_EPOCH).ok())
            .map(|d| d.as_secs())
            .unwrap_or(0);
        return format!("{}|{}|{}", p.display(), ts, meta.len());
    }
    p.display().to_string()
}

fn rgb_to_hsl(r: u8, g: u8, b: u8) -> (f64, f64, f64) {
    let rf = r as f64 / 255.0;
    let gf = g as f64 / 255.0;
    let bf = b as f64 / 255.0;
    let max = rf.max(gf).max(bf);
    let min = rf.min(gf).min(bf);
    let l = (max + min) / 2.0;
    if (max - min).abs() < 1e-6 {
        return (0.0, 0.0, l);
    }
    let d = max - min;
    let s = if l > 0.5 {
        d / (2.0 - max - min)
    } else {
        d / (max + min)
    };
    let mut h = if (max - rf).abs() < 1e-6 {
        (gf - bf) / d + if gf < bf { 6.0 } else { 0.0 }
    } else if (max - gf).abs() < 1e-6 {
        (bf - rf) / d + 2.0
    } else {
        (rf - gf) / d + 4.0
    };
    h *= 60.0;
    (h, s, l)
}

fn hsl_to_hex(h: f64, s: f64, l: f64) -> String {
    let c = (1.0 - (2.0 * l - 1.0).abs()) * s;
    let x = c * (1.0 - ((h / 60.0) % 2.0 - 1.0).abs());
    let m = l - c / 2.0;
    let (r1, g1, b1) = if h < 60.0 {
        (c, x, 0.0)
    } else if h < 120.0 {
        (x, c, 0.0)
    } else if h < 180.0 {
        (0.0, c, x)
    } else if h < 240.0 {
        (0.0, x, c)
    } else if h < 300.0 {
        (x, 0.0, c)
    } else {
        (c, 0.0, x)
    };
    let r = ((r1 + m) * 255.0).round().clamp(0.0, 255.0) as u8;
    let g = ((g1 + m) * 255.0).round().clamp(0.0, 255.0) as u8;
    let b = ((b1 + m) * 255.0).round().clamp(0.0, 255.0) as u8;
    format!("#{:02x}{:02x}{:02x}", r, g, b)
}

fn refine_gem_color(hue: f64, raw_s: f64, raw_l: f64) -> String {
    let clean_s = (raw_s * 0.86).clamp(0.44, 0.62);
    let target_l = if (28.0..68.0).contains(&hue) {
        0.68
    } else if (68.0..165.0).contains(&hue) {
        0.58
    } else if (165.0..245.0).contains(&hue) {
        0.67
    } else if (245.0..315.0).contains(&hue) {
        0.68
    } else {
        0.64
    };
    let clean_l = target_l * 0.82 + raw_l.clamp(0.50, 0.70) * 0.18;
    hsl_to_hex(hue, clean_s, clean_l)
}

fn extract_palette_from_img(img: &image::DynamicImage) -> Vec<String> {
    let fallback = vec![
        "#e6c78b".into(),
        "#5ed0a8".into(),
        "#7bb8ee".into(),
        "#e06b82".into(),
    ];
    let small = img.resize_exact(80, 45, FilterType::Triangle);
    const BINS: usize = 24;
    let mut weights = [0.0f64; BINS];
    let mut h_sin = [0.0f64; BINS];
    let mut h_cos = [0.0f64; BINS];
    let mut s_sum = [0.0f64; BINS];
    let mut l_sum = [0.0f64; BINS];

    for x in 0..80u32 {
        let rw = if x >= 44 { 1.8 } else { 1.0 };
        for y in 0..45u32 {
            let px = small.get_pixel(x, y);
            let (h, s, l) = rgb_to_hsl(px[0], px[1], px[2]);
            if s < 0.24 || l < 0.14 || l > 0.85 {
                continue;
            }
            let b = ((h / (360.0 / BINS as f64)) as usize) % BINS;
            let w = s.powi(2) * (l * std::f64::consts::PI).sin() * rw;
            weights[b] += w;
            let rad = h.to_radians();
            h_sin[b] += rad.sin() * w;
            h_cos[b] += rad.cos() * w;
            s_sum[b] += s * w;
            l_sum[b] += l * w;
        }
    }

    let mut cands: Vec<(f64, f64, f64, f64)> = Vec::new();
    for i in 0..BINS {
        if weights[i] <= 0.08 {
            continue;
        }
        let mut avg_h = h_sin[i].atan2(h_cos[i]).to_degrees();
        if avg_h < 0.0 {
            avg_h += 360.0;
        }
        cands.push((weights[i], avg_h, s_sum[i] / weights[i], l_sum[i] / weights[i]));
    }
    cands.sort_by(|a, b| b.0.partial_cmp(&a.0).unwrap_or(std::cmp::Ordering::Equal));

    let mut chosen_hues: Vec<f64> = Vec::new();
    let mut out: Vec<String> = Vec::new();
    for c in cands {
        let too_close = chosen_hues.iter().any(|&ph| {
            let mut d = (c.1 - ph).abs();
            if d > 180.0 {
                d = 360.0 - d;
            }
            d < 42.0
        });
        if too_close {
            continue;
        }
        out.push(refine_gem_color(c.1, c.2, c.3));
        chosen_hues.push(c.1);
        if out.len() >= 4 {
            break;
        }
    }
    if out.is_empty() {
        return fallback;
    }
    let base_h = chosen_hues[0];
    for shift in [95.0, -58.0, 175.0] {
        if out.len() >= 4 {
            break;
        }
        let nh = (base_h + shift + 360.0) % 360.0;
        out.push(refine_gem_color(nh, 0.54, 0.60));
    }
    out
}

pub fn load_wallpaper_payload(scale_factor: f64, win_x: f64, win_y: f64) -> WallpaperPayload {
    let sf = if scale_factor > 0.1 { scale_factor } else { 1.0 };
    #[cfg(target_os = "windows")]
    let (pw, ph) = get_primary_screen_physical();
    #[cfg(not(target_os = "windows"))]
    let (pw, ph) = (1920, 1080);

    let screen_w = pw as f64 / sf;
    let screen_h = ph as f64 / sf;
    let sig = get_wallpaper_signature();

    if let Some(path) = resolve_wallpaper_path() {
        if let Ok(bytes) = std::fs::read(&path) {
            if let Ok(img) = image::load_from_memory(&bytes) {
                let palette = extract_palette_from_img(&img);
                let target_w = img.width().min(1200).max(320);
                let target_h =
                    ((img.height() as f64) * (target_w as f64) / (img.width().max(1) as f64))
                        .round()
                        .max(180.0) as u32;
                let resized = img.resize_exact(target_w, target_h, FilterType::Triangle);
                let mut out = Cursor::new(Vec::new());
                if resized.write_to(&mut out, ImageFormat::Jpeg).is_ok() {
                    let b64 = base64::engine::general_purpose::STANDARD.encode(out.into_inner());
                    return WallpaperPayload {
                        data_url: format!("data:image/jpeg;base64,{}", b64),
                        screen_w,
                        screen_h,
                        img_w: target_w,
                        img_h: target_h,
                        win_x,
                        win_y,
                        palette,
                        signature: sig,
                    };
                }
            }
        }
    }

    WallpaperPayload {
        data_url: String::new(),
        screen_w,
        screen_h,
        img_w: 1920,
        img_h: 1080,
        win_x,
        win_y,
        palette: vec![
            "#e6c78b".into(),
            "#5ed0a8".into(),
            "#7bb8ee".into(),
            "#e06b82".into(),
        ],
        signature: sig,
    }
}
