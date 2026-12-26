(() => {
  const tauri = window.__TAURI__;
  const invoke = tauri.core.invoke;
  const listen = tauri.event.listen;
  const currentWindow = tauri.window.getCurrentWindow();

  const MINI_CARD_H = 44;

  const ICONS = {
    speaker: '<svg width="13.5" height="13.5" viewBox="0 0 24 24" fill="currentColor"><path d="M6.5 2.5h11A2.5 2.5 0 0 1 20 5v14a2.5 2.5 0 0 1-2.5 2.5h-11A2.5 2.5 0 0 1 4 19V5a2.5 2.5 0 0 1 2.5-2.5Zm5.5 3a1.75 1.75 0 1 0 0 3.5 1.75 1.75 0 0 0 0-3.5Zm0 5.5a4 4 0 1 0 0 8 4 4 0 0 0 0-8Zm0 2.2a1.8 1.8 0 1 1 0 3.6 1.8 1.8 0 0 1 0-3.6Z"/></svg>',
    headphone: '<svg width="13.5" height="13.5" viewBox="0 0 24 24" fill="currentColor"><path d="M12 3a9 9 0 0 0-9 9v5.2A3.8 3.8 0 0 0 6.8 21h.7A2.5 2.5 0 0 0 10 18.5v-4A2.5 2.5 0 0 0 7.5 12H5.2A6.8 6.8 0 0 1 12 5.2 6.8 6.8 0 0 1 18.8 12h-2.3A2.5 2.5 0 0 0 14 14.5v4a2.5 2.5 0 0 0 2.5 2.5h.7a3.8 3.8 0 0 0 3.8-3.8V12a9 9 0 0 0-9-9Z"/></svg>',
    laptop: '<svg width="13.5" height="13.5" viewBox="0 0 24 24" fill="currentColor"><path d="M5 4.5A2.5 2.5 0 0 0 2.5 7v9A2.5 2.5 0 0 0 5 18.5h14a2.5 2.5 0 0 0 2.5-2.5V7A2.5 2.5 0 0 0 19 4.5H5Zm-3.5 15.2c0-.45.36-.8.8-.8h19.4a.8.8 0 0 1 0 1.6H2.3a.8.8 0 0 1-.8-.8Z"/></svg>',
    bluetooth: '<svg width="13.5" height="13.5" viewBox="0 0 24 24" fill="currentColor"><path d="M12.7 2.2a1 1 0 0 0-1.7.7v6.65L7.4 6.45a1 1 0 1 0-1.3 1.52L10.35 12 6.1 16.03a1 1 0 1 0 1.3 1.52L11 14.45v6.65a1 1 0 0 0 1.7.7l5.2-4.8a1 1 0 0 0 0-1.46L14.2 12l3.7-3.54a1 1 0 0 0 0-1.46L12.7 2.2Z"/></svg>',
    sparkles: '<svg width="13.5" height="13.5" viewBox="0 0 24 24" fill="currentColor"><path d="M10.5 2.5c.45 3.9 1.6 5.05 5.5 5.5-3.9.45-5.05 1.6-5.5 5.5-.45-3.9-1.6-5.05-5.5-5.5 3.9-.45 5.05-1.6 5.5-5.5Zm7 9.5c.28 2.4 1 3.12 3.5 3.5-2.5.38-3.22 1.1-3.5 3.5-.28-2.4-1-3.12-3.5-3.5 2.5-.38 3.22-1.1 3.5-3.5Z"/></svg>',
    vol: '<svg width="13.5" height="13.5" viewBox="0 0 24 24" fill="currentColor"><path d="M11.6 4.4c.54-.45 1.4-.07 1.4.64v13.92c0 .71-.86 1.09-1.4.64L7.1 15.8H4.5A2.5 2.5 0 0 1 2 13.3v-2.6a2.5 2.5 0 0 1 2.5-2.5h2.6l4.5-3.8Zm4.65 3.45a1 1 0 0 1 1.41.05 6.2 6.2 0 0 1 0 8.2 1 1 0 1 1-1.46-1.36 4.2 4.2 0 0 0 0-5.48 1 1 0 0 1 .05-1.41Z"/></svg>',
    mute: '<svg width="13.5" height="13.5" viewBox="0 0 24 24" fill="currentColor"><path d="M11.6 4.4c.54-.45 1.4-.07 1.4.64v13.92c0 .71-.86 1.09-1.4.64L7.1 15.8H4.5A2.5 2.5 0 0 1 2 13.3v-2.6a2.5 2.5 0 0 1 2.5-2.5h2.6l4.5-3.8Zm4.2 5.4a1 1 0 0 1 1.4 0L19 11.6l1.8-1.8a1 1 0 1 1 1.4 1.4L20.4 13l1.8 1.8a1 1 0 1 1-1.4 1.4L19 14.4l-1.8 1.8a1 1 0 1 1-1.4-1.4l1.8-1.8-1.8-1.8a1 1 0 0 1 0-1.4Z"/></svg>',
    play: '<svg width="11" height="11" viewBox="0 0 24 24" fill="currentColor"><path d="M7.5 4.8c0-1.15 1.28-1.84 2.24-1.2l9.6 6.4c.85.57.85 1.83 0 2.4l-9.6 6.4c-.96.64-2.24-.05-2.24-1.2V4.8Z"/></svg>',
    pause: '<svg width="11" height="11" viewBox="0 0 24 24" fill="currentColor"><path d="M6 5a2 2 0 0 1 2-2h1a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2V5Zm7 0a2 2 0 0 1 2-2h1a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2V5Z"/></svg>',
    mic: '<svg width="12" height="12" viewBox="0 0 24 24" fill="currentColor"><path d="M12 2a3.5 3.5 0 0 0-3.5 3.5v6a3.5 3.5 0 1 0 7 0v-6A3.5 3.5 0 0 0 12 2Zm-6.5 9.2a1 1 0 1 0-2 0 8.5 8.5 0 0 0 7.5 8.44V22a1 1 0 1 0 2 0v-2.36a8.5 8.5 0 0 0 7.5-8.44 1 1 0 1 0-2 0 6.5 6.5 0 0 1-13 0Z"/></svg>',
    micOff: '<svg width="12" height="12" viewBox="0 0 24 24" fill="currentColor"><path d="M12 2a3.5 3.5 0 0 0-3.5 3.5v3.2l6.98 6.98c.01-.06.02-.12.02-.18v-10A3.5 3.5 0 0 0 12 2ZM3.7 3.7a1 1 0 0 0 0 1.4l4.8 4.8v1.6a3.5 3.5 0 0 0 5.36 2.96l1.45 1.45A6.5 6.5 0 0 1 5.5 11.2a1 1 0 1 0-2 0 8.5 8.5 0 0 0 7.5 8.44V22a1 1 0 1 0 2 0v-2.36c1.4-.17 2.7-.68 3.8-1.45l2.1 2.1a1 1 0 0 0 1.4-1.42L5.1 3.7a1 1 0 0 0-1.4 0Z"/></svg>',
    chevDown: '<svg width="11" height="11" viewBox="0 0 24 24" fill="currentColor"><path d="M5.3 8.3a1.2 1.2 0 0 1 1.7 0L12 13.3l5-5a1.2 1.2 0 0 1 1.7 1.7l-5.85 5.85a1.2 1.2 0 0 1-1.7 0L5.3 10a1.2 1.2 0 0 1 0-1.7Z"/></svg>',
    chevUp: '<svg width="11" height="11" viewBox="0 0 24 24" fill="currentColor"><path d="M5.3 15.7a1.2 1.2 0 0 0 1.7 0L12 10.7l5 5a1.2 1.2 0 0 0 1.7-1.7l-5.85-5.85a1.2 1.2 0 0 0-1.7 0L5.3 14a1.2 1.2 0 0 0 0 1.7Z"/></svg>',
    shield: '<svg width="11" height="11" viewBox="0 0 24 24" fill="currentColor"><path d="M12 2.2a1 1 0 0 1 .42.09l7 3.1A1 1 0 0 1 20 6.3v5.1c0 5.05-3.2 8.75-7.62 10.48a1 1 0 0 1-.76 0C7.2 20.15 4 16.45 4 11.4V6.3a1 1 0 0 1 .58-.91l7-3.1A1 1 0 0 1 12 2.2Z"/></svg>',
    closeX: '<svg width="10" height="10" viewBox="0 0 24 24" fill="currentColor"><path d="M6.7 5.3a1 1 0 0 0-1.4 1.4L10.6 12l-5.3 5.3a1 1 0 1 0 1.4 1.4L12 13.4l5.3 5.3a1 1 0 0 0 1.4-1.4L13.4 12l5.3-5.3a1 1 0 0 0-1.4-1.4L12 10.6 6.7 5.3Z"/></svg>',
    game: '<svg width="13" height="13" viewBox="0 0 24 24" fill="currentColor"><path d="M6.8 6.5h10.4a4.8 4.8 0 0 1 4.72 5.65l-.72 4A3.2 3.2 0 0 1 18.05 19c-1.1 0-2.06-.62-2.55-1.56l-.65-1.24h-5.7l-.65 1.24A2.86 2.86 0 0 1 5.95 19a3.2 3.2 0 0 1-3.15-2.85l-.72-4A4.8 4.8 0 0 1 6.8 6.5Z"/></svg>',
    music: '<svg width="14" height="14" viewBox="0 0 24 24" fill="currentColor"><path d="M9 17.5a3 3 0 1 1-2-2.83V6.8a1.5 1.5 0 0 1 1.14-1.46l10-2.5A1.5 1.5 0 0 1 20 4.3v10.2a3 3 0 1 1-2-2.83V6.95l-9 2.25v8.3Z"/></svg>',
    video: '<svg width="14" height="14" viewBox="0 0 24 24" fill="currentColor"><path d="M4.5 4.5h15A2.5 2.5 0 0 1 22 7v10a2.5 2.5 0 0 1-2.5 2.5h-15A2.5 2.5 0 0 1 2 17V7a2.5 2.5 0 0 1 2.5-2.5Zm5.6 4.15c0-.76.84-1.22 1.48-.82l5.2 3.35c.58.38.58 1.26 0 1.64l-5.2 3.35c-.64.4-1.48-.06-1.48-.82V8.65Z"/></svg>',
    web: '<svg width="14" height="14" viewBox="0 0 24 24" fill="currentColor"><path d="M12 2.2A9.8 9.8 0 1 0 21.8 12 9.8 9.8 0 0 0 12 2.2Z"/></svg>',
    chat: '<svg width="13" height="13" viewBox="0 0 24 24" fill="currentColor"><path d="M4.5 4h15A2.5 2.5 0 0 1 22 6.5v9A2.5 2.5 0 0 1 19.5 18H9.2l-4.5 3.2A.9.9 0 0 1 3.3 20.5V18h-.8A2.5 2.5 0 0 1 2 15.5v-9A2.5 2.5 0 0 1 4.5 4Z"/></svg>',
    tool: '<svg width="13" height="13" viewBox="0 0 24 24" fill="currentColor"><path d="M8.7 6.3a1 1 0 0 1 0 1.4L4.42 12l4.3 4.3a1 1 0 0 1-1.42 1.4l-5-5a1 1 0 0 1 0-1.4l5-5a1 1 0 0 1 1.4 0Zm6.6 0a1 1 0 0 1 1.4 0l5 5a1 1 0 0 1 0 1.4l-5 5a1 1 0 0 1-1.4-1.4l4.29-4.3-4.3-4.3a1 1 0 0 1 0-1.4Z"/></svg>'
  };

  const MASTER_SWATCHES = ['#f2f6fc', '#e6c78b', '#5ed0a8', '#e06b82', '#7bb8ee'];
  const EFF_NAMES = ['清晰度', '环境感', '环绕声', '动态', '低音'];

  const CAT_STYLE = {
    game: { ico: ICONS.game, fg: '#fb7185', bg: 'rgba(244,63,94,0.22)' },
    music: { ico: ICONS.music, fg: '#f472b6', bg: 'rgba(236,72,153,0.22)' },
    video: { ico: ICONS.video, fg: '#38bdf8', bg: 'rgba(14,165,233,0.22)' },
    web: { ico: ICONS.web, fg: '#2dd4bf', bg: 'rgba(20,184,166,0.22)' },
    chat: { ico: ICONS.chat, fg: '#4ade80', bg: 'rgba(34,197,94,0.22)' },
    tool: { ico: ICONS.tool, fg: '#a78bfa', bg: 'rgba(139,92,246,0.22)' }
  };

  const el = (id) => document.getElementById(id);
  const glassCard = el('glassCard');
  const wpCore = el('wpCore');
  const wpBevel = el('wpBevel');

  const ui = {
    snap: null,
    mode: 'full',
    drawerOpen: false,
    activeTab: 'mixer',
    fxManageMode: false,
    fxTuneOpen: false,
    fxSubTab: 'eff',
    fxNameOpen: false,
    gameCfgOpen: false,
    bgWlOpen: false,
    mediaIdx: 0,
    draggingVol: false,
    draggingAppSlider: false,
    wp: { data_url: '', screen_w: 1920, screen_h: 1080, img_w: 1920, img_h: 1080, win_x: 1580, win_y: 16, palette: ['#e6c78b', '#5ed0a8', '#7bb8ee', '#e06b82'] }
  };

  // 构建 20 柱频谱 DOM
  const specBars = [];
  const specHost = el('specBars');
  for (let i = 0; i < 20; i++) {
    const b = document.createElement('div');
    b.className = 'spec-bar idle';
    specHost.appendChild(b);
    specBars.push(b);
  }

  function hexToRgbStr(hex) {
    const h = (hex || '#f2f6fc').replace('#', '');
    if (h.length !== 6) return '242, 246, 252';
    const n = parseInt(h, 16);
    return `${(n >> 16) & 255}, ${(n >> 8) & 255}, ${n & 255}`;
  }

  function iconForDeviceCat(cat) {
    if (cat === 'headphone') return ICONS.headphone;
    if (cat === 'laptop') return ICONS.laptop;
    if (cat === 'bluetooth') return ICONS.bluetooth;
    return ICONS.speaker;
  }

  let toastTimer = null;
  function showToast(msg) {
    if (!msg || ui.mode === 'mini') return;
    const tb = el('toastBar');
    tb.textContent = msg;
    tb.classList.add('show');
    syncCardHeightAndHitRect();
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => {
      tb.classList.remove('show');
      syncCardHeightAndHitRect();
    }, 2200);
  }

  // ==================== 1:1 壁纸折射映射 + 固定画布零闪烁热区 ====================
  let hitSyncTimer = null;
  let animSyncRaf = 0;

  function updateWallpaperGeometry() {
    const wp = ui.wp;
    if (!wp || !wp.data_url) return;

    const sw = Math.max(800, wp.screen_w);
    const sh = Math.max(600, wp.screen_h);
    const iw = Math.max(1, wp.img_w);
    const ih = Math.max(1, wp.img_h);
    const coverScale = Math.max(sw / iw, sh / ih);
    const rw = iw * coverScale;
    const rh = ih * coverScale;
    const offX = (sw - rw) / 2;
    const offY = (sh - rh) / 2;

    const rect = glassCard.getBoundingClientRect();
    const cardScreenX = wp.win_x + rect.left;
    const cardScreenY = wp.win_y + rect.top;
    const dx = offX - cardScreenX;
    const dy = offY - cardScreenY;

    wpCore.style.width = `${rw}px`;
    wpCore.style.height = `${rh}px`;
    wpCore.style.transform = `translate3d(${dx}px, ${dy}px, 0)`;

    const refractRatio = ui.snap ? ui.snap.config.BgRefract : 0.85;
    const bevelScale = 1 + 0.020 * refractRatio;
    wpBevel.style.width = `${rw}px`;
    wpBevel.style.height = `${rh}px`;
    const cx = cardScreenX + rect.width / 2 - offX;
    const cy = cardScreenY + rect.height / 2 - offY;
    wpBevel.style.transformOrigin = `${cx}px ${cy}px`;
    wpBevel.style.transform = `translate3d(${dx}px, ${dy}px, 0) scale(${bevelScale.toFixed(4)})`;
  }

  function pushCardHitRect() {
    const r = glassCard.getBoundingClientRect();
    invoke('update_card_hit_rect', {
      left: r.left,
      top: r.top,
      right: r.right,
      bottom: r.bottom
    }).catch(() => {});
  }

  function syncWallpaperDuringAnim(durationMs) {
    cancelAnimationFrame(animSyncRaf);
    const t0 = performance.now();
    const step = (now) => {
      updateWallpaperGeometry();
      if (now - t0 < durationMs) {
        animSyncRaf = requestAnimationFrame(step);
      } else {
        pushCardHitRect();
      }
    };
    animSyncRaf = requestAnimationFrame(step);
  }

  function measureFullCardHeight() {
    return Math.ceil(Math.max(240, el('fullView').scrollHeight));
  }

  function syncCardHeightAndHitRect() {
    if (ui.mode !== 'full') return;
    const h = measureFullCardHeight();
    glassCard.style.height = `${h}px`;
    syncWallpaperDuringAnim(340);
    clearTimeout(hitSyncTimer);
    hitSyncTimer = setTimeout(pushCardHitRect, 350);
  }

  function setMode(nextMode, persist) {
    if (ui.mode === nextMode) return;
    hideCtxMenu();
    clearTimeout(hitSyncTimer);

    if (nextMode === 'mini') {
      const startH = measureFullCardHeight();
      glassCard.style.height = `${startH}px`;
      void glassCard.offsetHeight;
      ui.mode = 'mini';
      glassCard.setAttribute('data-mode', 'mini');
      glassCard.style.height = `${MINI_CARD_H}px`;
      syncWallpaperDuringAnim(360);
      hitSyncTimer = setTimeout(pushCardHitRect, 360);
    } else {
      const targetH = measureFullCardHeight();
      glassCard.style.height = `${MINI_CARD_H}px`;
      void glassCard.offsetHeight;
      ui.mode = 'full';
      glassCard.setAttribute('data-mode', 'full');
      glassCard.style.height = `${targetH}px`;
      syncWallpaperDuringAnim(360);
      hitSyncTimer = setTimeout(pushCardHitRect, 360);
    }
    if (persist) {
      invoke('update_appearance', { isMiniMode: nextMode === 'mini' }).then(applySnapshot).catch(() => {});
    }
  }

  // ==================== 右键菜单 ====================
  const ctxMenu = el('ctxMenu');
  function hideCtxMenu() { ctxMenu.classList.add('hidden'); }
  function showCtxMenu(x, y, items) {
    ctxMenu.innerHTML = '';
    items.forEach((it) => {
      const b = document.createElement('button');
      b.className = 'ctx-item';
      b.textContent = it.label;
      b.onclick = (e) => {
        e.stopPropagation();
        hideCtxMenu();
        it.action();
      };
      ctxMenu.appendChild(b);
    });
    ctxMenu.classList.remove('hidden');
    const cr = glassCard.getBoundingClientRect();
    const lx = Math.max(8, Math.min(cr.width - 165, x - cr.left));
    const ly = Math.max(8, Math.min(cr.height - 90, y - cr.top));
    ctxMenu.style.left = `${lx}px`;
    ctxMenu.style.top = `${ly}px`;
  }
  document.addEventListener('pointerdown', (e) => {
    if (!e.target.closest('#ctxMenu')) hideCtxMenu();
  });

  // ==================== 主题与全量渲染 ====================
  function getAccentHex(cfg) {
    if (cfg.AccentMode === 'wallpaper' && ui.wp.palette && ui.wp.palette.length > 0) {
      const idx = Math.max(0, Math.min(ui.wp.palette.length - 1, cfg.WallpaperSwatchIndex || 0));
      return ui.wp.palette[idx];
    }
    const idx = Math.max(0, Math.min(MASTER_SWATCHES.length - 1, cfg.MasterSwatchIndex || 0));
    return MASTER_SWATCHES[idx];
  }

  function applyThemeVars(cfg) {
    const isLight = cfg.BaseTheme === 'light';
    const isClear = cfg.AccentMode !== 'wallpaper' && (cfg.MasterSwatchIndex || 0) === 0;
    document.body.classList.toggle('theme-light', isLight);
    document.body.classList.toggle('theme-dark', !isLight);
    document.body.classList.toggle('accent-clear', isClear);

    const acc = getAccentHex(cfg);
    const r = cfg.BgRefract ?? 0.85;
    const root = document.documentElement.style;
    root.setProperty('--accent', acc);
    root.setProperty('--accent-rgb', hexToRgbStr(acc));
    root.setProperty('--tint-alpha', (cfg.BgOpacity ?? 0.14).toFixed(2));
    root.setProperty('--blur-px', `${((cfg.BgBlur ?? 0.58) * 36).toFixed(1)}px`);
    root.setProperty('--refract-op', r.toFixed(2));
    root.setProperty('--bevel-sat', (1.24 + 0.28 * r).toFixed(2));
    root.setProperty('--bevel-bright', (0.97 + 0.11 * r).toFixed(2));
    updateWallpaperGeometry();
  }

  function applySnapshot(snap) {
    if (!snap) return;
    ui.snap = snap;
    const cfg = snap.config;
    applyThemeVars(cfg);

    if (snap.toast) showToast(snap.toast);

    const activeDev = snap.devices.find((d) => d.id.toLowerCase() === (snap.active_device_id || '').toLowerCase());
    const devLabel = activeDev ? activeDev.short_name : '音频输出';
    const dspTag = !snap.fx_ready ? '直通模式' : (snap.fx_power ? snap.fx_preset : '直通');
    el('headerTitle').textContent = `${devLabel} · ${dspTag}`;
    el('fpsBadge').classList.toggle('hidden', !snap.fps_running);

    // 后台入口（顶栏角标 vs 灵动条）
    const bgGroups = (snap.bg_scan && snap.bg_scan.groups) ? snap.bg_scan.groups : [];
    const bgCount = bgGroups.length;
    const bgMb = snap.bg_scan ? snap.bg_scan.total_memory_mb : 0;
    const useBar = cfg.BgEntryStyle === 'bar';

    el('bgHeaderBtn').classList.toggle('hidden', useBar);
    const hBadge = el('bgHeaderBadge');
    hBadge.textContent = String(bgCount);
    hBadge.classList.toggle('hidden', bgCount <= 0);
    el('bgHeaderBtn').title = bgCount > 0
      ? `发现 ${bgCount} 组后台残留（约 ${bgMb} MB）\n左键一键清杀 · 右键看详单`
      : '后台很干净 · 右键查看后台详情';

    const dynBar = el('bgDynamicBar');
    dynBar.classList.toggle('hidden', !useBar || bgCount <= 0);
    el('bgDynText').textContent = `${bgCount} 组后台残留`;
    el('bgDynMb').textContent = bgMb > 0 ? `${bgMb} MB` : '';

    el('tabBgBtn').textContent = bgCount > 0 ? `后台·${bgCount}` : '后台';

    // 媒体区
    renderMedia(snap);

    // 2x2 设备磁贴
    renderTiles(snap);

    // 主音量（非拖动时同步）
    if (!ui.draggingVol) {
      renderVolume(snap.master_vol, snap.master_muted);
    }

    // 底部 3 键
    el('micIco').innerHTML = snap.mic_muted ? ICONS.micOff : ICONS.mic;
    el('micTxt').textContent = snap.mic_muted ? '已闭麦' : '麦开';
    el('micBtn').classList.toggle('muted', snap.mic_muted);
    el('drawerArrow').innerHTML = ui.drawerOpen ? ICONS.chevUp : ICONS.chevDown;
    el('drawerPanel').classList.toggle('open', ui.drawerOpen);

    // Mini 悬浮岛同步
    const devCat = activeDev ? activeDev.category : 'speaker';
    el('miniDevIcon').innerHTML = iconForDeviceCat(devCat);
    el('miniDevBtn').title = `${devLabel} · ${dspTag}\n左键循环切设备 · 右键选设备`;
    const volText = snap.master_muted ? '静音' : `${snap.master_vol}%`;
    const volSvg = (snap.master_muted || snap.master_vol === 0) ? ICONS.mute : ICONS.vol;
    el('miniVolIcon').innerHTML = volSvg;
    el('miniVolTxt').textContent = volText;
    const curMedia = getCurMedia(snap);
    const isPlaying = !!(curMedia && curMedia.is_playing && !curMedia.is_muted);
    el('miniPlayIcon').innerHTML = isPlaying ? ICONS.pause : ICONS.play;

    // 抽屉页渲染
    if (ui.drawerOpen) {
      if (ui.activeTab === 'mixer' && !ui.draggingAppSlider) renderMixer(snap);
      if (ui.activeTab === 'fx') renderFxTab(snap);
      if (ui.activeTab === 'bg') renderBgTab(snap);
      if (ui.activeTab === 'look') renderLookTab(snap);
    }

    if (ui.mode === 'full') {
      syncCardHeightAndHitRect();
    }
  }

  function getCurMedia(snap) {
    const list = snap.media_sources || [];
    if (list.length === 0) return null;
    if (ui.mediaIdx >= list.length) ui.mediaIdx = 0;
    return list[ui.mediaIdx];
  }

  function renderMedia(snap) {
    const list = snap.media_sources || [];
    const card = el('mediaCard');
    if (list.length === 0) {
      card.classList.add('hidden');
      return;
    }
    card.classList.remove('hidden');
    if (ui.mediaIdx >= list.length) ui.mediaIdx = 0;
    const m = list[ui.mediaIdx];
    const playing = m.is_playing && !m.is_muted;

    const cov = el('mediaCover');
    if (m.thumb_data_url) {
      cov.style.background = 'transparent';
      cov.innerHTML = `<img src="${m.thumb_data_url}" alt="" />`;
    } else {
      cov.style.background = m.icon_kind === 'video'
        ? 'linear-gradient(135deg,#0ea5e9,#6366f1)'
        : m.icon_kind === 'web'
          ? 'linear-gradient(135deg,#14b8a6,#0284c7)'
          : 'linear-gradient(135deg,#ef4444,#f97316)';
      cov.innerHTML = m.icon_kind === 'video' ? ICONS.video : m.icon_kind === 'web' ? ICONS.web : ICONS.music;
    }
    el('mediaTitle').textContent = m.title || m.source_app;
    const subParts = [m.source_app];
    if (m.artist) subParts.push(m.artist);
    subParts.push(m.is_muted ? '已静音' : (playing ? '正在播放' : '已暂停'));
    el('mediaSub').textContent = subParts.join(' · ');
    el('mediaPlayBtn').innerHTML = playing ? ICONS.pause : ICONS.play;
    el('specTag').textContent = snap.fullscreen_sleeping ? 'SLEEP 0%' : (m.is_muted ? 'MUTED' : (playing ? 'LIVE' : 'PAUSED'));
    if (!playing || snap.fullscreen_sleeping) {
      specBars.forEach((b) => { b.style.height = '2px'; b.classList.add('idle'); });
    }

    const dots = el('mediaDots');
    if (list.length <= 1) {
      dots.classList.add('hidden');
    } else {
      dots.classList.remove('hidden');
      dots.innerHTML = '';
      list.forEach((_, idx) => {
        const d = document.createElement('button');
        d.className = 'media-dot' + (idx === ui.mediaIdx ? ' active' : '');
        d.onclick = () => { ui.mediaIdx = idx; renderMedia(snap); };
        dots.appendChild(d);
      });
    }
  }

  function isDefaultDevice(cfg, dev) {
    if (!dev) return false;
    if (cfg.DefaultDeviceId) return dev.id.toLowerCase() === cfg.DefaultDeviceId.toLowerCase();
    if (cfg.DefaultMode && dev.legacy_key) return dev.legacy_key.toLowerCase() === cfg.DefaultMode.toLowerCase();
    return false;
  }

  function renderTiles(snap) {
    const grid = el('tileGrid');
    grid.innerHTML = '';
    const cfg = snap.config;
    const isClear = cfg.AccentMode !== 'wallpaper' && (cfg.MasterSwatchIndex || 0) === 0;
    const devs = [...(snap.devices || [])];

    // 若超 4 个设备且当前激活的设备排在后面，提到第 3 格
    if (devs.length > 4) {
      const actIdx = devs.findIndex((d) => d.id.toLowerCase() === snap.active_device_id.toLowerCase());
      if (actIdx >= 3) {
        const [item] = devs.splice(actIdx, 1);
        devs.splice(2, 0, item);
      }
    }

    const slots = [];
    if (devs.length <= 3) {
      for (let i = 0; i < 3; i++) slots.push(devs[i] ? { type: 'dev', dev: devs[i] } : { type: 'empty' });
      slots.push({ type: 'fx' });
    } else if (devs.length === 4) {
      for (let i = 0; i < 4; i++) slots.push({ type: 'dev', dev: devs[i] });
    } else {
      for (let i = 0; i < 3; i++) slots.push({ type: 'dev', dev: devs[i] });
      slots.push({ type: 'more', extra: devs.slice(3) });
    }

    slots.forEach((slot) => {
      if (slot.type === 'empty') {
        const ph = document.createElement('div');
        grid.appendChild(ph);
        return;
      }
      const btn = document.createElement('button');
      btn.className = 'tile' + (isClear ? '' : ' accent-tinted');

      if (slot.type === 'dev') {
        const d = slot.dev;
        const active = d.id.toLowerCase() === (snap.active_device_id || '').toLowerCase();
        const isDef = isDefaultDevice(cfg, d);
        if (active) btn.classList.add('active');
        btn.title = `${d.friendly_name}\n左键切换/强制重连 · 右键设为开机默认`;
        btn.innerHTML = `
          <div class="tile-head">
            <div class="tile-ico">${iconForDeviceCat(d.category)}</div>
            <span class="tile-def">${isDef ? '默认 ' : ''}<i class="tile-dot"></i></span>
          </div>
          <div class="tile-name">${escapeHtml(d.short_name)}</div>
          <div class="tile-sub">${escapeHtml(active ? '正在播放' : d.sub_label)}</div>
        `;
        btn.onclick = () => {
          invoke('switch_device', { deviceId: d.id, forceRebind: active }).then(applySnapshot);
        };
        btn.oncontextmenu = (e) => {
          e.preventDefault();
          showCtxMenu(e.clientX, e.clientY, [
            { label: `设为开机默认（${d.short_name}）`, action: () => invoke('set_default_device', { deviceId: d.id }).then(applySnapshot) },
            { label: `强制重连 ${d.short_name}`, action: () => invoke('switch_device', { deviceId: d.id, forceRebind: true }).then(applySnapshot) }
          ]);
        };
      } else if (slot.type === 'fx') {
        const fxOn = snap.fx_ready && snap.fx_power;
        if (fxOn) btn.classList.add('active');
        btn.title = snap.fx_ready ? '点击开启/关闭内置音效引擎' : '未检测到虚拟声卡驱动，当前为直通模式';
        btn.innerHTML = `
          <div class="tile-head">
            <div class="tile-ico">${ICONS.sparkles}</div>
            <i class="tile-dot"></i>
          </div>
          <div class="tile-name">内置音效</div>
          <div class="tile-sub">${escapeHtml(!snap.fx_ready ? '直通模式' : (fxOn ? `预设: ${snap.fx_preset}` : '已直通关'))}</div>
        `;
        btn.onclick = () => invoke('toggle_fx_power').then(applySnapshot);
      } else {
        btn.innerHTML = `
          <div class="tile-head">
            <div class="tile-ico">${ICONS.speaker}</div>
            <i class="tile-dot"></i>
          </div>
          <div class="tile-name">更多设备</div>
          <div class="tile-sub">+${slot.extra.length} 个在线</div>
        `;
        btn.onclick = (e) => {
          showCtxMenu(e.clientX, e.clientY, slot.extra.map((d) => ({
            label: `${d.short_name} · ${d.sub_label}`,
            action: () => invoke('switch_device', { deviceId: d.id, forceRebind: false }).then(applySnapshot)
          })));
        };
      }
      grid.appendChild(btn);
    });
  }

  function renderVolume(vol, muted) {
    const pct = muted ? 0 : Math.max(0, Math.min(100, vol));
    const txt = muted ? '静音' : `${vol}%`;
    const ico = (muted || vol === 0) ? ICONS.mute : ICONS.vol;
    el('volIcoUn').innerHTML = ico;
    el('volIcoFi').innerHTML = ico;
    el('volNumUn').textContent = txt;
    el('volNumFi').textContent = txt;

    const trackW = el('volTrack').clientWidth || 262;
    const fillPx = pct <= 0 ? 0 : (39 + (trackW - 39) * (pct / 100));
    el('volFill').style.width = `${fillPx}px`;
    el('volFilledLayer').style.clipPath = `inset(0 ${Math.max(0, trackW - fillPx)}px 0 0 round 999px)`;
  }

  // ==================== Tab 1: 分应用混音器 ====================
  function renderMixer(snap) {
    const host = el('mixerList');
    const apps = snap.app_sessions || [];
    host.innerHTML = '';
    if (apps.length === 0) {
      host.innerHTML = '<div class="empty-tip">暂无活跃发声应用</div>';
      return;
    }
    apps.forEach((app) => {
      const cs = CAT_STYLE[app.category] || CAT_STYLE.tool;
      const row = document.createElement('div');
      row.className = 'app-row';
      row.innerHTML = `
        <button class="app-cat-ico" style="background:${cs.bg};color:${cs.fg}" title="点击静音/恢复">${app.is_muted ? ICONS.mute : cs.ico}</button>
        <span class="app-name" title="${escapeHtml(app.window_title || app.display_name)}">${escapeHtml(app.display_name)}</span>
        <input type="range" min="0" max="100" value="${app.is_muted ? 0 : app.volume_percent}" />
        <span class="app-vol-num mono-num">${app.is_muted ? '静音' : `${app.volume_percent}%`}</span>
      `;
      const muteBtn = row.querySelector('.app-cat-ico');
      const sl = row.querySelector('input');
      const num = row.querySelector('.app-vol-num');
      muteBtn.onclick = () => {
        invoke('set_app_session_volume', {
          processName: app.process_name,
          processId: app.process_id,
          volume: null,
          mute: !app.is_muted
        }).then(applySnapshot);
      };
      sl.onpointerdown = () => { ui.draggingAppSlider = true; };
      sl.onpointerup = () => { ui.draggingAppSlider = false; };
      sl.oninput = (e) => {
        const v = Number(e.target.value);
        num.textContent = v === 0 ? '静音' : `${v}%`;
        invoke('set_app_session_volume', {
          processName: app.process_name,
          processId: app.process_id,
          volume: v,
          mute: v === 0
        });
      };
      host.appendChild(row);
    });
  }

  // ==================== Tab 2: 音效 + 精调 EQ + 自定义游戏模式 ====================
  function renderFxTab(snap) {
    const t = snap.fx_tuning;
    const cfg = snap.config;

    el('fxPowerBtn').textContent = !snap.fx_ready ? '无驱动' : (snap.fx_power ? '已开启' : '已直通关');
    el('fxPowerBtn').classList.toggle('active', snap.fx_ready && snap.fx_power);
    el('fxManageBtn').textContent = ui.fxManageMode ? '完成' : '管理';
    el('fxManageBtn').classList.toggle('active', ui.fxManageMode);
    el('fxTuneBtn').textContent = ui.fxTuneOpen ? '精调 ▴' : '精调 ▾';
    el('fxTuneBtn').classList.toggle('active', ui.fxTuneOpen);

    // 预设列表
    const pw = el('presetWrap');
    pw.innerHTML = '';
    (t.presets || []).forEach((p) => {
      const b = document.createElement('button');
      const isCur = p.name.toLowerCase() === (snap.fx_preset || '').toLowerCase();
      const isGame = p.name.toLowerCase() === (cfg.GameModePreset || '').toLowerCase();
      b.className = 'chip-btn mini-chip preset-chip' + (isCur ? ' active' : '');
      b.innerHTML = `${isGame ? '⚡ ' : ''}${escapeHtml(p.name)}`;
      if (ui.fxManageMode && p.can_delete) {
        const x = document.createElement('span');
        x.className = 'preset-del-x';
        x.textContent = '×';
        b.appendChild(x);
      }
      b.onclick = () => {
        if (ui.fxManageMode) {
          if (p.can_delete) {
            invoke('delete_fx_preset', { name: p.name }).then(applySnapshot);
          } else {
            showToast('内置预设受保护不可删除');
          }
        } else {
          invoke('select_fx_preset', { presetName: p.name }).then(applySnapshot);
        }
      };
      pw.appendChild(b);
    });

    // + 自定义起调按钮
    if (!ui.fxManageMode && snap.fx_ready) {
      const addB = document.createElement('button');
      addB.className = 'chip-btn mini-chip';
      addB.textContent = '+ 自定义';
      addB.onclick = () => {
        ui.fxTuneOpen = true;
        ui.fxNameOpen = true;
        invoke('reset_fx_flat', { all: true }).then((s) => {
          applySnapshot(s);
          openPresetNameInput('自调 1');
        });
      };
      pw.appendChild(addB);
    }

    // 精调舱
    el('fxTuneCabin').classList.toggle('hidden', !ui.fxTuneOpen);
    if (ui.fxTuneOpen) {
      el('fxSubEffBtn').classList.toggle('active', ui.fxSubTab === 'eff');
      el('fxSubEqBtn').classList.toggle('active', ui.fxSubTab === 'eq');
      el('fxEffPane').classList.toggle('hidden', ui.fxSubTab !== 'eff');
      el('fxEqPane').classList.toggle('hidden', ui.fxSubTab !== 'eq');
      el('fxNameRow').classList.toggle('hidden', !ui.fxNameOpen);

      if (ui.fxSubTab === 'eff') {
        const ep = el('fxEffPane');
        ep.innerHTML = '';
        EFF_NAMES.forEach((nm, idx) => {
          const val = (t.effects && t.effects[idx] !== undefined) ? t.effects[idx] : 0;
          const row = document.createElement('div');
          row.className = 'slider-row';
          row.innerHTML = `<span>${nm}</span><input type="range" min="0" max="100" value="${Math.round(val * 10)}" /><span class="mono-num">${val.toFixed(1)}</span>`;
          const sl = row.querySelector('input');
          const lbl = row.querySelector('.mono-num');
          sl.oninput = (e) => {
            const fv = Number(e.target.value) / 10;
            lbl.textContent = fv.toFixed(1);
            invoke('set_fx_effect', { index: idx, value: fv });
          };
          ep.appendChild(row);
        });
      } else {
        const eqp = el('fxEqPane');
        eqp.innerHTML = '';
        const freqs = t.eq_freqs || [];
        const gains = t.eq_gains || [];
        for (let i = 0; i < Math.min(10, freqs.length); i++) {
          const db = gains[i] || 0;
          const hz = freqs[i] || 0;
          const hzLbl = hz >= 1000 ? `${(hz / 1000).toFixed(hz >= 10000 ? 0 : 1)}k` : `${Math.round(hz)}`;
          const col = document.createElement('div');
          col.className = 'eq-col';
          col.innerHTML = `<span class="eq-db">${db >= 0 ? '+' : ''}${Math.round(db)}</span><div class="eq-track"><div class="eq-mid"></div><div class="eq-fill"></div></div><span class="eq-freq">${hzLbl}</span>`;
          const tr = col.querySelector('.eq-track');
          const fill = col.querySelector('.eq-fill');
          const dbEl = col.querySelector('.eq-db');
          const paintEq = (v) => {
            dbEl.textContent = `${v >= 0 ? '+' : ''}${Math.round(v)}`;
            const ratio = Math.abs(v) / 12;
            const hPct = Math.max(4, ratio * 50);
            if (v >= 0) {
              fill.style.bottom = '50%';
              fill.style.top = 'auto';
              fill.style.height = `${hPct}%`;
            } else {
              fill.style.top = '50%';
              fill.style.bottom = 'auto';
              fill.style.height = `${hPct}%`;
            }
          };
          paintEq(db);
          let curDb = db;
          const applyY = (clientY) => {
            const r = tr.getBoundingClientRect();
            const ratio = Math.max(0, Math.min(1, (clientY - r.top) / r.height));
            curDb = Math.round((1 - ratio * 2) * 12);
            paintEq(curDb);
            invoke('set_fx_eq_gain', { band: i, db: curDb });
          };
          let drag = false;
          tr.onpointerdown = (e) => { drag = true; tr.setPointerCapture(e.pointerId); applyY(e.clientY); };
          tr.onpointermove = (e) => { if (drag) applyY(e.clientY); };
          tr.onpointerup = () => { drag = false; };
          tr.onwheel = (e) => {
            e.preventDefault();
            e.stopPropagation();
            curDb = Math.max(-12, Math.min(12, curDb + (e.deltaY < 0 ? 1 : -1)));
            paintEq(curDb);
            invoke('set_fx_eq_gain', { band: i, db: curDb });
          };
          eqp.appendChild(col);
        }
      }
    }

    // 游戏模式区
    el('gameCfgToggleBtn').textContent = `⚡ ${cfg.GameModePreset || '瓦'} ${ui.gameCfgOpen ? '▴' : '▾'}`;
    el('gameCfgToggleBtn').classList.toggle('active', ui.gameCfgOpen);
    el('autoValBtn').textContent = cfg.AutoValorant ? '自动:开' : '自动:关';
    el('autoValBtn').classList.toggle('active', !!cfg.AutoValorant);

    el('gameCfgCabin').classList.toggle('hidden', !ui.gameCfgOpen);
    if (ui.gameCfgOpen) {
      const gpw = el('gamePresetWrap');
      gpw.innerHTML = '';
      (t.presets || []).forEach((p) => {
        const b = document.createElement('button');
        b.className = 'chip-btn mini-chip' + (p.name.toLowerCase() === (cfg.GameModePreset || '').toLowerCase() ? ' active' : '');
        b.textContent = p.name;
        b.onclick = () => invoke('update_game_config', { preset: p.name }).then(applySnapshot);
        gpw.appendChild(b);
      });

      const gdw = el('gameDeviceWrap');
      gdw.innerHTML = '';
      const autoBtn = document.createElement('button');
      autoBtn.className = 'chip-btn mini-chip' + (!cfg.GameModeDeviceId ? ' active' : '');
      autoBtn.textContent = '自动选耳机';
      autoBtn.onclick = () => invoke('update_game_config', { deviceId: '' }).then(applySnapshot);
      gdw.appendChild(autoBtn);
      (snap.devices || []).forEach((d) => {
        const b = document.createElement('button');
        b.className = 'chip-btn mini-chip' + ((cfg.GameModeDeviceId || '').toLowerCase() === d.id.toLowerCase() ? ' active' : '');
        b.textContent = d.short_name;
        b.onclick = () => invoke('update_game_config', { deviceId: d.id }).then(applySnapshot);
        gdw.appendChild(b);
      });

      el('gameMicBtn').classList.toggle('active', !!cfg.GameModeAutoUnmuteMic);
      el('gameCleanBtn').classList.toggle('active', !!cfg.GameModeCleanBg);
      el('gameExitCompBtn').classList.toggle('active', !!cfg.GameModeCloseCompanionsOnExit);

      const gcw = el('gameCompanionsWrap');
      gcw.innerHTML = '';
      (cfg.GameModeCompanions || []).forEach((c) => {
        const b = document.createElement('button');
        b.className = 'chip-btn mini-chip active';
        b.textContent = `${c.Name} ×`;
        b.title = `${c.ExePath}\n点击移除`;
        b.onclick = () => invoke('remove_game_companion', { exePath: c.ExePath }).then(applySnapshot);
        gcw.appendChild(b);
      });
      const addComp = document.createElement('button');
      addComp.className = 'chip-btn mini-chip';
      addComp.textContent = '+ 添加程序';
      addComp.onclick = () => invoke('pick_and_add_game_companion').then(applySnapshot);
      gcw.appendChild(addComp);
    }
  }

  function openPresetNameInput(defaultName) {
    ui.fxNameOpen = true;
    el('fxNameRow').classList.remove('hidden');
    const inp = el('fxNameInput');
    inp.value = defaultName;
    invoke('set_text_input_mode', { allow: true });
    setTimeout(() => { inp.focus(); inp.select(); }, 30);
    syncCardHeightAndHitRect();
  }
  function closePresetNameInput() {
    ui.fxNameOpen = false;
    el('fxNameRow').classList.add('hidden');
    invoke('set_text_input_mode', { allow: false });
    syncCardHeightAndHitRect();
  }

  // ==================== Tab 3: 精准后台残留清理 ====================
  function renderBgTab(snap) {
    const scan = snap.bg_scan || { groups: [], total_process_count: 0, total_memory_mb: 0 };
    const cfg = snap.config;
    el('bgStatMain').textContent = scan.groups.length > 0
      ? `${scan.groups.length} 组残留 · ${scan.total_memory_mb} MB`
      : '后台很干净，无无窗残留';
    el('bgStatSub').textContent = scan.groups.length > 0
      ? `共 ${scan.total_process_count} 个后台缓存进程 · 纯手动清理`
      : '已自动保护前台窗口、驱动、输入法与发声软件';

    const host = el('bgListHost');
    host.innerHTML = '';
    if (scan.groups.length === 0) {
      host.innerHTML = '<div class="empty-tip">暂未发现第三方无窗残留缓存</div>';
    } else {
      scan.groups.forEach((g) => {
        const row = document.createElement('div');
        row.className = 'bg-row';
        row.innerHTML = `
          <div class="bg-letter">${escapeHtml(g.badge_text)}</div>
          <div class="bg-info">
            <div class="bg-name" title="${escapeHtml(g.exe_path)}">${escapeHtml(g.display_name)}${g.requires_admin ? ' [提权]' : ''}</div>
            <div class="bg-sub">${g.pids.length} 进程 · ${g.memory_mb} MB</div>
          </div>
          <div class="bg-ops">
            <button class="bg-act wl" title="永久加入免杀白名单">${ICONS.shield}</button>
            <button class="bg-act kill" title="结束该软件全部后台残留">${ICONS.closeX}</button>
          </div>
        `;
        row.querySelector('.wl').onclick = () => invoke('add_bg_whitelist', { key: g.key }).then(applySnapshot);
        row.querySelector('.kill').onclick = () => invoke('kill_bg_group', { key: g.key }).then(applySnapshot);
        host.appendChild(row);
      });
    }

    el('bgStyleBadgeBtn').classList.toggle('active', cfg.BgEntryStyle !== 'bar');
    el('bgStyleBarBtn').classList.toggle('active', cfg.BgEntryStyle === 'bar');
    el('bgWlCabin').classList.toggle('hidden', !ui.bgWlOpen);
    if (ui.bgWlOpen) {
      const wrap = el('bgWlWrap');
      wrap.innerHTML = '';
      const wl = cfg.BgWhitelist || [];
      if (wl.length === 0) {
        wrap.innerHTML = '<span class="tiny-label">暂无自定义白名单（点击上方盾牌即可添加）</span>';
      } else {
        wl.forEach((k) => {
          const b = document.createElement('button');
          b.className = 'chip-btn mini-chip';
          b.textContent = `${k} ×`;
          b.onclick = () => invoke('remove_bg_whitelist', { key: k }).then(applySnapshot);
          wrap.appendChild(b);
        });
      }
    }
  }

  // ==================== Tab 4: 外观实验室 ====================
  function renderLookTab(snap) {
    const cfg = snap.config;
    const op = Math.round((cfg.BgOpacity ?? 0.14) * 100);
    const bl = Math.round((cfg.BgBlur ?? 0.58) * 100);
    const rf = Math.round((cfg.BgRefract ?? 0.85) * 100);
    el('slOpacity').value = op; el('valOpacity').textContent = `${op}%`;
    el('slBlur').value = bl; el('valBlur').textContent = `${bl}%`;
    el('slRefract').value = rf; el('valRefract').textContent = `${rf}%`;

    document.querySelectorAll('[data-glass]').forEach((b) => {
      const k = b.dataset.glass;
      const act = (k === 'crystal' && op <= 5 && bl <= 18) ||
        (k === 'liquid' && Math.abs(op - 14) <= 4 && Math.abs(bl - 58) <= 12) ||
        (k === 'mist' && op >= 42 && bl >= 75);
      b.classList.toggle('active', act);
    });

    el('baseDarkBtn').classList.toggle('active', cfg.BaseTheme !== 'light');
    el('baseLightBtn').classList.toggle('active', cfg.BaseTheme === 'light');
    el('accDefBtn').classList.toggle('active', cfg.AccentMode !== 'wallpaper');
    el('accWpBtn').classList.toggle('active', cfg.AccentMode === 'wallpaper');

    const isWp = cfg.AccentMode === 'wallpaper';
    el('swatchLbl').textContent = isWp ? '壁纸色盘' : '高定色盘';
    const colors = isWp ? (ui.wp.palette || MASTER_SWATCHES.slice(1)) : MASTER_SWATCHES;
    const activeIdx = isWp ? (cfg.WallpaperSwatchIndex || 0) : (cfg.MasterSwatchIndex || 0);
    const sb = el('swatchBar');
    sb.innerHTML = '';
    colors.forEach((hex, idx) => {
      const b = document.createElement('button');
      b.className = 'swatch' + (idx === activeIdx ? ' active' : '');
      b.style.background = hex;
      b.onclick = () => {
        const arg = isWp ? { wallpaperSwatchIndex: idx } : { masterSwatchIndex: idx };
        invoke('update_appearance', arg).then(applySnapshot);
      };
      sb.appendChild(b);
    });

    const defDev = (snap.devices || []).find((d) => isDefaultDevice(cfg, d));
    el('defDevName').textContent = defDev ? defDev.short_name : '跟随系统';
    const pinBtn = el('pinDesktopBtn');
    pinBtn.textContent = cfg.TopMost ? '置顶:开' : '贴桌面';
    pinBtn.classList.toggle('active', !cfg.TopMost);
  }

  function escapeHtml(s) {
    return String(s || '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  }

  // ==================== 全局事件绑定 ====================
  let dragTimer = null;
  glassCard.addEventListener('pointerdown', (e) => {
    if (e.button !== 0) return;
    if (e.target.closest('button, input, .vol-track, .tile, .media-btn, .swatch, .eq-track, .bg-dyn-info, #ctxMenu')) return;
    if (e.detail >= 2) return;
    currentWindow.startDragging().then(() => {
      clearTimeout(dragTimer);
      dragTimer = setTimeout(async () => {
        const r = glassCard.getBoundingClientRect();
        const pos = await invoke('snap_to_screen_edge', {
          cardLeft: r.left,
          cardTop: r.top,
          cardW: r.width,
          cardH: r.height
        });
        ui.wp.win_x = pos.x;
        ui.wp.win_y = pos.y;
        updateWallpaperGeometry();
        pushCardHitRect();
      }, 120);
    }).catch(() => {});
  });

  el('headerBar').ondblclick = (e) => { if (!e.target.closest('button')) setMode('mini', true); };
  el('miniView').ondblclick = (e) => { if (!e.target.closest('button')) setMode('full', true); };
  el('collapseBtn').onclick = () => setMode('mini', true);
  el('miniExpandBtn').onclick = () => setMode('full', true);

  // 顶栏闪电角标与灵动条
  el('bgHeaderBtn').onclick = () => invoke('kill_all_bg').then(applySnapshot);
  el('bgHeaderBtn').oncontextmenu = (e) => {
    e.preventDefault();
    ui.drawerOpen = true;
    switchTab('bg');
  };
  el('bgDynInfo').onclick = () => { ui.drawerOpen = true; switchTab('bg'); };
  el('bgDynCleanBtn').onclick = () => invoke('kill_all_bg').then(applySnapshot);

  // 媒体按钮
  el('mediaPlayBtn').onclick = () => {
    const m = ui.snap && getCurMedia(ui.snap);
    invoke('media_action', { sessionId: m ? m.session_id : '', action: 'toggle' }).then(applySnapshot);
  };
  el('mediaNextBtn').onclick = () => {
    const m = ui.snap && getCurMedia(ui.snap);
    invoke('media_action', { sessionId: m ? m.session_id : '', action: 'next' }).then(applySnapshot);
  };
  el('miniPlayBtn').onclick = () => {
    const m = ui.snap && getCurMedia(ui.snap);
    invoke('media_action', { sessionId: m ? m.session_id : '', action: 'toggle' }).then(applySnapshot);
  };

  // Mini 设备/音量/游戏
  el('miniDevBtn').onclick = () => invoke('cycle_next_device').then(applySnapshot);
  el('miniDevBtn').oncontextmenu = (e) => {
    e.preventDefault();
    const devs = (ui.snap && ui.snap.devices) || [];
    showCtxMenu(e.clientX, e.clientY, devs.map((d) => ({
      label: (d.id.toLowerCase() === (ui.snap.active_device_id || '').toLowerCase() ? '✓ ' : '  ') + d.short_name,
      action: () => invoke('switch_device', { deviceId: d.id, forceRebind: true }).then(applySnapshot)
    })));
  };
  el('miniVolBtn').onclick = () => invoke('toggle_master_mute').then(applySnapshot);
  el('miniGameBtn').onclick = () => invoke('trigger_game_mode').then(applySnapshot);

  // 音量条拖动 + 滚轮 + 中键静音
  const volTrack = el('volTrack');
  const setVolByX = (clientX, save) => {
    const r = volTrack.getBoundingClientRect();
    const pct = Math.round(Math.max(0, Math.min(1, (clientX - r.left) / r.width)) * 100);
    renderVolume(pct, pct === 0);
    if (ui.snap) { ui.snap.master_vol = pct; ui.snap.master_muted = pct === 0; }
    invoke('set_master_volume', { percent: pct, save }).then((s) => { if (save) applySnapshot(s); });
  };
  volTrack.onpointerdown = (e) => {
    if (e.button === 1) {
      e.preventDefault();
      invoke('toggle_master_mute').then(applySnapshot);
      return;
    }
    ui.draggingVol = true;
    volTrack.setPointerCapture(e.pointerId);
    setVolByX(e.clientX, false);
  };
  volTrack.onpointermove = (e) => { if (ui.draggingVol) setVolByX(e.clientX, false); };
  volTrack.onpointerup = (e) => {
    if (ui.draggingVol) {
      ui.draggingVol = false;
      setVolByX(e.clientX, true);
    }
  };

  glassCard.addEventListener('wheel', (e) => {
    // 列表滚动区内不抢滚轮
    const scroller = e.target.closest('.mac-scroll');
    if (scroller && scroller.scrollHeight > scroller.clientHeight + 2) return;
    if (e.target.closest('.eq-track')) return;
    if (e.target.closest('#mediaCard') && ui.snap && ui.snap.media_sources.length > 1) {
      e.preventDefault();
      const n = ui.snap.media_sources.length;
      ui.mediaIdx = (ui.mediaIdx + (e.deltaY > 0 ? 1 : -1) + n) % n;
      renderMedia(ui.snap);
      return;
    }
    e.preventDefault();
    const cur = ui.snap ? ui.snap.master_vol : 50;
    const next = Math.max(0, Math.min(100, cur + (e.deltaY < 0 ? 4 : -4)));
    renderVolume(next, next === 0);
    if (ui.snap) { ui.snap.master_vol = next; ui.snap.master_muted = next === 0; }
    invoke('set_master_volume', { percent: next, save: true }).then(applySnapshot);
  }, { passive: false });

  // 底部 3 胶囊
  el('micBtn').onclick = () => invoke('toggle_mic_mute').then(applySnapshot);
  el('gameBtn').onclick = () => invoke('trigger_game_mode').then(applySnapshot);
  el('drawerBtn').onclick = () => {
    ui.drawerOpen = !ui.drawerOpen;
    if (!ui.drawerOpen) closePresetNameInput();
    if (ui.snap) applySnapshot(ui.snap);
  };

  // Tab 切换
  function switchTab(tab) {
    ui.activeTab = tab;
    document.querySelectorAll('.tab-btn').forEach((b) => b.classList.toggle('active', b.dataset.tab === tab));
    el('paneMixer').classList.toggle('active', tab === 'mixer');
    el('paneFx').classList.toggle('active', tab === 'fx');
    el('paneBg').classList.toggle('active', tab === 'bg');
    el('paneLook').classList.toggle('active', tab === 'look');
    if (tab === 'bg') {
      invoke('rescan_bg').then(applySnapshot);
    } else if (ui.snap) {
      applySnapshot(ui.snap);
    }
  }
  document.querySelectorAll('.tab-btn').forEach((b) => {
    b.onclick = () => switchTab(b.dataset.tab);
  });

  // 音效页按钮
  el('fxPowerBtn').onclick = () => invoke('toggle_fx_power').then(applySnapshot);
  el('fxManageBtn').onclick = () => { ui.fxManageMode = !ui.fxManageMode; if (ui.snap) applySnapshot(ui.snap); };
  el('fxTuneBtn').onclick = () => {
    ui.fxTuneOpen = !ui.fxTuneOpen;
    if (!ui.fxTuneOpen) closePresetNameInput();
    if (ui.snap) applySnapshot(ui.snap);
  };
  el('fxSubEffBtn').onclick = () => { ui.fxSubTab = 'eff'; if (ui.snap) applySnapshot(ui.snap); };
  el('fxSubEqBtn').onclick = () => { ui.fxSubTab = 'eq'; if (ui.snap) applySnapshot(ui.snap); };
  el('fxResetFlatBtn').onclick = () => invoke('reset_fx_flat', { all: ui.fxSubTab === 'eff' }).then(applySnapshot);
  el('fxSaveAsBtn').onclick = () => openPresetNameInput((ui.snap && ui.snap.fx_preset ? ui.snap.fx_preset : '自调') + ' 自定义');
  el('fxNameOkBtn').onclick = () => {
    const nm = el('fxNameInput').value.trim();
    if (!nm) return;
    closePresetNameInput();
    invoke('save_fx_preset', { name: nm }).then(applySnapshot);
  };
  el('fxNameCancelBtn').onclick = () => closePresetNameInput();
  el('fxNameInput').onkeydown = (e) => {
    if (e.key === 'Enter') el('fxNameOkBtn').click();
    if (e.key === 'Escape') closePresetNameInput();
  };

  // 游戏模式配置按钮
  el('gameCfgToggleBtn').onclick = () => { ui.gameCfgOpen = !ui.gameCfgOpen; if (ui.snap) applySnapshot(ui.snap); };
  el('autoValBtn').onclick = () => invoke('update_game_config', { autoValorant: !(ui.snap && ui.snap.config.AutoValorant) }).then(applySnapshot);
  el('gameMicBtn').onclick = () => invoke('update_game_config', { autoUnmuteMic: !(ui.snap && ui.snap.config.GameModeAutoUnmuteMic) }).then(applySnapshot);
  el('gameCleanBtn').onclick = () => invoke('update_game_config', { cleanBg: !(ui.snap && ui.snap.config.GameModeCleanBg) }).then(applySnapshot);
  el('gameExitCompBtn').onclick = () => invoke('update_game_config', { closeCompanionsOnExit: !(ui.snap && ui.snap.config.GameModeCloseCompanionsOnExit) }).then(applySnapshot);

  // 后台清理按钮
  el('bgRescanBtn').onclick = () => invoke('rescan_bg').then(applySnapshot);
  el('bgKillAllBtn').onclick = () => invoke('kill_all_bg').then(applySnapshot);
  el('bgStyleBadgeBtn').onclick = () => invoke('update_appearance', { bgEntryStyle: 'badge' }).then(applySnapshot);
  el('bgStyleBarBtn').onclick = () => invoke('update_appearance', { bgEntryStyle: 'bar' }).then(applySnapshot);
  el('bgWlToggleBtn').onclick = () => { ui.bgWlOpen = !ui.bgWlOpen; if (ui.snap) applySnapshot(ui.snap); };

  // 外观页按钮
  document.querySelectorAll('[data-glass]').forEach((b) => {
    b.onclick = () => {
      const k = b.dataset.glass;
      const args = k === 'crystal'
        ? { bgOpacity: 0.0, bgBlur: 0.10, bgRefract: 0.90 }
        : k === 'liquid'
          ? { bgOpacity: 0.14, bgBlur: 0.58, bgRefract: 0.85 }
          : { bgOpacity: 0.50, bgBlur: 0.84, bgRefract: 0.50 };
      invoke('update_appearance', args).then(applySnapshot);
    };
  });
  el('slOpacity').oninput = (e) => {
    const v = Number(e.target.value) / 100;
    el('valOpacity').textContent = `${e.target.value}%`;
    if (ui.snap) { ui.snap.config.BgOpacity = v; applyThemeVars(ui.snap.config); }
  };
  el('slOpacity').onchange = (e) => invoke('update_appearance', { bgOpacity: Number(e.target.value) / 100 }).then(applySnapshot);
  el('slBlur').oninput = (e) => {
    const v = Number(e.target.value) / 100;
    el('valBlur').textContent = `${e.target.value}%`;
    if (ui.snap) { ui.snap.config.BgBlur = v; applyThemeVars(ui.snap.config); }
  };
  el('slBlur').onchange = (e) => invoke('update_appearance', { bgBlur: Number(e.target.value) / 100 }).then(applySnapshot);
  el('slRefract').oninput = (e) => {
    const v = Number(e.target.value) / 100;
    el('valRefract').textContent = `${e.target.value}%`;
    if (ui.snap) { ui.snap.config.BgRefract = v; applyThemeVars(ui.snap.config); }
  };
  el('slRefract').onchange = (e) => invoke('update_appearance', { bgRefract: Number(e.target.value) / 100 }).then(applySnapshot);

  el('baseDarkBtn').onclick = () => invoke('update_appearance', { baseTheme: 'dark' }).then(applySnapshot);
  el('baseLightBtn').onclick = () => invoke('update_appearance', { baseTheme: 'light' }).then(applySnapshot);
  el('accDefBtn').onclick = () => invoke('update_appearance', { accentMode: 'default' }).then(applySnapshot);
  el('accWpBtn').onclick = () => invoke('update_appearance', { accentMode: 'wallpaper' }).then(applySnapshot);
  el('setDefBtn').onclick = () => {
    if (ui.snap && ui.snap.active_device_id) {
      invoke('set_default_device', { deviceId: ui.snap.active_device_id }).then(applySnapshot);
    }
  };
  el('dockRightBtn').onclick = async () => {
    const pos = await invoke('dock_to_right');
    ui.wp.win_x = pos.x; ui.wp.win_y = pos.y;
    updateWallpaperGeometry();
    pushCardHitRect();
    showToast('已贴回屏幕右上角');
  };
  el('pinDesktopBtn').onclick = () => {
    const curTop = !!(ui.snap && ui.snap.config.TopMost);
    invoke('update_appearance', { topMost: !curTop }).then((s) => {
      applySnapshot(s);
      showToast(!curTop ? '已设为窗口置顶' : '已锁定贴桌面底层（不抢游戏与全屏）');
    });
  };

  // ==================== 监听 Rust 实时事件 ====================
  listen('window-moved', (ev) => {
    if (ev.payload) {
      ui.wp.win_x = ev.payload.x;
      ui.wp.win_y = ev.payload.y;
      updateWallpaperGeometry();
    }
  });
  listen('wallpaper-updated', (ev) => {
    if (ev.payload) {
      ui.wp = ev.payload;
      if (ev.payload.data_url) {
        const bg = `url("${ev.payload.data_url}")`;
        wpCore.style.backgroundImage = bg;
        wpBevel.style.backgroundImage = bg;
      }
      if (ui.snap) applySnapshot(ui.snap);
      updateWallpaperGeometry();
    }
  });
  listen('state-sync', (ev) => {
    if (ev.payload) applySnapshot(ev.payload);
  });
  listen('spectrum-frame', (ev) => {
    const f = ev.payload;
    if (!f || ui.mode === 'mini') return;
    for (let i = 0; i < Math.min(20, f.bars.length); i++) {
      specBars[i].style.height = `${f.bars[i].toFixed(1)}px`;
      specBars[i].classList.toggle('idle', !f.active_sound);
    }
  });
  listen('tray-toggle-mini', () => {
    setMode(ui.mode === 'mini' ? 'full' : 'mini', true);
  });

  // ==================== 启动加载 ====================
  async function boot() {
    try {
      const [wp, snap] = await Promise.all([
        invoke('get_wallpaper_payload'),
        invoke('get_initial_state')
      ]);
      ui.wp = wp;
      if (wp.data_url) {
        const bg = `url("${wp.data_url}")`;
        wpCore.style.backgroundImage = bg;
        wpBevel.style.backgroundImage = bg;
      }
      applySnapshot(snap);
      if (snap.config && snap.config.IsMiniMode) {
        ui.mode = 'mini';
        glassCard.setAttribute('data-mode', 'mini');
        glassCard.style.height = `${MINI_CARD_H}px`;
      } else {
        glassCard.style.height = `${measureFullCardHeight()}px`;
      }
      requestAnimationFrame(() => {
        updateWallpaperGeometry();
        pushCardHitRect();
      });
    } catch (e) {
      console.error('boot error', e);
    }
  }
  boot();
})();
