use crate::core_audio::AppSessionInfo;
use base64::Engine;
use serde::Serialize;
use std::collections::{HashMap, HashSet};
use std::sync::{mpsc, Mutex};
use std::time::Duration;

#[cfg(target_os = "windows")]
use windows::Media::Control::{
    GlobalSystemMediaTransportControlsSessionManager,
    GlobalSystemMediaTransportControlsSessionMediaProperties,
    GlobalSystemMediaTransportControlsSessionPlaybackStatus,
};
#[cfg(target_os = "windows")]
use windows::Storage::Streams::DataReader;
#[cfg(target_os = "windows")]
use windows::Win32::System::Com::{CoInitializeEx, COINIT_MULTITHREADED};
#[cfg(target_os = "windows")]
use windows::Win32::UI::Input::KeyboardAndMouse::{
    keybd_event, KEYEVENTF_KEYUP, VK_MEDIA_NEXT_TRACK, VK_MEDIA_PLAY_PAUSE,
};

#[derive(Debug, Clone, Serialize)]
pub struct MediaSourceInfo {
    pub session_id: String,
    pub title: String,
    pub artist: String,
    pub source_app: String,
    pub is_playing: bool,
    pub is_muted: bool,
    pub is_fallback_audio: bool,
    pub process_name: String,
    pub icon_kind: String, // music | video | web
    pub thumb_data_url: String,
}

static THUMB_CACHE: Mutex<Option<HashMap<String, String>>> = Mutex::new(None);

fn get_cached_thumb(key: &str) -> Option<String> {
    let g = THUMB_CACHE.lock().ok()?;
    g.as_ref()?.get(key).cloned()
}

fn put_cached_thumb(key: String, val: String) {
    if let Ok(mut g) = THUMB_CACHE.lock() {
        let map = g.get_or_insert_with(HashMap::new);
        if map.len() >= 12 {
            map.clear();
        }
        map.insert(key, val);
    }
}

fn friendly_smtc_app(aumid: &str) -> String {
    let s = aumid.to_lowercase();
    if s.contains("cloudmusic") {
        return "网易云音乐".into();
    }
    if s.contains("qqmusic") {
        return "QQ音乐".into();
    }
    if s.contains("douyin") {
        return "抖音".into();
    }
    if s.contains("bilibili") {
        return "哔哩哔哩".into();
    }
    if s.contains("msedge") {
        return "Edge · 媒体".into();
    }
    if s.contains("chrome") {
        return "Chrome · 媒体".into();
    }
    if s.contains("potplayer") {
        return "PotPlayer".into();
    }
    if s.contains("spotify") {
        return "Spotify".into();
    }
    "媒体源".into()
}

fn icon_kind_for(source_app: &str, proc_name: &str) -> String {
    let s = format!("{} {}", source_app, proc_name).to_lowercase();
    if s.contains("抖音")
        || s.contains("douyin")
        || s.contains("哔哩")
        || s.contains("bilibili")
        || s.contains("potplayer")
        || s.contains("vlc")
    {
        return "video".into();
    }
    if s.contains("edge") || s.contains("chrome") || s.contains("firefox") {
        return "web".into();
    }
    "music".into()
}

fn clean_window_title(win_title: &str, fallback: &str) -> String {
    let mut t = win_title.trim().to_string();
    if t.is_empty() {
        return fallback.to_string();
    }
    for suf in [
        " - Microsoft\u{200b} Edge",
        " - Microsoft Edge",
        " - Google Chrome",
        "_哔哩哔哩_bilibili",
        " - 哔哩哔哩",
        " - 网易云音乐",
    ] {
        if let Some(idx) = t.find(suf) {
            if idx > 2 {
                t = t[..idx].trim().to_string();
            }
        }
    }
    if t.is_empty() {
        fallback.to_string()
    } else {
        t
    }
}

#[cfg(target_os = "windows")]
fn read_thumbnail_from_props(
    props: &GlobalSystemMediaTransportControlsSessionMediaProperties,
    cache_key: &str,
) -> String {
    if let Some(hit) = get_cached_thumb(cache_key) {
        return hit;
    }
    let Ok(thumb_ref) = props.Thumbnail() else {
        return String::new();
    };
    let Ok(stream_op) = thumb_ref.OpenReadAsync() else {
        return String::new();
    };
    let Ok(stream) = stream_op.get() else {
        return String::new();
    };
    let size = stream.Size().unwrap_or(0);
    if size == 0 || size > 2 * 1024 * 1024 {
        return String::new();
    }
    let Ok(input) = stream.GetInputStreamAt(0) else {
        return String::new();
    };
    let Ok(reader) = DataReader::CreateDataReader(&input) else {
        return String::new();
    };
    if let Ok(load_op) = reader.LoadAsync(size as u32) {
        if load_op.get().is_ok() {
            let mut buf = vec![0u8; size as usize];
            if reader.ReadBytes(&mut buf).is_ok() {
                let mime = if buf.len() >= 4 && buf[0] == 0x89 && buf[1] == 0x50 {
                    "image/png"
                } else {
                    "image/jpeg"
                };
                let b64 = base64::engine::general_purpose::STANDARD.encode(&buf);
                let url = format!("data:{};base64,{}", mime, b64);
                put_cached_thumb(cache_key.to_string(), url.clone());
                return url;
            }
        }
    }
    String::new()
}

