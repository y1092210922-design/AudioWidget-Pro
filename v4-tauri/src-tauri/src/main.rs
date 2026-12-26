#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod bg_hunter;
mod config;
mod core_audio;
mod desktop_win;
mod fx_engine;
mod smtc;

use bg_hunter::{BgKillResult, BgScanResult};
use config::{log_line, AppConfig, GameCompanionApp};
use core_audio::{AppSessionInfo, AudioDeviceInfo};
use desktop_win::{PickedAppInfo, WallpaperPayload};
use fx_engine::{FxEngine, FxTuningState};
use serde::Serialize;
use smtc::MediaSourceInfo;
use std::collections::HashSet;
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};
use tauri::image::Image;
use tauri::menu::{Menu, MenuItem};
use tauri::tray::{MouseButton, MouseButtonState, TrayIconBuilder, TrayIconEvent};
use tauri::{
    AppHandle, Emitter, LogicalPosition, Manager, Position, State, WebviewWindow, WindowEvent,
};

#[derive(Serialize, Clone)]
struct WindowPosPayload {
    x: f64,
    y: f64,
}

#[derive(Serialize, Clone)]
struct FullStateSnapshot {
    config: AppConfig,
    devices: Vec<AudioDeviceInfo>,
    active_device_id: String,
    master_vol: i32,
    master_muted: bool,
    mic_muted: bool,
    fx_ready: bool,
    fx_power: bool,
    fx_preset: String,
    fx_tuning: FxTuningState,
    app_sessions: Vec<AppSessionInfo>,
    media_sources: Vec<MediaSourceInfo>,
    bg_scan: BgScanResult,
    fps_running: bool,
    fullscreen_sleeping: bool,
    toast: Option<String>,
}

#[derive(Serialize, Clone)]
struct SpectrumFrame {
    bars: Vec<f32>,
    sleeping: bool,
    active_sound: bool,
}

struct SharedEngine {
    cfg: AppConfig,
    fx: FxEngine,
    devices: Vec<AudioDeviceInfo>,
    active_device_id: String,
    desired_device_id: String,
    auto_fallback_from_id: String,
    master_vol: i32,
    master_muted: bool,
    mic_muted: bool,
    fx_power: bool,
    app_sessions: Vec<AppSessionInfo>,
    media_sources: Vec<MediaSourceInfo>,
    bg_scan: BgScanResult,
    fps_running: bool,
    fullscreen_sleeping: bool,
    last_wallpaper_sig: String,
    last_switch_at: Instant,
    last_heal_at: Instant,
    is_mini_ui: bool,
}

impl SharedEngine {
    fn new() -> Self {
        let cfg = AppConfig::load();
        let active_id = cfg.current_device_id.clone();
        let is_mini = cfg.is_mini_mode;
        let wp_sig = desktop_win::get_wallpaper_signature();
        Self {
            cfg,
            fx: FxEngine::new(),
            devices: Vec::new(),
            active_device_id: active_id.clone(),
            desired_device_id: active_id,
            auto_fallback_from_id: String::new(),
            master_vol: 50,
            master_muted: false,
            mic_muted: false,
            fx_power: true,
            app_sessions: Vec::new(),
            media_sources: Vec::new(),
            bg_scan: BgScanResult::default(),
            fps_running: false,
            fullscreen_sleeping: false,
            last_wallpaper_sig: wp_sig,
            last_switch_at: Instant::now() - Duration::from_secs(10),
            last_heal_at: Instant::now() - Duration::from_secs(10),
            is_mini_ui: is_mini,
        }
    }

    fn find_device(&self, id: &str) -> Option<AudioDeviceInfo> {
        if id.is_empty() {
            return None;
        }
        self.devices
            .iter()
            .find(|d| d.id.eq_ignore_ascii_case(id))
            .cloned()
    }

    fn find_default_device(&self) -> Option<AudioDeviceInfo> {
        if let Some(d) = self.find_device(&self.cfg.default_device_id) {
            return Some(d);
        }
        if !self.cfg.default_mode.is_empty() {
            if let Some(d) = self
                .devices
                .iter()
                .find(|d| d.legacy_key.eq_ignore_ascii_case(&self.cfg.default_mode))
            {
                return Some(d.clone());
            }
        }
        self.devices.first().cloned()
    }

    fn find_game_device(&self) -> Option<AudioDeviceInfo> {
        if let Some(d) = self.find_device(&self.cfg.game_mode_device_id) {
            return Some(d);
        }
        self.devices
            .iter()
            .find(|d| d.category == "headphone")
            .or_else(|| self.devices.first())
            .cloned()
    }

    fn effective_game_preset(&self) -> String {
        let wanted = self.cfg.game_mode_preset.trim();
        let presets = self.fx.list_presets();
        if !wanted.is_empty() {
            if let Some(p) = presets.iter().find(|p| p.name.eq_ignore_ascii_case(wanted)) {
                return p.name.clone();
            }
        }
        if let Some(p) = presets.iter().find(|p| p.name == "\u{74e6}") {
            return p.name.clone();
        }
        if let Some(p) = presets
            .iter()
            .find(|p| p.name.eq_ignore_ascii_case("Gaming"))
        {
            return p.name.clone();
        }
        if !wanted.is_empty() {
            wanted.to_string()
        } else {
            "General".into()
        }
    }

