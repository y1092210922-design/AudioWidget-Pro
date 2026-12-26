use crate::config::log_line;
use libloading::{Library, Symbol};
use serde::Serialize;
use std::collections::{HashMap, HashSet};
use std::fs;
use std::path::{Path, PathBuf};

#[derive(Debug, Clone, Serialize)]
pub struct FxPresetItem {
    pub name: String,
    pub is_user: bool,
    pub can_delete: bool,
}

#[derive(Debug, Clone, Serialize)]
pub struct FxTuningState {
    pub ready: bool,
    pub power_on: bool,
    pub current_preset: String,
    pub effects: Vec<f32>,
    pub eq_freqs: Vec<f32>,
    pub eq_gains: Vec<f32>,
    pub presets: Vec<FxPresetItem>,
}

struct PresetEntry {
    name: String,
    file_path: PathBuf,
    is_user: bool,
}

type FnInit = unsafe extern "C" fn() -> i32;
type FnVoid = unsafe extern "C" fn();
type FnInt = unsafe extern "C" fn() -> i32;
type FnSetInt = unsafe extern "C" fn(i32);
type FnLoadPreset = unsafe extern "C" fn(*const u16) -> i32;
type FnSavePreset = unsafe extern "C" fn(*const u16, *const u16) -> i32;
type FnGetPresetName = unsafe extern "C" fn(*const u16, *mut u16, i32) -> i32;
type FnGetFloatIdx = unsafe extern "C" fn(i32) -> f32;
type FnSetFloatIdx = unsafe extern "C" fn(i32, f32);
type FnSetStr = unsafe extern "C" fn(*const u16) -> i32;
type FnGetStr = unsafe extern "C" fn(*mut u16, i32) -> i32;
type FnGetSpectrum = unsafe extern "C" fn(*mut f32, i32);

pub struct FxEngine {
    lib: Option<Library>,
    ready: bool,
    shutdown_done: bool,
    current_preset: String,
    presets: HashMap<String, PresetEntry>,
    built_in_names: HashSet<String>,
    preset_order: Vec<String>,
}

// Library handle is guarded by Mutex<AppState>
unsafe impl Send for FxEngine {}

fn to_wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

fn from_wide(buf: &[u16], len: i32) -> String {
    if len <= 0 {
        return String::new();
    }
    let n = (len as usize).min(buf.len());
    let nul = buf[..n].iter().position(|&c| c == 0).unwrap_or(n);
    String::from_utf16_lossy(&buf[..nul]).trim().to_string()
}

impl FxEngine {
    pub fn new() -> Self {
        Self {
            lib: None,
            ready: false,
            shutdown_done: false,
            current_preset: "General".into(),
            presets: HashMap::new(),
            built_in_names: HashSet::new(),
            preset_order: Vec::new(),
        }
    }

    pub fn is_ready(&self) -> bool {
        self.ready
    }

    pub fn current_preset(&self) -> String {
        self.current_preset.clone()
    }

    fn user_presets_dir() -> PathBuf {
        let appdata = std::env::var("APPDATA").unwrap_or_else(|_| ".".into());
        PathBuf::from(appdata).join("FxSound").join("Presets")
    }

    fn locate_dll_and_builtin_dir() -> (Option<PathBuf>, Option<PathBuf>) {
        let exe_dir = std::env::current_exe()
            .ok()
            .and_then(|p| p.parent().map(|d| d.to_path_buf()))
            .unwrap_or_else(|| PathBuf::from("."));

        let mut dll_cands = vec![exe_dir.join("FxEngine.dll")];
        if let Some(p) = exe_dir.parent().and_then(|p| p.parent()).and_then(|p| p.parent()) {
            dll_cands.push(p.join("dist").join("FxEngine.dll"));
        }
        if let Some(p) = exe_dir
            .parent()
            .and_then(|p| p.parent())
            .and_then(|p| p.parent())
            .and_then(|p| p.parent())
        {
            dll_cands.push(p.join("dist").join("FxEngine.dll"));
        }
        dll_cands.push(PathBuf::from(r"E:\Tools\AudioWidgetPro\FxEngine.dll"));

        let dll = dll_cands.into_iter().find(|p| p.exists());

        let mut preset_cands = vec![exe_dir.join("Presets").join("BuiltIn")];
        if let Some(d) = &dll {
            if let Some(dp) = d.parent() {
                preset_cands.push(dp.join("Presets").join("BuiltIn"));
                preset_cands.push(dp.join("presets").join("BuiltIn"));
                if let Some(gp) = dp.parent() {
                    preset_cands.push(gp.join("presets").join("BuiltIn"));
                }
            }
        }
        preset_cands.push(PathBuf::from(r"E:\Tools\AudioWidgetPro\Presets\BuiltIn"));
        preset_cands.push(PathBuf::from(r"C:\Program Files\FxSound LLC\FxSound\Factsoft"));

        let builtin = preset_cands.into_iter().find(|p| p.exists());
        (dll, builtin)
    }