/// 在纯净 MTA 子线程中带 1.2 秒超时保护抓取 SMTC 会话，彻底隔绝 WinRT 死锁风险
fn query_smtc_raw_with_timeout() -> Vec<MediaSourceInfo> {
    #[cfg(target_os = "windows")]
    {
        let (tx, rx) = mpsc::channel();
        std::thread::spawn(move || {
            unsafe {
                let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
            }
            let mut out = Vec::new();
            if let Ok(req) = GlobalSystemMediaTransportControlsSessionManager::RequestAsync() {
                if let Ok(mgr) = req.get() {
                    let mut raw = Vec::new();
                    if let Ok(sessions) = mgr.GetSessions() {
                        let n = sessions.Size().unwrap_or(0);
                        for i in 0..n {
                            if let Ok(s) = sessions.GetAt(i) {
                                raw.push(s);
                            }
                        }
                    }
                    if raw.is_empty() {
                        if let Ok(cur) = mgr.GetCurrentSession() {
                            raw.push(cur);
                        }
                    }

                    let mut seen = HashSet::new();
                    for (idx, session) in raw.iter().enumerate() {
                        let raw_sid = session
                            .SourceAppUserModelId()
                            .map(|h| h.to_string())
                            .unwrap_or_default();
                        let sid = if raw_sid.is_empty() {
                            format!("smtc_anon_{}", idx + 1)
                        } else {
                            raw_sid.clone()
                        };
                        if !seen.insert(sid.to_lowercase()) {
                            continue;
                        }

                        let (is_playing, is_paused) = session
                            .GetPlaybackInfo()
                            .and_then(|pb| pb.PlaybackStatus())
                            .map(|st| {
                                (
                                    st == GlobalSystemMediaTransportControlsSessionPlaybackStatus::Playing,
                                    st == GlobalSystemMediaTransportControlsSessionPlaybackStatus::Paused,
                                )
                            })
                            .unwrap_or((false, false));

                        let props_opt = session
                            .TryGetMediaPropertiesAsync()
                            .ok()
                            .and_then(|op| op.get().ok());

                        let (mut title, artist) = props_opt
                            .as_ref()
                            .map(|p| {
                                let t = p.Title().map(|s| s.to_string()).unwrap_or_default();
                                let a = p.Artist().map(|s| s.to_string()).unwrap_or_default();
                                (t.trim().to_string(), a.trim().to_string())
                            })
                            .unwrap_or_default();

                        let friendly = friendly_smtc_app(&raw_sid);
                        if title.is_empty() && artist.is_empty() {
                            if !is_playing && !is_paused {
                                continue;
                            }
                            title = friendly.clone();
                        }
                        let final_title = if title.is_empty() {
                            artist.clone()
                        } else {
                            title.clone()
                        };
                        let cache_key = format!("{}|{}|{}", sid, final_title, artist);
                        let thumb = props_opt
                            .as_ref()
                            .map(|p| read_thumbnail_from_props(p, &cache_key))
                            .unwrap_or_default();
                        let kind = icon_kind_for(&friendly, &raw_sid);

                        out.push(MediaSourceInfo {
                            session_id: sid,
                            title: final_title,
                            artist,
                            source_app: friendly,
                            is_playing,
                            is_muted: false,
                            is_fallback_audio: false,
                            process_name: String::new(),
                            icon_kind: kind,
                            thumb_data_url: thumb,
                        });
                    }
                }
            }
            let _ = tx.send(out);
        });
        return rx
            .recv_timeout(Duration::from_millis(1200))
            .unwrap_or_default();
    }
    #[cfg(not(target_os = "windows"))]
    Vec::new()
}