    fn switch_to_device(
        &mut self,
        dev: AudioDeviceInfo,
        silent: bool,
        force_enable_fx: bool,
        force_rebind: bool,
    ) -> Option<String> {
        self.last_switch_at = Instant::now();
        let prev = self.find_device(&self.active_device_id);
        let is_same = self.active_device_id.eq_ignore_ascii_case(&dev.id);

        if !silent {
            if let Some(p) = prev {
                if !p.id.eq_ignore_ascii_case(&dev.id) {
                    self.cfg.set_saved_vol(&p.id, &p.legacy_key, self.master_vol);
                }
            }
        }

        self.active_device_id = dev.id.clone();
        if !silent {
            self.desired_device_id = dev.id.clone();
            self.auto_fallback_from_id.clear();
        } else if self.desired_device_id.is_empty() {
            self.desired_device_id = dev.id.clone();
        }
        self.cfg.current_device_id = dev.id.clone();
        if !dev.legacy_key.is_empty() {
            self.cfg.current_mode = dev.legacy_key.clone();
        }

        let want_preset = self.cfg.get_saved_preset(&dev.id, &dev.legacy_key);
        let target_vol = self
            .cfg
            .get_saved_vol(&dev.id, &dev.legacy_key, &dev.category);
        let apply_vol = !silent && !is_same;

        if force_enable_fx && self.fx.is_ready() {
            self.fx_power = true;
        }
        if apply_vol {
            self.master_vol = target_vol;
            self.master_muted = false;
        }

        core_audio::set_device_unmuted_and_min_volume(&dev.id, 0);

        if self.fx.is_ready() && self.fx_power {
            if force_rebind {
                self.fx.notify_device_changed();
            }
            let cur_out = self.fx.get_selected_output_id();
            let need_rebind = force_rebind || !cur_out.eq_ignore_ascii_case(&dev.id);
            if need_rebind {
                self.fx
                    .switch_output_and_preset(&dev.id, &dev.friendly_name, &want_preset, true);
                core_audio::set_default_render_all_roles(&dev.id);
                // 短等待让 AudioPassthru 接管并确认落地
                std::thread::sleep(Duration::from_millis(180));
                self.fx.tick();
                if apply_vol {
                    core_audio::set_master_volume_percent(target_vol);
                }
            } else {
                self.fx.load_preset(&want_preset);
                if apply_vol {
                    core_audio::set_master_volume_percent(target_vol);
                }
            }
            log_line(&format!(
                "切换输出(DSP) -> {} ({}) | 预设={} | 重绑={}",
                dev.short_name, dev.friendly_name, want_preset, need_rebind
            ));
        } else {
            core_audio::set_default_render_all_roles(&dev.id);
            if apply_vol {
                core_audio::set_master_volume_percent(target_vol);
            }
            log_line(&format!("切换输出(直通) -> {}", dev.short_name));
        }

        self.cfg.save();

        if silent {
            None
        } else if is_same && force_rebind {
            Some(format!(
                "已强制重连 {} · {}",
                dev.short_name,
                if self.fx.is_ready() && self.fx_power {
                    want_preset
                } else {
                    "直通".into()
                }
            ))
        } else {
            let suffix = if self.fx.is_ready() && self.fx_power {
                format!(" · {}", want_preset)
            } else {
                " · 直通".into()
            };
            Some(format!(
                "已切至 {} · 音量 {}%{}",
                dev.short_name, target_vol, suffix
            ))
        }
    }

    fn trigger_game_mode(&mut self, from_auto: bool) -> String {
        let preset = self.effective_game_preset();
        let target_dev = self.find_game_device();
        if let Some(dev) = target_dev {
            self.cfg
                .set_saved_preset(&dev.id, &dev.legacy_key, &preset);
            let _ = self.switch_to_device(dev.clone(), false, true, true);
            if self.fx.is_ready() {
                self.fx.set_power(true);
                self.fx.load_preset(&preset);
                self.fx_power = true;
            }
        }
        if self.cfg.game_mode_auto_unmute_mic {
            core_audio::set_mic_muted(false);
            self.mic_muted = false;
        }
        let mut extras = Vec::new();
        if self.cfg.game_mode_clean_bg {
            let active_procs = self.active_audio_proc_set();
            let scan = bg_hunter::scan_background_residues(
                &self.cfg.bg_whitelist,
                &active_procs,
                &self.cfg.game_mode_companions,
            );
            if !scan.groups.is_empty() {
                let kr = bg_hunter::kill_all_groups(&scan.groups);
                if kr.killed_processes > 0 {
                    extras.push(format!("清后台{}MB", kr.freed_mb));
                }
            }
            self.bg_scan = bg_hunter::scan_background_residues(
                &self.cfg.bg_whitelist,
                &active_procs,
                &self.cfg.game_mode_companions,
            );
        }
        if !self.cfg.game_mode_companions.is_empty() {
            let launched = bg_hunter::launch_companions(&self.cfg.game_mode_companions);
            if !launched.is_empty() {
                extras.push(format!("已拉起 {}", launched.join("/")));
            }
        }
        let prefix = if from_auto {
            "检测到 FPS 游戏 · "
        } else {
            "游戏模式就绪 · "
        };
        if extras.is_empty() {
            format!("{}预设「{}」", prefix, preset)
        } else {
            format!("{}预设「{}」· {}", prefix, preset, extras.join(" · "))
        }
    }

    fn active_audio_proc_set(&self) -> HashSet<String> {
        self.app_sessions
            .iter()
            .filter(|a| !a.is_muted && (a.is_active || a.peak_level > 0.002))
            .map(|a| a.process_name.to_lowercase())
            .collect()
    }

    fn check_audio_link_health(&mut self) -> Option<String> {
        if !self.fx.is_ready() || !self.fx_power || self.active_device_id.is_empty() {
            return None;
        }
        if self.last_switch_at.elapsed() < Duration::from_secs(2)
            || self.last_heal_at.elapsed() < Duration::from_secs(4)
        {
            return None;
        }

        // 1) 若之前因息屏掉线被兜底切走的设备重新上线 -> 自动无缝回归
        if !self.auto_fallback_from_id.is_empty() {
            if let Some(ret) = self.find_device(&self.auto_fallback_from_id) {
                self.last_heal_at = Instant::now();
                self.auto_fallback_from_id.clear();
                let name = ret.short_name.clone();
                log_line(&format!("看门狗检测到原设备重新上线 -> 自动切回 {}", ret.friendly_name));
                self.switch_to_device(ret, true, false, true);
                return Some(format!("{} 已重新连入并自动切回", name));
            }
        }

        // 2) 检查当前选中设备是否在线
        let Some(active_dev) = self.find_device(&self.active_device_id) else {
            // 当前设备突然离线（如显示器熄屏），记住原设备并临时兜底切到可用设备
            if self.auto_fallback_from_id.is_empty() {
                self.auto_fallback_from_id = self.active_device_id.clone();
            }
            if let Some(fb) = self.find_default_device() {
                self.last_heal_at = Instant::now();
                let name = fb.short_name.clone();
                self.switch_to_device(fb, true, false, true);
                return Some(format!("原设备暂时断开，已临时切至 {}", name));
            }
            return None;
        };

        // 3) 校验 FxEngine 实际绑定输出 + Windows 默认设备是不是 FxSound 虚拟声卡
        let eng_out = self.fx.get_selected_output_id();
        let sys_def = core_audio::get_default_render_device_id();
        let fx_virt = core_audio::find_fxsound_virtual_device_id();

        let eng_mismatch = eng_out.is_empty() || !eng_out.eq_ignore_ascii_case(&active_dev.id);
        let def_stolen = !fx_virt.is_empty()
            && !sys_def.is_empty()
            && !sys_def.eq_ignore_ascii_case(&fx_virt);

        if eng_mismatch || def_stolen {
            self.last_heal_at = Instant::now();
            log_line(&format!(
                "看门狗检测到音响链路脱离(引擎错位={}, 默认口被抢={}) -> 自动重连 {}",
                eng_mismatch, def_stolen, active_dev.friendly_name
            ));
            let name = active_dev.short_name.clone();
            self.switch_to_device(active_dev.clone(), true, true, true);

            // 若仍未恢复，做一次引擎软重启复活
            let out_after = self.fx.get_selected_output_id();
            if out_after.is_empty() || !out_after.eq_ignore_ascii_case(&active_dev.id) {
                log_line("启动 FxEngine 软重启复活通道");
                self.fx.set_power(false);
                core_audio::set_default_render_all_roles(&active_dev.id);
                std::thread::sleep(Duration::from_millis(240));
                self.fx.notify_device_changed();
                self.fx.set_power(true);
                let preset = self.fx.current_preset();
                self.fx
                    .switch_output_and_preset(&active_dev.id, &active_dev.friendly_name, &preset, true);
                self.fx.tick();
            }
            return Some(format!("已自动重连 {}", name));
        }

        None
    }