    pub fn initialize(&mut self) -> bool {
        if self.ready {
            return true;
        }
        let (dll_opt, _) = Self::locate_dll_and_builtin_dir();
        let dll_path = match dll_opt {
            Some(p) => p,
            None => {
                log_line("未找到 FxEngine.dll，自动降级为纯净 Windows CoreAudio 直通模式");
                self.scan_presets();
                return false;
            }
        };

        unsafe {
            match Library::new(&dll_path) {
                Ok(lib) => {
                    let init_rc = lib
                        .get::<FnInit>(b"FxEngine_Init\0")
                        .map(|f| f())
                        .unwrap_or(-1);
                    if init_rc != 0 {
                        log_line(&format!("FxEngine_Init 返回错误码: {}", init_rc));
                        self.scan_presets();
                        return false;
                    }
                    let has_drv = lib
                        .get::<FnInt>(b"FxEngine_IsDfxDriverPresent\0")
                        .map(|f| f() == 1)
                        .unwrap_or(false);
                    if !has_drv {
                        if let Ok(sd) = lib.get::<FnVoid>(b"FxEngine_Shutdown\0") {
                            sd();
                        }
                        log_line("未检测到 fxvad 虚拟声卡驱动，已切为纯净直通模式");
                        self.scan_presets();
                        return false;
                    }
                    self.lib = Some(lib);
                    self.ready = true;
                    self.shutdown_done = false;
                    self.scan_presets();
                    log_line(&format!(
                        "Rust 原生加载 FxEngine.dll 成功 ({}) | 预设数={}",
                        dll_path.display(),
                        self.preset_order.len()
                    ));
                    true
                }
                Err(e) => {
                    log_line(&format!("加载 FxEngine.dll 失败: {}", e));
                    self.scan_presets();
                    false
                }
            }
        }
    }

    pub fn shutdown(&mut self) {
        if !self.ready || self.shutdown_done {
            return;
        }
        self.shutdown_done = true;
        self.ready = false;
        if let Some(lib) = self.lib.take() {
            unsafe {
                if let Ok(f) = lib.get::<FnVoid>(b"FxEngine_Shutdown\0") {
                    f();
                }
            }
            drop(lib);
            log_line("FxEngine.dll 已安全关闭并还原默认输出设备");
        }
    }

    pub fn tick(&self) {
        if !self.ready {
            return;
        }
        if let Some(lib) = &self.lib {
            unsafe {
                if let Ok(f) = lib.get::<FnInt>(b"FxEngine_Tick\0") {
                    let _ = f();
                }
            }
        }
    }

    pub fn notify_device_changed(&self) {
        if !self.ready {
            return;
        }
        if let Some(lib) = &self.lib {
            unsafe {
                if let Ok(f) = lib.get::<FnVoid>(b"FxEngine_CheckDeviceChanges\0") {
                    f();
                }
            }
        }
    }

    pub fn is_power_on(&self) -> bool {
        if !self.ready {
            return false;
        }
        if let Some(lib) = &self.lib {
            unsafe {
                if let Ok(f) = lib.get::<FnInt>(b"FxEngine_IsPowerOn\0") {
                    return f() == 1;
                }
            }
        }
        false
    }