pub fn get_merged_media_sources(audio_sessions: &[AppSessionInfo]) -> Vec<MediaSourceInfo> {
    let mut merged: Vec<MediaSourceInfo> = query_smtc_raw_with_timeout();

    // 结合 CoreAudio 音频会话补全未接入 SMTC 的声音源（如抖音网页/游戏/播放器）并同步静音态
    let mut seen_fallback = HashSet::new();
    for app in audio_sessions {
        let p = app.process_name.to_lowercase();
        if !is_media_fallback_candidate(app) {
            continue;
        }
        if !seen_fallback.insert(p.clone()) {
            continue;
        }

        // 若 SMTC 里已有匹配条目，关联进程名与静音态
        let mut matched = false;
        for m in &mut merged {
            if m.is_fallback_audio {
                continue;
            }
            let sid = m.session_id.to_lowercase();
            let src = m.source_app.to_lowercase();
            if sid.contains(&p)
                || (p.contains("cloudmusic") && (sid.contains("cloudmusic") || src.contains("网易云")))
                || (p.contains("douyin") && (sid.contains("douyin") || src.contains("抖音")))
                || (p.contains("qqmusic") && (sid.contains("qqmusic") || src.contains("qq音乐")))
                || (p == "msedge" && (sid.contains("msedge") || src.contains("edge")))
                || (p == "chrome" && (sid.contains("chrome") || src.contains("chrome")))
            {
                m.process_name = app.process_name.clone();
                m.is_muted = app.is_muted;
                matched = true;
                break;
            }
        }
        if matched {
            continue;
        }

        let real_playing = !app.is_muted && app.peak_level > 0.0025;
        let title = clean_window_title(&app.window_title, &app.display_name);
        let kind = icon_kind_for(&app.display_name, &app.process_name);
        merged.push(MediaSourceInfo {
            session_id: format!("audio_app_{}", p),
            title,
            artist: String::new(),
            source_app: app.display_name.clone(),
            is_playing: real_playing,
            is_muted: app.is_muted,
            is_fallback_audio: true,
            process_name: app.process_name.clone(),
            icon_kind: kind,
            thumb_data_url: String::new(),
        });
    }

    merged.sort_by(|a, b| {
        (b.is_playing && !b.is_muted)
            .cmp(&(a.is_playing && !a.is_muted))
            .then_with(|| a.is_fallback_audio.cmp(&b.is_fallback_audio))
            .then_with(|| a.session_id.cmp(&b.session_id))
    });
    merged
}

fn is_media_fallback_candidate(app: &AppSessionInfo) -> bool {
    let p = app.process_name.to_lowercase();
    if p.contains("fxsound") || p.contains("audiowidget") || p == "explorer" {
        return false;
    }
    for known in [
        "cloudmusic",
        "qqmusic",
        "douyin",
        "bilibili",
        "potplayer",
        "spotify",
        "kugou",
        "kwmusic",
        "vlc",
        "foobar",
        "musicbee",
        "mpv",
    ] {
        if p.contains(known) {
            return true;
        }
    }
    if p == "msedge" || p == "chrome" || p == "firefox" || p == "brave" {
        return !app.is_muted && app.peak_level > 0.0025;
    }
    !app.is_muted && app.peak_level > 0.008
}

#[cfg(target_os = "windows")]
fn find_smtc_session(
    mgr: &GlobalSystemMediaTransportControlsSessionManager,
    session_id: &str,
) -> Option<windows::Media::Control::GlobalSystemMediaTransportControlsSession> {
    if let Ok(sessions) = mgr.GetSessions() {
        let n = sessions.Size().unwrap_or(0);
        if !session_id.is_empty() {
            for i in 0..n {
                if let Ok(s) = sessions.GetAt(i) {
                    let sid = s
                        .SourceAppUserModelId()
                        .map(|h| h.to_string())
                        .unwrap_or_default();
                    if sid.eq_ignore_ascii_case(session_id) {
                        return Some(s);
                    }
                }
            }
        }
        for i in 0..n {
            if let Ok(s) = sessions.GetAt(i) {
                let playing = s
                    .GetPlaybackInfo()
                    .and_then(|pb| pb.PlaybackStatus())
                    .map(|st| st == GlobalSystemMediaTransportControlsSessionPlaybackStatus::Playing)
                    .unwrap_or(false);
                if playing {
                    return Some(s);
                }
            }
        }
    }
    mgr.GetCurrentSession().ok()
}

pub fn toggle_play_pause(session_id: &str) {
    #[cfg(target_os = "windows")]
    {
        if !session_id.starts_with("audio_app_") {
            if let Ok(req) = GlobalSystemMediaTransportControlsSessionManager::RequestAsync() {
                if let Ok(mgr) = req.get() {
                    if let Some(s) = find_smtc_session(&mgr, session_id) {
                        if let Ok(op) = s.TryTogglePlayPauseAsync() {
                            let _ = op.get();
                            return;
                        }
                    }
                }
            }
        }
        unsafe {
            keybd_event(VK_MEDIA_PLAY_PAUSE.0 as u8, 0, Default::default(), 0);
            keybd_event(VK_MEDIA_PLAY_PAUSE.0 as u8, 0, KEYEVENTF_KEYUP, 0);
        }
    }
}

pub fn skip_next(session_id: &str) {
    #[cfg(target_os = "windows")]
    {
        if !session_id.starts_with("audio_app_") {
            if let Ok(req) = GlobalSystemMediaTransportControlsSessionManager::RequestAsync() {
                if let Ok(mgr) = req.get() {
                    if let Some(s) = find_smtc_session(&mgr, session_id) {
                        if let Ok(op) = s.TrySkipNextAsync() {
                            let _ = op.get();
                            return;
                        }
                    }
                }
            }
        }
        unsafe {
            keybd_event(VK_MEDIA_NEXT_TRACK.0 as u8, 0, Default::default(), 0);
            keybd_event(VK_MEDIA_NEXT_TRACK.0 as u8, 0, KEYEVENTF_KEYUP, 0);
        }
    }
}