    fn snapshot(&self, toast: Option<String>) -> FullStateSnapshot {
        FullStateSnapshot {
            config: self.cfg.clone(),
            devices: self.devices.clone(),
            active_device_id: self.active_device_id.clone(),
            master_vol: self.master_vol,
            master_muted: self.master_muted,
            mic_muted: self.mic_muted,
            fx_ready: self.fx.is_ready(),
            fx_power: self.fx_power && self.fx.is_ready(),
            fx_preset: self.fx.current_preset(),
            fx_tuning: self.fx.snapshot_tuning(),
            app_sessions: self.app_sessions.clone(),
            media_sources: self.media_sources.clone(),
            bg_scan: self.bg_scan.clone(),
            fps_running: self.fps_running,
            fullscreen_sleeping: self.fullscreen_sleeping,
            toast,
        }
    }
}

struct AppState(Arc<Mutex<SharedEngine>>);

fn logical_window_pos(win: &WebviewWindow) -> (f64, f64) {
    let sf = win.scale_factor().unwrap_or(1.0);
    if let Ok(pos) = win.outer_position() {
        (pos.x as f64 / sf, pos.y as f64 / sf)
    } else {
        (0.0, 0.0)
    }
}

fn dock_right_position(win: &WebviewWindow) -> (f64, f64) {
    let sf = win.scale_factor().unwrap_or(1.0);
    #[cfg(target_os = "windows")]
    let (pw, _ph) = desktop_win::get_primary_screen_physical();
    #[cfg(not(target_os = "windows"))]
    let (pw, _ph) = (1920, 1080);

    let sw = pw as f64 / sf;
    let x = (sw - 328.0 - 8.0).max(12.0);
    let y = 16.0;
    let _ = win.set_position(Position::Logical(LogicalPosition::new(x, y)));
    (x, y)
}

// ============================================================
// Tauri Commands（前端全量交互入口）
// ============================================================

#[tauri::command]
fn get_initial_state(state: State<AppState>) -> FullStateSnapshot {
    let s = state.0.lock().unwrap();
    s.snapshot(None)
}

#[tauri::command]
fn get_wallpaper_payload(window: WebviewWindow) -> WallpaperPayload {
    let sf = window.scale_factor().unwrap_or(1.0);
    let (wx, wy) = logical_window_pos(&window);
    desktop_win::load_wallpaper_payload(sf, wx, wy)
}

#[tauri::command]
fn switch_device(
    state: State<AppState>,
    device_id: String,
    force_rebind: bool,
) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    s.devices = core_audio::list_real_render_devices();
    let toast = if let Some(dev) = s.find_device(&device_id) {
        let same = s.active_device_id.eq_ignore_ascii_case(&dev.id);
        s.switch_to_device(dev, false, false, force_rebind || same)
    } else {
        Some("未找到该输出设备".into())
    };
    s.snapshot(toast)
}

#[tauri::command]
fn cycle_next_device(state: State<AppState>) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    s.devices = core_audio::list_real_render_devices();
    let toast = if !s.devices.is_empty() {
        let cur_idx = s
            .devices
            .iter()
            .position(|d| d.id.eq_ignore_ascii_case(&s.active_device_id))
            .unwrap_or(0);
        let next = s.devices[(cur_idx + 1) % s.devices.len()].clone();
        s.switch_to_device(next, false, false, true)
    } else {
        None
    };
    s.snapshot(toast)
}

#[tauri::command]
fn set_default_device(state: State<AppState>, device_id: String) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    let toast = if let Some(dev) = s.find_device(&device_id) {
        s.cfg.default_device_id = dev.id.clone();
        if !dev.legacy_key.is_empty() {
            s.cfg.default_mode = dev.legacy_key.clone();
        }
        s.cfg.save();
        Some(format!("开机默认输出已设为：{}", dev.short_name))
    } else {
        None
    };
    s.snapshot(toast)
}

#[tauri::command]
fn set_master_volume(state: State<AppState>, percent: i32, save: bool) -> FullStateSnapshot {
    let p = percent.clamp(0, 100);
    core_audio::set_master_volume_percent(p);
    let mut s = state.0.lock().unwrap();
    s.master_vol = p;
    s.master_muted = p == 0;
    if save {
        if let Some(dev) = s.find_device(&s.active_device_id) {
            s.cfg.set_saved_vol(&dev.id, &dev.legacy_key, p);
            s.cfg.save();
        }
    }
    s.snapshot(None)
}

#[tauri::command]
fn toggle_master_mute(state: State<AppState>) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    let next = !s.master_muted;
    core_audio::set_master_muted(next);
    s.master_muted = next;
    s.snapshot(Some(if next {
        "已一键静音".into()
    } else {
        "已恢复声音".into()
    }))
}

#[tauri::command]
fn toggle_mic_mute(state: State<AppState>) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    let next = !s.mic_muted;
    core_audio::set_mic_muted(next);
    s.mic_muted = next;
    s.snapshot(Some(if next {
        "麦克风已静音".into()
    } else {
        "麦克风已开启".into()
    }))
}

#[tauri::command]
fn set_app_session_volume(
    state: State<AppState>,
    process_name: String,
    process_id: u32,
    volume: Option<i32>,
    mute: Option<bool>,
) -> FullStateSnapshot {
    core_audio::set_app_volume(&process_name, process_id, volume, mute);
    let mut s = state.0.lock().unwrap();
    for app in &mut s.app_sessions {
        if app.process_name.eq_ignore_ascii_case(&process_name) || app.process_id == process_id {
            if let Some(v) = volume {
                app.volume_percent = v.clamp(0, 100);
                if v > 0 && mute.is_none() {
                    app.is_muted = false;
                }
            }
            if let Some(m) = mute {
                app.is_muted = m;
            }
        }
    }
    s.snapshot(None)
}