    pub fn set_power(&self, on: bool) {
        if !self.ready {
            return;
        }
        if let Some(lib) = &self.lib {
            unsafe {
                if let Ok(f) = lib.get::<FnSetInt>(b"FxEngine_SetPower\0") {
                    f(if on { 1 } else { 0 });
                }
            }
        }
    }

    fn read_preset_display_name(&self, fac_path: &Path) -> String {
        if self.ready {
            if let Some(lib) = &self.lib {
                let wpath = to_wide(&fac_path.to_string_lossy());
                let mut buf = vec![0u16; 128];
                unsafe {
                    if let Ok(f) = lib.get::<FnGetPresetName>(b"FxEngine_GetPresetName\0") {
                        let len = f(wpath.as_ptr(), buf.as_mut_ptr(), buf.len() as i32);
                        let s = from_wide(&buf, len);
                        if !s.is_empty() {
                            return s;
                        }
                    }
                }
            }
        }
        if let Ok(text) = fs::read_to_string(fac_path) {
            if let Some(line) = text.lines().nth(2) {
                let t = line.trim();
                if !t.is_empty() {
                    return t.to_string();
                }
            }
        }
        fac_path
            .file_stem()
            .map(|s| s.to_string_lossy().to_string())
            .unwrap_or_default()
    }

    pub fn scan_presets(&mut self) {
        self.presets.clear();
        self.built_in_names.clear();
        self.preset_order.clear();

        let (_, builtin_opt) = Self::locate_dll_and_builtin_dir();
        if let Some(bdir) = &builtin_opt {
            if let Ok(rd) = fs::read_dir(bdir) {
                for ent in rd.flatten() {
                    let p = ent.path();
                    if p.extension()
                        .map(|e| e.to_string_lossy().eq_ignore_ascii_case("fac"))
                        .unwrap_or(false)
                    {
                        let n = self.read_preset_display_name(&p);
                        if !n.is_empty() {
                            self.built_in_names.insert(n.to_lowercase());
                        }
                    }
                }
            }
        }

        let user_dir = Self::user_presets_dir();
        self.scan_dir(&user_dir, true);
        if let Some(bdir) = &builtin_opt {
            self.scan_dir(bdir, false);
        }

        // 确保独家「瓦」排在首位
        if let Some(pos) = self
            .preset_order
            .iter()
            .position(|k| k == "\u{74e6}")
        {
            if pos > 0 {
                let v = self.preset_order.remove(pos);
                self.preset_order.insert(0, v);
            }
        }
    }

    fn scan_dir(&mut self, dir: &Path, is_user: bool) {
        if !dir.exists() {
            return;
        }
        let mut files: Vec<PathBuf> = fs::read_dir(dir)
            .ok()
            .into_iter()
            .flatten()
            .flatten()
            .map(|e| e.path())
            .filter(|p| {
                p.extension()
                    .map(|e| e.to_string_lossy().eq_ignore_ascii_case("fac"))
                    .unwrap_or(false)
            })
            .collect();
        files.sort_by(|a, b| a.to_string_lossy().to_lowercase().cmp(&b.to_string_lossy().to_lowercase()));

        for f in files {
            let name = self.read_preset_display_name(&f);
            if name.is_empty() {
                continue;
            }
            let key = name.to_lowercase();
            if self.presets.contains_key(&key) {
                continue;
            }
            self.presets.insert(
                key.clone(),
                PresetEntry {
                    name,
                    file_path: f,
                    is_user,
                },
            );
            self.preset_order.push(key);
        }
    }

    pub fn list_presets(&self) -> Vec<FxPresetItem> {
        self.preset_order
            .iter()
            .filter_map(|k| self.presets.get(k))
            .map(|e| {
                let can_del =
                    e.is_user && !self.built_in_names.contains(&e.name.to_lowercase()) && e.file_path.exists();
                FxPresetItem {
                    name: e.name.clone(),
                    is_user: e.is_user,
                    can_delete: can_del,
                }
            })
            .collect()
    }

