use serde::{Deserialize, Serialize};
use std::collections::HashMap;
use std::fs::{self, OpenOptions};
use std::io::Write;
use std::path::PathBuf;
use std::sync::Mutex;
use std::time::{SystemTime, UNIX_EPOCH};

static LOG_LOCK: Mutex<()> = Mutex::new(());

pub fn data_dir() -> PathBuf {
    let appdata = std::env::var("APPDATA").unwrap_or_else(|_| ".".to_string());
    PathBuf::from(appdata).join("AudioSwitch")
}

pub fn config_file() -> PathBuf {
    data_dir().join("widget-pro.json")
}

pub fn log_file() -> PathBuf {
    data_dir().join("widget-pro-v4.log")
}

pub fn log_line(msg: &str) {
    let _g = LOG_LOCK.lock();
    let dir = data_dir();
    let _ = fs::create_dir_all(&dir);
    let path = log_file();
    if let Ok(meta) = fs::metadata(&path) {
        if meta.len() > 512 * 1024 {
            let _ = fs::remove_file(&path);
        }
    }
    let secs = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs())
        .unwrap_or(0);
    let h = (secs / 3600 + 8) % 24;
    let m = (secs / 60) % 60;
    let s = secs % 60;
    if let Ok(mut f) = OpenOptions::new().create(true).append(true).open(&path) {
        let _ = writeln!(f, "{:02}:{:02}:{:02}  {}", h, m, s, msg);
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct GameCompanionApp {
    #[serde(default)]
    pub name: String,
    #[serde(default)]
    pub exe_path: String,
    #[serde(default)]
    pub process_name: String,
}

fn default_base_theme() -> String {
    "dark".to_string()
}
fn default_accent_mode() -> String {
    "default".to_string()
}
fn default_bg_opacity() -> f64 {
    0.14
}
fn default_bg_blur() -> f64 {
    0.58
}
fn default_refract() -> f64 {
    0.85
}
fn default_mode() -> String {
    "speaker".to_string()
}
fn default_game_preset() -> String {
    "\u{74e6}".to_string()
}
fn default_bg_entry_style() -> String {
    "badge".to_string()
}
fn default_true() -> bool {
    true
}
fn default_grace() -> i32 {
    30
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct AppConfig {
    #[serde(default)]
    pub x: f64,
    #[serde(default)]
    pub y: f64,
    #[serde(default)]
    pub has_position: bool,
    #[serde(default = "default_base_theme")]
    pub skin: String,
    #[serde(default = "default_base_theme")]
    pub base_theme: String,
    #[serde(default = "default_accent_mode")]
    pub accent_mode: String,
    #[serde(default)]
    pub wallpaper_swatch_index: i32,
    #[serde(default)]
    pub master_swatch_index: i32,
    #[serde(default = "default_true")]
    pub has_v26_clear_theme: bool,
    #[serde(default = "default_bg_opacity")]
    pub bg_opacity: f64,
    #[serde(default = "default_bg_blur")]
    pub bg_blur: f64,
    #[serde(default = "default_refract")]
    pub bg_refract: f64,
    #[serde(default = "default_true")]
    pub has_bg_blur: bool,
    #[serde(default = "default_mode")]
    pub default_mode: String,
    #[serde(default = "default_mode")]
    pub current_mode: String,
    #[serde(default)]
    pub default_device_id: String,
    #[serde(default)]
    pub current_device_id: String,
    #[serde(default = "default_game_preset")]
    pub game_mode_preset: String,
    #[serde(default)]
    pub game_mode_device_id: String,
    #[serde(default = "default_true")]
    pub game_mode_auto_unmute_mic: bool,
    #[serde(default = "default_true")]
    pub game_mode_clean_bg: bool,
    #[serde(default)]
    pub game_mode_companions: Vec<GameCompanionApp>,
    #[serde(default)]
    pub game_mode_close_companions_on_exit: bool,
    #[serde(default = "default_true")]
    pub bg_hunter_enabled: bool,
    #[serde(default = "default_grace")]
    pub bg_hunter_grace_seconds: i32,
    #[serde(default = "default_bg_entry_style")]
    pub bg_entry_style: String,
    #[serde(default)]
    pub bg_always_kill: Vec<String>,
    #[serde(default)]
    pub bg_whitelist: Vec<String>,
    #[serde(default = "default_true")]
    pub has_v32_bg_defaults: bool,
    #[serde(default = "default_true")]
    pub auto_valorant: bool,
    #[serde(default)]
    pub top_most: bool,
    #[serde(default)]
    pub is_mini_mode: bool,
    #[serde(default = "default_true")]
    pub enable_spectrum: bool,
    #[serde(default)]
    pub device_volumes: HashMap<String, i32>,
    #[serde(default)]
    pub device_presets: HashMap<String, String>,
}

impl Default for AppConfig {
    fn default() -> Self {
        let mut vols = HashMap::new();
        vols.insert("headphone".into(), 76);
        vols.insert("speaker".into(), 68);
        vols.insert("laptop".into(), 32);
        vols.insert("oppo".into(), 55);

        let mut presets = HashMap::new();
        presets.insert("headphone".into(), "\u{74e6}".into());
        presets.insert("speaker".into(), "General".into());
        presets.insert("laptop".into(), "General".into());
        presets.insert("oppo".into(), "Music".into());

        Self {
            x: 0.0,
            y: 0.0,
            has_position: false,
            skin: "dark".into(),
            base_theme: "dark".into(),
            accent_mode: "default".into(),
            wallpaper_swatch_index: 0,
            master_swatch_index: 0,
            has_v26_clear_theme: true,
            bg_opacity: 0.14,
            bg_blur: 0.58,
            bg_refract: 0.85,
            has_bg_blur: true,
            default_mode: "speaker".into(),
            current_mode: "speaker".into(),
            default_device_id: String::new(),
            current_device_id: String::new(),
            game_mode_preset: "\u{74e6}".into(),
            game_mode_device_id: String::new(),
            game_mode_auto_unmute_mic: true,
            game_mode_clean_bg: true,
            game_mode_companions: Vec::new(),
            game_mode_close_companions_on_exit: false,
            bg_hunter_enabled: true,
            bg_hunter_grace_seconds: 30,
            bg_entry_style: "badge".into(),
            bg_always_kill: Vec::new(),
            bg_whitelist: Vec::new(),
            has_v32_bg_defaults: true,
            auto_valorant: true,
            top_most: false,
            is_mini_mode: false,
            enable_spectrum: true,
            device_volumes: vols,
            device_presets: presets,
        }
    }
}

impl AppConfig {
    pub fn load() -> Self {
        let path = config_file();
        if let Ok(text) = fs::read_to_string(&path) {
            if let Ok(mut cfg) = serde_json::from_str::<AppConfig>(&text) {
                cfg.sanitize();
                return cfg;
            }
        }
        Self::default()
    }

    pub fn sanitize(&mut self) {
        if self.base_theme != "dark" && self.base_theme != "light" {
            self.base_theme = "dark".into();
        }
        if self.accent_mode != "default" && self.accent_mode != "wallpaper" {
            self.accent_mode = "default".into();
        }
        self.master_swatch_index = self.master_swatch_index.clamp(0, 4);
        self.wallpaper_swatch_index = self.wallpaper_swatch_index.clamp(0, 3);
        self.bg_opacity = self.bg_opacity.clamp(0.0, 1.0);
        self.bg_blur = self.bg_blur.clamp(0.0, 1.0);
        self.bg_refract = self.bg_refract.clamp(0.0, 1.0);
        if self.bg_entry_style != "badge" && self.bg_entry_style != "bar" {
            self.bg_entry_style = "badge".into();
        }
        if self.game_mode_preset.trim().is_empty() {
            self.game_mode_preset = "\u{74e6}".into();
        }
    }

    pub fn save(&self) {
        let dir = data_dir();
        let _ = fs::create_dir_all(&dir);
        if let Ok(json) = serde_json::to_string_pretty(self) {
            let _ = fs::write(config_file(), json);
        }
    }

    pub fn get_saved_vol(&self, dev_id: &str, legacy_key: &str, category: &str) -> i32 {
        if !dev_id.is_empty() {
            if let Some(v) = find_ci(&self.device_volumes, dev_id) {
                return (*v).clamp(0, 100);
            }
        }
        if !legacy_key.is_empty() {
            if let Some(v) = find_ci(&self.device_volumes, legacy_key) {
                return (*v).clamp(0, 100);
            }
        }
        if category == "laptop" {
            28
        } else {
            50
        }
    }

    pub fn set_saved_vol(&mut self, dev_id: &str, legacy_key: &str, vol: i32) {
        let v = vol.clamp(0, 100);
        if !dev_id.is_empty() {
            set_ci(&mut self.device_volumes, dev_id, v);
        }
        if !legacy_key.is_empty() {
            set_ci(&mut self.device_volumes, legacy_key, v);
        }
    }

    pub fn get_saved_preset(&self, dev_id: &str, legacy_key: &str) -> String {
        if !dev_id.is_empty() {
            if let Some(p) = find_ci(&self.device_presets, dev_id) {
                if !p.is_empty() {
                    return p.clone();
                }
            }
        }
        if !legacy_key.is_empty() {
            if let Some(p) = find_ci(&self.device_presets, legacy_key) {
                if !p.is_empty() {
                    return p.clone();
                }
            }
        }
        "General".into()
    }

    pub fn set_saved_preset(&mut self, dev_id: &str, legacy_key: &str, preset: &str) {
        if !dev_id.is_empty() {
            set_ci(&mut self.device_presets, dev_id, preset.to_string());
        }
        if !legacy_key.is_empty() {
            set_ci(&mut self.device_presets, legacy_key, preset.to_string());
        }
    }
}

fn find_ci<'a, V>(map: &'a HashMap<String, V>, key: &str) -> Option<&'a V> {
    if let Some(v) = map.get(key) {
        return Some(v);
    }
    let lower = key.to_lowercase();
    for (k, v) in map {
        if k.to_lowercase() == lower {
            return Some(v);
        }
    }
    None
}

fn set_ci<V>(map: &mut HashMap<String, V>, key: &str, val: V) {
    let lower = key.to_lowercase();
    let existing = map
        .keys()
        .find(|k| k.to_lowercase() == lower)
        .cloned();
    if let Some(ek) = existing {
        map.insert(ek, val);
    } else {
        map.insert(key.to_string(), val);
    }
}