#[tauri::command]
fn toggle_fx_power(state: State<AppState>) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    let toast = if !s.fx.is_ready() {
        Some("未安装虚拟声卡驱动，当前为纯净直通模式".into())
    } else {
        let next = !s.fx_power;
        s.fx_power = next;
        s.fx.set_power(next);
        if next {
            if let Some(dev) = s.find_device(&s.active_device_id) {
                let p = s.cfg.get_saved_preset(&dev.id, &dev.legacy_key);
                s.fx.switch_output_and_preset(&dev.id, &dev.friendly_name, &p, true);
                core_audio::set_default_render_all_roles(&dev.id);
            }
            Some("已开启内置原生音效引擎".into())
        } else {
            if let Some(dev) = s.find_device(&s.active_device_id) {
                core_audio::set_default_render_all_roles(&dev.id);
            }
            Some("已切为直通关闭（零开销）".into())
        }
    };
    s.snapshot(toast)
}

#[tauri::command]
fn select_fx_preset(state: State<AppState>, preset_name: String) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    let toast = if !s.fx.is_ready() {
        Some("当前为直通模式，安装驱动后可切换内置预设".into())
    } else {
        if !s.fx_power {
            s.fx_power = true;
            s.fx.set_power(true);
        }
        if s.fx.load_preset(&preset_name) {
            if let Some(dev) = s.find_device(&s.active_device_id) {
                s.cfg.set_saved_preset(&dev.id, &dev.legacy_key, &preset_name);
                s.cfg.save();
            }
            Some(format!("已切换音效预设「{}」", preset_name))
        } else {
            Some(format!("未能加载预设「{}」", preset_name))
        }
    };
    s.snapshot(toast)
}

#[tauri::command]
fn set_fx_effect(state: State<AppState>, index: i32, value: f32) -> FxTuningState {
    let s = state.0.lock().unwrap();
    s.fx.set_effect(index, value);
    s.fx.snapshot_tuning()
}

#[tauri::command]
fn set_fx_eq_gain(state: State<AppState>, band: i32, db: f32) -> FxTuningState {
    let s = state.0.lock().unwrap();
    s.fx.set_eq_gain(band, db);
    s.fx.snapshot_tuning()
}

#[tauri::command]
fn reset_fx_flat(state: State<AppState>, all: bool) -> FullStateSnapshot {
    let s = state.0.lock().unwrap();
    if all {
        s.fx.reset_all_flat();
    } else {
        s.fx.reset_eq_flat();
    }
    s.snapshot(Some(if all {
        "已重置全部参数与 EQ 为平直起点".into()
    } else {
        "已将 10 段 EQ 归零平直".into()
    }))
}

#[tauri::command]
fn save_fx_preset(state: State<AppState>, name: String) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    let toast = match s.fx.save_preset(&name) {
        Ok(saved) => {
            if let Some(dev) = s.find_device(&s.active_device_id) {
                s.cfg.set_saved_preset(&dev.id, &dev.legacy_key, &saved);
                s.cfg.save();
            }
            Some(format!("已保存自定义预设「{}」", saved))
        }
        Err(e) => Some(e),
    };
    s.snapshot(toast)
}

#[tauri::command]
fn delete_fx_preset(state: State<AppState>, name: String) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    let toast = if s.fx.delete_user_preset(&name) {
        if s.cfg.game_mode_preset.eq_ignore_ascii_case(&name) {
            s.cfg.game_mode_preset = "\u{74e6}".into();
            s.cfg.save();
        }
        Some(format!("已删除自建预设「{}」", name))
    } else {
        Some("内置预设受保护不可删除".into())
    };
    s.snapshot(toast)
}

#[tauri::command]
fn trigger_game_mode(state: State<AppState>) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    let toast = s.trigger_game_mode(false);
    s.snapshot(Some(toast))
}

#[tauri::command]
fn update_game_config(
    state: State<AppState>,
    preset: Option<String>,
    device_id: Option<String>,
    auto_valorant: Option<bool>,
    auto_unmute_mic: Option<bool>,
    clean_bg: Option<bool>,
    close_companions_on_exit: Option<bool>,
) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    if let Some(p) = preset {
        s.cfg.game_mode_preset = p;
    }
    if let Some(d) = device_id {
        s.cfg.game_mode_device_id = d;
    }
    if let Some(a) = auto_valorant {
        s.cfg.auto_valorant = a;
    }
    if let Some(m) = auto_unmute_mic {
        s.cfg.game_mode_auto_unmute_mic = m;
    }
    if let Some(c) = clean_bg {
        s.cfg.game_mode_clean_bg = c;
    }
    if let Some(e) = close_companions_on_exit {
        s.cfg.game_mode_close_companions_on_exit = e;
    }
    s.cfg.save();
    s.snapshot(None)
}

#[tauri::command]
fn pick_and_add_game_companion(state: State<AppState>) -> FullStateSnapshot {
    let picked: Option<PickedAppInfo> = {
        #[cfg(target_os = "windows")]
        {
            desktop_win::pick_companion_exe()
        }
        #[cfg(not(target_os = "windows"))]
        {
            None
        }
    };
    let mut s = state.0.lock().unwrap();
    let toast = if let Some(info) = picked {
        let exists = s
            .cfg
            .game_mode_companions
            .iter()
            .any(|c| c.exe_path.eq_ignore_ascii_case(&info.exe_path));
        if !exists {
            s.cfg.game_mode_companions.push(GameCompanionApp {
                name: info.name.clone(),
                exe_path: info.exe_path,
                process_name: info.process_name,
            });
            s.cfg.save();
            Some(format!("已添加游戏伴侣：{}", info.name))
        } else {
            Some(format!("伴侣 {} 已在列表中", info.name))
        }
    } else {
        None
    };
    s.snapshot(toast)
}

#[tauri::command]
fn remove_game_companion(state: State<AppState>, exe_path: String) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    s.cfg
        .game_mode_companions
        .retain(|c| !c.exe_path.eq_ignore_ascii_case(&exe_path));
    s.cfg.save();
    s.snapshot(Some("已移除游戏伴侣".into()))
}