    pub fn load_preset(&mut self, preset_name: &str) -> bool {
        if !self.ready || preset_name.trim().is_empty() {
            return false;
        }
        let key = preset_name.trim().to_lowercase();
        if !self.presets.contains_key(&key) {
            self.scan_presets();
        }
        let (path, real_name) = match self.presets.get(&key) {
            Some(e) => (e.file_path.clone(), e.name.clone()),
            None => return false,
        };
        if let Some(lib) = &self.lib {
            let wpath = to_wide(&path.to_string_lossy());
            unsafe {
                if let Ok(f) = lib.get::<FnLoadPreset>(b"FxEngine_LoadPreset\0") {
                    let rc = f(wpath.as_ptr());
                    if rc == 0 {
                        self.current_preset = real_name;
                        return true;
                    }
                }
            }
        }
        false
    }

    pub fn switch_output_and_preset(
        &mut self,
        device_id: &str,
        friendly_name: &str,
        preset_name: &str,
        ensure_power_on: bool,
    ) -> bool {
        if !self.ready {
            return false;
        }
        if ensure_power_on && !self.is_power_on() {
            self.set_power(true);
        }
        let mut rc_out = -1;
        if let Some(lib) = &self.lib {
            unsafe {
                if !device_id.is_empty() {
                    if let Ok(f) = lib.get::<FnSetStr>(b"FxEngine_SetOutputById\0") {
                        let w = to_wide(device_id);
                        rc_out = f(w.as_ptr());
                    }
                }
                if rc_out != 0 && !friendly_name.is_empty() {
                    if let Ok(f) = lib.get::<FnSetStr>(b"FxEngine_SetOutputByName\0") {
                        let w = to_wide(friendly_name);
                        rc_out = f(w.as_ptr());
                    }
                }
            }
        }
        if !preset_name.is_empty() {
            self.load_preset(preset_name);
        }
        rc_out == 0
    }

    pub fn get_selected_output_id(&self) -> String {
        if !self.ready {
            return String::new();
        }
        if let Some(lib) = &self.lib {
            let mut buf = vec![0u16; 256];
            unsafe {
                if let Ok(f) = lib.get::<FnGetStr>(b"FxEngine_GetSelectedOutputId\0") {
                    let len = f(buf.as_mut_ptr(), buf.len() as i32);
                    return from_wide(&buf, len);
                }
            }
        }
        String::new()
    }

    #[allow(dead_code)]
    pub fn get_selected_output_name(&self) -> String {
        if !self.ready {
            return String::new();
        }
        if let Some(lib) = &self.lib {
            let mut buf = vec![0u16; 256];
            unsafe {
                if let Ok(f) = lib.get::<FnGetStr>(b"FxEngine_GetSelectedOutputName\0") {
                    let len = f(buf.as_mut_ptr(), buf.len() as i32);
                    return from_wide(&buf, len);
                }
            }
        }
        String::new()
    }

    pub fn get_effects(&self) -> Vec<f32> {
        let mut out = vec![0.0f32; 5];
        if !self.ready {
            return out;
        }
        if let Some(lib) = &self.lib {
            unsafe {
                if let Ok(f) = lib.get::<FnGetFloatIdx>(b"FxEngine_GetEffect\0") {
                    for i in 0..5 {
                        out[i] = f(i as i32);
                    }
                }
            }
        }
        out
    }

    pub fn set_effect(&self, idx: i32, val_0_to_10: f32) {
        if !self.ready || !(0..5).contains(&idx) {
            return;
        }
        if let Some(lib) = &self.lib {
            unsafe {
                if let Ok(f) = lib.get::<FnSetFloatIdx>(b"FxEngine_SetEffect\0") {
                    f(idx, val_0_to_10.clamp(0.0, 10.0));
                }
            }
        }
    }

    pub fn get_eq_bands(&self) -> (Vec<f32>, Vec<f32>) {
        let mut n = 10usize;
        if let Some(lib) = &self.lib {
            if self.ready {
                unsafe {
                    if let Ok(fc) = lib.get::<FnInt>(b"FxEngine_GetEqBandCount\0") {
                        let c = fc();
                        if c > 0 && c <= 16 {
                            n = c as usize;
                        }
                    }
                }
            }
        }
        let mut freqs = vec![0.0f32; n];
        let mut gains = vec![0.0f32; n];
        if !self.ready {
            return (freqs, gains);
        }
        if let Some(lib) = &self.lib {
            unsafe {
                let ff: Result<Symbol<FnGetFloatIdx>, _> = lib.get(b"FxEngine_GetEqFreq\0");
                let fg: Result<Symbol<FnGetFloatIdx>, _> = lib.get(b"FxEngine_GetEqGain\0");
                if let (Ok(ff), Ok(fg)) = (ff, fg) {
                    for i in 0..n {
                        freqs[i] = ff(i as i32);
                        gains[i] = fg(i as i32);
                    }
                }
            }
        }
        (freqs, gains)
    }