#[tauri::command]
async fn media_action(
    state: State<'_, AppState>,
    session_id: String,
    action: String,
) -> Result<FullStateSnapshot, String> {
    let shared = state.0.clone();
    tauri::async_runtime::spawn_blocking(move || {
        core_audio::ensure_com();
        match action.as_str() {
            "next" => smtc::skip_next(&session_id),
            _ => smtc::toggle_play_pause(&session_id),
        }
        std::thread::sleep(Duration::from_millis(180));
        let mut s = shared.lock().unwrap();
        s.app_sessions = core_audio::get_app_audio_sessions();
        s.media_sources = smtc::get_merged_media_sources(&s.app_sessions);
        s.snapshot(None)
    })
    .await
    .map_err(|e| e.to_string())
}

#[tauri::command]
fn rescan_bg(state: State<AppState>) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    let active_procs = s.active_audio_proc_set();
    s.bg_scan = bg_hunter::scan_background_residues(
        &s.cfg.bg_whitelist,
        &active_procs,
        &s.cfg.game_mode_companions,
    );
    s.snapshot(None)
}

#[tauri::command]
fn kill_bg_group(state: State<AppState>, key: String) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    let target = s
        .bg_scan
        .groups
        .iter()
        .find(|g| g.key.eq_ignore_ascii_case(&key))
        .cloned();
    let toast = if let Some(g) = target {
        let kr = bg_hunter::kill_group(&g);
        let active_procs = s.active_audio_proc_set();
        s.bg_scan = bg_hunter::scan_background_residues(
            &s.cfg.bg_whitelist,
            &active_procs,
            &s.cfg.game_mode_companions,
        );
        if kr.killed_processes > 0 {
            Some(format!("已清理 {}（释放 {} MB）", g.display_name, kr.freed_mb))
        } else if kr.skipped_admin > 0 {
            Some(format!("{} 需要管理员权限，已跳过", g.display_name))
        } else {
            Some(format!("{} 已退出", g.display_name))
        }
    } else {
        None
    };
    s.snapshot(toast)
}

#[tauri::command]
fn kill_all_bg(state: State<AppState>) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    let groups = s.bg_scan.groups.clone();
    let toast = if groups.is_empty() {
        Some("当前后台干干净净，无残留缓存".into())
    } else {
        let kr: BgKillResult = bg_hunter::kill_all_groups(&groups);
        let active_procs = s.active_audio_proc_set();
        s.bg_scan = bg_hunter::scan_background_residues(
            &s.cfg.bg_whitelist,
            &active_procs,
            &s.cfg.game_mode_companions,
        );
        if kr.killed_processes > 0 {
            Some(format!(
                "已清理 {} 组残留（{} 进程，释放 {} MB）",
                kr.killed_groups, kr.killed_processes, kr.freed_mb
            ))
        } else if kr.skipped_admin > 0 {
            Some("残留进程均需提权，已安全跳过".into())
        } else {
            Some("后台已清空".into())
        }
    };
    s.snapshot(toast)
}

#[tauri::command]
fn add_bg_whitelist(state: State<AppState>, key: String) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    let k = key.trim().to_lowercase();
    if !k.is_empty() && !s.cfg.bg_whitelist.iter().any(|x| x.eq_ignore_ascii_case(&k)) {
        s.cfg.bg_whitelist.push(k.clone());
        s.cfg.save();
    }
    let active_procs = s.active_audio_proc_set();
    s.bg_scan = bg_hunter::scan_background_residues(
        &s.cfg.bg_whitelist,
        &active_procs,
        &s.cfg.game_mode_companions,
    );
    s.snapshot(Some(format!("已将 {} 加入永久免杀白名单", k)))
}

#[tauri::command]
fn remove_bg_whitelist(state: State<AppState>, key: String) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    s.cfg.bg_whitelist.retain(|x| !x.eq_ignore_ascii_case(&key));
    s.cfg.save();
    let active_procs = s.active_audio_proc_set();
    s.bg_scan = bg_hunter::scan_background_residues(
        &s.cfg.bg_whitelist,
        &active_procs,
        &s.cfg.game_mode_companions,
    );
    s.snapshot(Some(format!("已移出白名单：{}", key)))
}

#[tauri::command]
fn update_appearance(
    window: WebviewWindow,
    state: State<AppState>,
    base_theme: Option<String>,
    accent_mode: Option<String>,
    master_swatch_index: Option<i32>,
    wallpaper_swatch_index: Option<i32>,
    bg_opacity: Option<f64>,
    bg_blur: Option<f64>,
    bg_refract: Option<f64>,
    bg_entry_style: Option<String>,
    top_most: Option<bool>,
    is_mini_mode: Option<bool>,
) -> FullStateSnapshot {
    let mut s = state.0.lock().unwrap();
    if let Some(bt) = base_theme {
        s.cfg.base_theme = bt.clone();
        s.cfg.skin = bt;
    }
    if let Some(am) = accent_mode {
        s.cfg.accent_mode = am;
    }
    if let Some(mi) = master_swatch_index {
        s.cfg.master_swatch_index = mi.clamp(0, 4);
    }
    if let Some(wi) = wallpaper_swatch_index {
        s.cfg.wallpaper_swatch_index = wi.clamp(0, 3);
    }
    if let Some(op) = bg_opacity {
        s.cfg.bg_opacity = op.clamp(0.0, 1.0);
    }
    if let Some(bl) = bg_blur {
        s.cfg.bg_blur = bl.clamp(0.0, 1.0);
    }
    if let Some(rf) = bg_refract {
        s.cfg.bg_refract = rf.clamp(0.0, 1.0);
    }
    if let Some(st) = bg_entry_style {
        if st == "badge" || st == "bar" {
            s.cfg.bg_entry_style = st;
        }
    }
    if let Some(tm) = top_most {
        s.cfg.top_most = tm;
        #[cfg(target_os = "windows")]
        if let Ok(hwnd) = window.hwnd() {
            desktop_win::set_pin_to_desktop(hwnd.0 as isize, !tm);
        }
    }
    if let Some(mm) = is_mini_mode {
        s.cfg.is_mini_mode = mm;
        s.is_mini_ui = mm;
    }
    s.cfg.save();
    s.snapshot(None)
}

#[tauri::command]
fn set_text_input_mode(window: WebviewWindow, allow: bool) {
    #[cfg(target_os = "windows")]
    if let Ok(hwnd) = window.hwnd() {
        desktop_win::set_allow_text_input(hwnd.0 as isize, allow);
    }
}

#[tauri::command]
fn update_card_hit_rect(
    window: WebviewWindow,
    left: f64,
    top: f64,
    right: f64,
    bottom: f64,
) {
    let sf = window.scale_factor().unwrap_or(1.0);
    desktop_win::update_hit_rect(left, top, right, bottom, sf);
}

#[tauri::command]
fn snap_to_screen_edge(
    window: WebviewWindow,
    state: State<AppState>,
    card_left: f64,
    card_top: f64,
    card_w: f64,
    card_h: f64,
) -> WindowPosPayload {
    let sf = window.scale_factor().unwrap_or(1.0);
    #[cfg(target_os = "windows")]
    let (pw, ph) = desktop_win::get_primary_screen_physical();
    #[cfg(not(target_os = "windows"))]
    let (pw, ph) = (1920, 1080);

    let sw = pw as f64 / sf;
    let sh = (ph as f64 / sf) - 48.0;
    let (x, y) = logical_window_pos(&window);

    let vis_w = card_w.max(100.0);
    let vis_h = card_h.max(40.0);
    let mut vx = x + card_left;
    let mut vy = y + card_top;
    let thresh = 24.0;

    if vx.abs() <= thresh {
        vx = 10.0;
    } else if ((vx + vis_w) - sw).abs() <= thresh {
        vx = sw - vis_w - 10.0;
    }
    if vy.abs() <= thresh {
        vy = 10.0;
    } else if ((vy + vis_h) - sh).abs() <= thresh {
        vy = sh - vis_h - 10.0;
    }

    vx = vx.clamp(4.0, (sw - vis_w - 4.0).max(4.0));
    vy = vy.clamp(4.0, (sh - vis_h - 4.0).max(4.0));

    let nx = vx - card_left;
    let ny = vy - card_top;
    let _ = window.set_position(Position::Logical(LogicalPosition::new(nx, ny)));

    #[cfg(target_os = "windows")]
    if let Ok(hwnd) = window.hwnd() {
        desktop_win::send_to_bottom(hwnd.0 as isize);
    }

    if let Ok(mut s) = state.0.lock() {
        s.cfg.has_position = true;
        s.cfg.x = nx;
        s.cfg.y = ny;
        s.cfg.save();
    }
    WindowPosPayload { x: nx, y: ny }
}

#[tauri::command]
fn dock_to_right(window: WebviewWindow, state: State<AppState>) -> WindowPosPayload {
    let (x, y) = dock_right_position(&window);
    if let Ok(mut s) = state.0.lock() {
        s.cfg.has_position = true;
        s.cfg.x = x;
        s.cfg.y = y;
        s.cfg.save();
    }
    WindowPosPayload { x, y }
}

#[tauri::command]
fn exit_app(app: AppHandle, state: State<AppState>) {
    if let Ok(mut s) = state.0.lock() {
        s.fx.shutdown();
    }
    app.exit(0);
}

fn create_tray_rgba() -> Vec<u8> {
    let size = 32usize;
    let mut buf = vec![0u8; size * size * 4];
    for y in 0..size {
        for x in 0..size {
            let dx = x as f32 - 15.5;
            let dy = y as f32 - 15.5;
            let dist = (dx * dx + dy * dy).sqrt();
            let idx = (y * size + x) * 4;
            if dist <= 13.5 {
                let t = y as f32 / 31.0;
                let mut r = (232.0 - t * 24.0) as u8;
                let mut g = (244.0 - t * 20.0) as u8;
                let mut b = (255.0 - t * 8.0) as u8;
                let bar1 = (x >= 9 && x <= 11) && (y >= 13 && y <= 20);
                let bar2 = (x >= 15 && x <= 17) && (y >= 9 && y <= 23);
                let bar3 = (x >= 21 && x <= 23) && (y >= 12 && y <= 20);
                if bar1 || bar2 || bar3 {
                    r = 18;
                    g = 24;
                    b = 38;
                }
                let aa = if dist > 12.5 {
                    ((13.5 - dist).clamp(0.0, 1.0) * 255.0) as u8
                } else {
                    255
                };
                buf[idx] = r;
                buf[idx + 1] = g;
                buf[idx + 2] = b;
                buf[idx + 3] = aa;
            }
        }
    }
    buf
}