    pub fn set_eq_gain(&self, band: i32, db: f32) {
        if !self.ready || band < 0 {
            return;
        }
        if let Some(lib) = &self.lib {
            unsafe {
                if let Ok(f) = lib.get::<FnSetFloatIdx>(b"FxEngine_SetEqGain\0") {
                    f(band, db.clamp(-12.0, 12.0));
                }
            }
        }
    }

    pub fn reset_eq_flat(&self) {
        let (freqs, _) = self.get_eq_bands();
        for i in 0..freqs.len() {
            self.set_eq_gain(i as i32, 0.0);
        }
    }

    pub fn reset_all_flat(&self) {
        for i in 0..5 {
            self.set_effect(i, 0.0);
        }
        self.reset_eq_flat();
    }

    pub fn sanitize_preset_name(raw: &str) -> String {
        let bad = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
        let cleaned: String = raw
            .trim()
            .chars()
            .filter(|c| !bad.contains(c) && !c.is_control())
            .take(20)
            .collect();
        cleaned.trim().to_string()
    }

    pub fn save_preset(&mut self, raw_name: &str) -> Result<String, String> {
        let name = Self::sanitize_preset_name(raw_name);
        if !self.ready || name.is_empty() {
            return Err("预设名无效或音效引擎未就绪".into());
        }
        let dir = Self::user_presets_dir();
        let _ = fs::create_dir_all(&dir);
        let wname = to_wide(&name);
        let wdir = to_wide(&dir.to_string_lossy());
        let rc = if let Some(lib) = &self.lib {
            unsafe {
                lib.get::<FnSavePreset>(b"FxEngine_SavePreset\0")
                    .map(|f| f(wname.as_ptr(), wdir.as_ptr()))
                    .unwrap_or(-1)
            }
        } else {
            -1
        };
        if rc == 0 {
            self.scan_presets();
            self.current_preset = name.clone();
            log_line(&format!("已保存调音预设 -> {}", name));
            Ok(name)
        } else {
            Err(format!("保存预设失败 rc={}", rc))
        }
    }

    pub fn delete_user_preset(&mut self, name: &str) -> bool {
        let key = name.trim().to_lowercase();
        if self.built_in_names.contains(&key) {
            return false;
        }
        let path = match self.presets.get(&key) {
            Some(e) if e.is_user && e.file_path.exists() => e.file_path.clone(),
            _ => return false,
        };
        if fs::remove_file(&path).is_ok() {
            log_line(&format!("已删除自定义预设 -> {}", name));
            self.scan_presets();
            return true;
        }
        false
    }

    pub fn get_spectrum_10(&self) -> Option<[f32; 10]> {
        if !self.ready || !self.is_power_on() {
            return None;
        }
        let mut buf = [0.0f32; 10];
        if let Some(lib) = &self.lib {
            unsafe {
                if let Ok(f) = lib.get::<FnGetSpectrum>(b"FxEngine_GetSpectrum\0") {
                    f(buf.as_mut_ptr(), 10);
                    return Some(buf);
                }
            }
        }
        None
    }

    pub fn snapshot_tuning(&self) -> FxTuningState {
        let (eq_freqs, eq_gains) = self.get_eq_bands();
        FxTuningState {
            ready: self.ready,
            power_on: self.is_power_on(),
            current_preset: self.current_preset.clone(),
            effects: self.get_effects(),
            eq_freqs,
            eq_gains,
            presets: self.list_presets(),
        }
    }
}

impl Drop for FxEngine {
    fn drop(&mut self) {
        self.shutdown();
    }
}