fn start_background_workers(app: AppHandle, shared: Arc<Mutex<SharedEngine>>) {
    // 1) 120ms FxEngine 状态机驱动 + 60ms 真实 FFT 频谱（暂停/Mini/全屏自动休眠）
    let app_spec = app.clone();
    let shared_spec = shared.clone();
    std::thread::spawn(move || {
        let mut tick_count: u64 = 0;
        let mut phase: f32 = 0.0;
        loop {
            let (is_mini, sleeping, fx_ready, fx_power, has_playing_media) = {
                let s = shared_spec.lock().unwrap();
                if tick_count % 2 == 0 {
                    s.fx.tick();
                }
                let playing = s
                    .media_sources
                    .iter()
                    .any(|m| m.is_playing && !m.is_muted);
                (
                    s.is_mini_ui,
                    s.fullscreen_sleeping,
                    s.fx.is_ready(),
                    s.fx_power,
                    playing,
                )
            };
            tick_count = tick_count.wrapping_add(1);

            if !is_mini && !sleeping && has_playing_media {
                let mut bars = vec![2.0f32; 20];
                let mut active = false;
                if fx_ready && fx_power {
                    let fft_opt = { shared_spec.lock().unwrap().fx.get_spectrum_10() };
                    if let Some(fft10) = fft_opt {
                        let max_v = fft10
                            .iter()
                            .copied()
                            .filter(|v| v.is_finite() && *v > 0.0)
                            .fold(0.0f32, f32::max);
                        if max_v > 0.002 {
                            active = true;
                            for i in 0..20 {
                                let bpos = (i as f32) * 9.0 / 19.0;
                                let b0 = bpos.floor() as usize;
                                let b1 = (b0 + 1).min(9);
                                let frac = bpos - (b0 as f32);
                                let val = (fft10[b0] * (1.0 - frac) + fft10[b1] * frac).clamp(0.0, 1.0);
                                bars[i] = (2.4 + val.sqrt() * 13.6).clamp(2.0, 16.0);
                            }
                        }
                    }
                }
                if !active {
                    let pk = core_audio::get_master_peak();
                    if pk > 0.01 {
                        active = true;
                        phase += 0.28;
                        for i in 0..20 {
                            let norm = i as f32 / 19.0;
                            let env = (norm * std::f32::consts::PI).sin() * 0.65 + 0.35;
                            let wave = 0.55
                                + 0.45
                                    * ((phase + i as f32 * 0.52).sin()
                                        * (phase * 0.63 + i as f32 * 0.28).cos())
                                        .abs();
                            bars[i] = (2.4 + pk.sqrt() * 14.0 * env * wave).clamp(2.0, 16.0);
                        }
                    }
                }
                if let Some(w) = app_spec.get_webview_window("main") {
                    let _ = w.emit(
                        "spectrum-frame",
                        SpectrumFrame {
                            bars,
                            sleeping: false,
                            active_sound: active,
                        },
                    );
                }
                std::thread::sleep(Duration::from_millis(55));
            } else {
                // 静默 / 暂停 / 悬浮岛 / 全屏游戏自动降频，极低开销
                std::thread::sleep(Duration::from_millis(120));
            }
        }
    });

    // 2) 2 秒核心同步线程：音量/麦同步 + 设备与链路看门狗 + 唤醒自愈 + SMTC + FPS 游戏自动联动 + 换壁纸热更新 + 10 秒后台只读巡检
    let app_sync = app.clone();
    let shared_sync = shared.clone();
    std::thread::spawn(move || {
        let mut cycle: u64 = 0;
        let mut was_fullscreen = false;
        loop {
            std::thread::sleep(Duration::from_secs(2));
            cycle += 1;

            let full_now = bg_hunter::is_fullscreen_game_running();
            if full_now && !was_fullscreen {
                if let Some(w) = app_sync.get_webview_window("main") {
                    #[cfg(target_os = "windows")]
                    if let Ok(hwnd) = w.hwnd() {
                        desktop_win::send_to_bottom(hwnd.0 as isize);
                    }
                }
            }
            was_fullscreen = full_now;

            let (vol, muted) = core_audio::get_master_volume_and_mute();
            let mic_muted = core_audio::get_mic_muted();
            let sessions = core_audio::get_app_audio_sessions();
            let media = smtc::get_merged_media_sources(&sessions);
            let devices = core_audio::list_real_render_devices();
            let wake_flag = desktop_win::take_wake_heal_flag();

            let mut toast_msg: Option<String> = None;
            let mut wp_changed = false;

            {
                let mut s = shared_sync.lock().unwrap();
                s.fullscreen_sleeping = full_now;
                s.master_vol = vol;
                s.master_muted = muted;
                s.mic_muted = mic_muted;
                s.app_sessions = sessions;
                s.media_sources = media;
                s.devices = devices;

                // 收到系统睡眠唤醒 / 显示器亮屏事件 -> 强制重握当前音响
                if wake_flag {
                    log_line("收到系统唤醒/显示器状态变更事件 -> 触发音响通道重握");
                    s.fx.notify_device_changed();
                    let target_id = if !s.auto_fallback_from_id.is_empty() {
                        s.auto_fallback_from_id.clone()
                    } else if !s.desired_device_id.is_empty() {
                        s.desired_device_id.clone()
                    } else {
                        s.active_device_id.clone()
                    };
                    if let Some(dev) = s.find_device(&target_id) {
                        s.auto_fallback_from_id.clear();
                        let nm = dev.short_name.clone();
                        s.switch_to_device(dev, true, false, true);
                        toast_msg = Some(format!("唤醒自动重连 {}", nm));
                    }
                } else if let Some(msg) = s.check_audio_link_health() {
                    toast_msg = Some(msg);
                }

                // 每 4 秒检查壁纸更新与 FPS 游戏自动联动
                if cycle % 2 == 0 {
                    let sig = desktop_win::get_wallpaper_signature();
                    if !sig.is_empty() && sig != s.last_wallpaper_sig {
                        s.last_wallpaper_sig = sig;
                        wp_changed = true;
                        toast_msg = Some("检测到壁纸更换，已自动刷新玻璃折射与主题色".into());
                    }

                    let fps_now = bg_hunter::is_fps_game_running();
                    if fps_now != s.fps_running {
                        s.fps_running = fps_now;
                        if s.cfg.auto_valorant {
                            if fps_now {
                                log_line("检测到 FPS 游戏启动 -> 自动切入游戏模式");
                                toast_msg = Some(s.trigger_game_mode(true));
                            } else {
                                if let Some(def) = s.find_default_device() {
                                    log_line(&format!("FPS 游戏退出 -> 恢复默认输出 {}", def.friendly_name));
                                    toast_msg = s.switch_to_device(def, false, false, true);
                                }
                                if s.cfg.game_mode_close_companions_on_exit
                                    && !s.cfg.game_mode_companions.is_empty()
                                {
                                    bg_hunter::close_companions(&s.cfg.game_mode_companions);
                                }
                            }
                        }
                    }
                }

                // 每 10 秒做一次纯只读后台残留巡检（全屏游戏自动休眠）
                if !full_now && (cycle == 1 || cycle % 5 == 0) {
                    let active_procs = s.active_audio_proc_set();
                    s.bg_scan = bg_hunter::scan_background_residues(
                        &s.cfg.bg_whitelist,
                        &active_procs,
                        &s.cfg.game_mode_companions,
                    );
                }

                let snap = s.snapshot(toast_msg.clone());
                if let Some(w) = app_sync.get_webview_window("main") {
                    let _ = w.emit("state-sync", snap);
                }
            }

            if wp_changed {
                if let Some(w) = app_sync.get_webview_window("main") {
                    let sf = w.scale_factor().unwrap_or(1.0);
                    let (wx, wy) = logical_window_pos(&w);
                    let payload = desktop_win::load_wallpaper_payload(sf, wx, wy);
                    let _ = w.emit("wallpaper-updated", payload);
                }
            }

            // 启动 6 秒后整理一次进程工作集
            if cycle == 3 {
                #[cfg(target_os = "windows")]
                desktop_win::trim_working_set();
            }
        }
    });
}

fn main() {
    log_line("===== AudioWidget Pro v4.0 (Tauri 2.0 + Rust 原生引擎) 启动 =====");
    let shared = Arc::new(Mutex::new(SharedEngine::new()));

    let shared_setup = shared.clone();
    let shared_exit = shared.clone();

    tauri::Builder::default()
        .manage(AppState(shared))
        .setup(move |app| {
            let (has_pos, cfg_x, cfg_y, top_most) = {
                let s = shared_setup.lock().unwrap();
                (s.cfg.has_position, s.cfg.x, s.cfg.y, s.cfg.top_most)
            };

            if let Some(win) = app.get_webview_window("main") {
                if has_pos {
                    let _ = win.set_position(Position::Logical(LogicalPosition::new(cfg_x, cfg_y)));
                } else {
                    dock_right_position(&win);
                }

                let win_for_evt = win.clone();
                win.on_window_event(move |event| {
                    if let WindowEvent::Moved(phys) = event {
                        let sf = win_for_evt.scale_factor().unwrap_or(1.0);
                        let payload = WindowPosPayload {
                            x: phys.x as f64 / sf,
                            y: phys.y as f64 / sf,
                        };
                        let _ = win_for_evt.emit("window-moved", payload);
                    }
                });

                let _ = win.show();
                #[cfg(target_os = "windows")]
                if let Ok(hwnd) = win.hwnd() {
                    let sf = win.scale_factor().unwrap_or(1.0);
                    desktop_win::install_desktop_pin(hwnd.0 as isize, !top_most);
                    desktop_win::start_hit_test_guard(hwnd.0 as isize, sf);
                }
            }

            // 独立 MTA 线程异步完成初始化（绝不持锁调耗时的 CoreAudio/SMTC，彻底避免阻塞主 UI 线程！）
            let app_boot = app.handle().clone();
            let shared_boot = shared_setup.clone();
            std::thread::spawn(move || {
                core_audio::ensure_com();
                let (v, m) = core_audio::get_master_volume_and_mute();
                let mic_muted = core_audio::get_mic_muted();
                let devices = core_audio::list_real_render_devices();

                // 阶段 1：快速初始化 FxEngine 与默认输出，立刻释放锁并推给前端
                let snap1 = {
                    let mut s = shared_boot.lock().unwrap();
                    s.master_vol = v;
                    s.master_muted = m;
                    s.mic_muted = mic_muted;
                    s.devices = devices;
                    let fx_ok = s.fx.initialize();
                    s.fx_power = fx_ok;
                    if let Some(def) = s.find_default_device() {
                        if s.cfg.default_device_id.is_empty() {
                            s.cfg.default_device_id = def.id.clone();
                            s.cfg.save();
                        }
                        s.switch_to_device(def, true, false, false);
                    }
                    s.snapshot(None)
                };
                if let Some(w) = app_boot.get_webview_window("main") {
                    let _ = w.emit("state-sync", snap1);
                }

                // 阶段 2：无锁采集分应用音频会话与 SMTC 媒体源（带 1.2s 超时保护）
                let sessions = core_audio::get_app_audio_sessions();
                let media = smtc::get_merged_media_sources(&sessions);
                let snap2 = {
                    let mut s = shared_boot.lock().unwrap();
                    s.app_sessions = sessions;
                    s.media_sources = media;
                    s.snapshot(None)
                };
                if let Some(w) = app_boot.get_webview_window("main") {
                    let _ = w.emit("state-sync", snap2);
                }
                log_line("v4.0 全套引擎初始化完成，后台守护线程上线");
                start_background_workers(app_boot, shared_boot);
            });

            // 系统托盘菜单
            let toggle_mini = MenuItem::with_id(
                app,
                "toggle_mini",
                "切换袖珍悬浮岛 / 完整卡片",
                true,
                None::<&str>,
            )?;
            let game_mode =
                MenuItem::with_id(app, "game_mode", "一键进入游戏模式", true, None::<&str>)?;
            let reload_wp = MenuItem::with_id(
                app,
                "reload_wp",
                "重新提取壁纸底图与主题色",
                true,
                None::<&str>,
            )?;
            let dock_right =
                MenuItem::with_id(app, "dock_right", "贴回屏幕右上角", true, None::<&str>)?;
            let quit = MenuItem::with_id(app, "quit", "退出 AudioWidget Pro v4", true, None::<&str>)?;
            let menu = Menu::with_items(
                app,
                &[&toggle_mini, &game_mode, &reload_wp, &dock_right, &quit],
            )?;

            let icon = Image::new_owned(create_tray_rgba(), 32, 32);
            let shared_tray = shared_exit.clone();
            let _tray = TrayIconBuilder::new()
                .icon(icon)
                .tooltip("AudioWidget Pro v4.0 · Tauri 液态玻璃音频中控")
                .menu(&menu)
                .on_menu_event(move |app, event| match event.id.as_ref() {
                    "toggle_mini" => {
                        if let Some(w) = app.get_webview_window("main") {
                            let _ = w.emit("tray-toggle-mini", ());
                        }
                    }
                    "game_mode" => {
                        let snap = {
                            let mut s = shared_tray.lock().unwrap();
                            let t = s.trigger_game_mode(false);
                            s.snapshot(Some(t))
                        };
                        if let Some(w) = app.get_webview_window("main") {
                            let _ = w.emit("state-sync", snap);
                        }
                    }
                    "reload_wp" => {
                        if let Some(w) = app.get_webview_window("main") {
                            let sf = w.scale_factor().unwrap_or(1.0);
                            let (wx, wy) = logical_window_pos(&w);
                            let payload = desktop_win::load_wallpaper_payload(sf, wx, wy);
                            let _ = w.emit("wallpaper-updated", payload);
                        }
                    }
                    "dock_right" => {
                        if let Some(w) = app.get_webview_window("main") {
                            let (x, y) = dock_right_position(&w);
                            let _ = w.emit("window-moved", WindowPosPayload { x, y });
                        }
                    }
                    "quit" => {
                        if let Ok(mut s) = shared_tray.lock() {
                            s.fx.shutdown();
                        }
                        app.exit(0);
                    }
                    _ => {}
                })
                .on_tray_icon_event(|tray, event| {
                    if let TrayIconEvent::Click {
                        button: MouseButton::Left,
                        button_state: MouseButtonState::Up,
                        ..
                    } = event
                    {
                        if let Some(w) = tray.app_handle().get_webview_window("main") {
                            let _ = w.emit("tray-toggle-mini", ());
                        }
                    }
                })
                .build(app)?;

            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            get_initial_state,
            get_wallpaper_payload,
            switch_device,
            cycle_next_device,
            set_default_device,
            set_master_volume,
            toggle_master_mute,
            toggle_mic_mute,
            set_app_session_volume,
            toggle_fx_power,
            select_fx_preset,
            set_fx_effect,
            set_fx_eq_gain,
            reset_fx_flat,
            save_fx_preset,
            delete_fx_preset,
            trigger_game_mode,
            update_game_config,
            pick_and_add_game_companion,
            remove_game_companion,
            media_action,
            rescan_bg,
            kill_bg_group,
            kill_all_bg,
            add_bg_whitelist,
            remove_bg_whitelist,
            update_appearance,
            set_text_input_mode,
            update_card_hit_rect,
            snap_to_screen_edge,
            dock_to_right,
            exit_app
        ])
        .run(tauri::generate_context!())
        .expect("error while running AudioWidget Pro v4");
}
