using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace AudioWidgetPro
{
    public class MainWindow : Window
    {
        // 方案 B：macOS 控制中心舒展方卡（292px 宽 · 34px 外圆角 · 15px 边距 · 19px 严格同心内圆角）
        private const double CardWidth = 292.0;
        private const double MiniWidth = 214.0;
        private const double ShadowPad = 14.0;
        private const double CardRadius = 34.0;
        private const double MiniRadius = 22.0;
        private const double InnerRadius = 19.0;

        // 纯静态无锯齿字体组合：英文数字走原生静态 Segoe UI，中文走静态 MiSans（彻底避开 .NET 4.8 不兼容的 -VF.ttf 可变字体）
        private static readonly FontFamily UiFont = new FontFamily("Segoe UI, MiSans, DengXian, Microsoft YaHei UI");
        private static readonly FontFamily UiFontBold = new FontFamily("Segoe UI Semibold, DengXian, Microsoft YaHei UI");
        private static readonly FontFamily MonoFont = new FontFamily("Segoe UI, Consolas");

        private readonly AppConfig _cfg;
        private readonly CoreAudioEngine _audio;
        private readonly FxSoundBridge _fx;
        private readonly SmtcBridge _smtc;
        private readonly BackgroundHunter _bgHunter;

        private IntPtr _hwnd = IntPtr.Zero;
        private HwndSource _hwndSource;
        private WinForms.NotifyIcon _trayIcon;
        private bool _reallyExiting = false;

        // 实时业务状态（全设备自动发现，零硬件写死，跨电脑通用）
        private List<AudioDeviceInfo> _realDevices = new List<AudioDeviceInfo>();
        private string _activeDeviceId = "";
        private string _desiredDeviceId = "";              // 用户主观期望的输出设备（掉线兜底切走时不覆盖）
        private string _autoFallbackFromDeviceId = "";     // 因息屏/拔线被迫临时切走的原始设备 ID，重连后自动回归
        private DateTime _lastAutoHealUtc = DateTime.MinValue;
        private DateTime _lastSwitchUtc = DateTime.MinValue;
        private DispatcherTimer _wakeHealTimer;
        private DispatcherTimer _returnOnlineTimer;
        private DispatcherTimer _powerBounceTimer;
        private bool _wasFullscreenPrev = false;
        private readonly AudioDeviceInfo[] _slotDevices = new AudioDeviceInfo[4];
        private bool _slot3IsMore = false;
        private DispatcherTimer _postSwitchTimer;
        private bool _fxPower = true;
        private string _fxPreset = "General";
        private List<string> _fxPresets = new List<string> { "\u74e6", "General", "Music", "Movies", "Bass Boost", "Gaming" };
        private bool _micMuted = false;
        private bool _masterMuted = false;
        private int _masterVol = 68;
        private bool _drawerOpen = false;
        private string _activeTab = "mixer"; // mixer | fx | look
        private bool _valRunning = false;
        private bool _fullscreenSleeping = false;

        // 5 套大师级高级色盘（0=苹果纯晶无色默认，1=鎏金香槟，2=祖母绿，3=勃艮第红宝，4=冰川铂蓝）
        private static readonly Color[] MasterPalette = new Color[]
        {
            Color.FromRgb(242, 246, 252),
            Color.FromRgb(230, 199, 139),
            Color.FromRgb(94, 208, 168),
            Color.FromRgb(224, 107, 130),
            Color.FromRgb(123, 184, 238)
        };
        private static readonly string[] MasterPaletteNames = new string[]
        {
            "纯晶白（苹果无色）",
            "鎏金香槟",
            "祖母绿",
            "勃艮第红宝",
            "冰川铂蓝"
        };

        // 壁纸光学折射玻璃 + 4 主色盘
        private List<Color> _wpPalette = new List<Color>
        {
            Color.FromRgb(230, 199, 139),
            Color.FromRgb(94, 208, 168),
            Color.FromRgb(123, 184, 238),
            Color.FromRgb(224, 107, 130)
        };
        private string _lastWallpaperSig = "";
        private BitmapImage _wpBitmap;
        private ImageBrush _wpBackdropBrush;
        private BlurEffect _wpBlurEffect;
        private bool _updatingGlassSliders = false;

        // 多声音源轮播状态（SMTC + CoreAudio 逐进程真实电平判定）
        private List<MediaInfo> _mediaSessions = new List<MediaInfo>();
        private int _mediaIndex = 0;
        private string _lockedSessionId = null;
        private bool _mediaDragging = false;
        private double _mediaDragStartX = 0;
        private double _mediaDragDelta = 0;
        private double _mediaViewportWidth = 240;
        private string _lastMediaRenderKey = "";
        private string _lastLoggedMediaSig = "";

        // 逐进程真实音频电平缓存（防网易云/抖音暂停假活跃，1.8s 节拍防抖 + 自动跟播状态）
        private readonly Dictionary<string, float> _latestPeakByProc = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> _lastSoundByProc = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _prevPlayingBySession = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private DateTime _lastPeakPollUtc = DateTime.MinValue;
        private DateTime _manualLockExpireUtc = DateTime.MinValue;
        private bool _fastAutoSwitchPending = false;

        // 整卡拖拽与边缘吸附
        private bool _pointerDownOnCard = false;
        private Point _dragStartPoint;
        private DispatcherTimer _snapTimer;
        private bool _snapping = false;

        // 定时器
        private DispatcherTimer _spectrumTimer;
        private DispatcherTimer _fxEngineTimer;
        private DispatcherTimer _syncTimer;
        private DispatcherTimer _bgTimer;
        private DispatcherTimer _toastTimer;
        private DispatcherTimer _bootTimer;
        private int _bootTries = 0;
        private BgScanResult _lastBgScan = new BgScanResult();
        private bool _bgBusy = false;

        // 20 柱实时频谱（内置引擎 10 段真 FFT 频谱插值 + 逐进程电平门控 + 静默自适应降频）
        private const int BarCount = 20;
        private readonly Rectangle[] _specBars = new Rectangle[BarCount];
        private readonly double[] _barHeights = new double[BarCount];
        private readonly float[] _fxSpec10 = new float[10];
        private double _specPhase = 0;
        private SolidColorBrush _cachedSpecBrush;
        private Color _cachedSpecColor = Colors.Transparent;
        private bool _specIdleSettled = false;
        private bool _specTimerSlow = false;
        private DateTime _lastFullscreenCheckUtc = DateTime.MinValue;
        private bool _cachedFullscreenState = false;
        private int _syncTickCount = 0;

        // 核心玻璃 UI 引用
        private Border _shadowBackplate;
        private DropShadowEffect _cardDropShadow;
        private Border _rootBorder;
        private Grid _glassClipHost;
        private Border _wpBackdropRect;
        private Border _tintOverlay;
        private Border _innerGlowRing;
        private Border _sheenOverlay;
        private Border _innerRimBorder;

        private Ellipse _statusDot;
        private TextBlock _statusText;
        private Border _valBadge;
        private Grid _bgHeaderWrap;
        private Button _bgHeaderBtn;
        private System.Windows.Shapes.Path _bgHeaderIcon;
        private Border _bgHeaderBadge;
        private TextBlock _bgHeaderBadgeText;
        private Button _collapseToMiniBtn;
        private System.Windows.Shapes.Path _collapseToMiniIcon;
        private StackPanel _fullContentStack;
        private Grid _miniDockGrid;
        private Button _miniDevBtn;
        private Ellipse _miniStatusDot;
        private System.Windows.Shapes.Path _miniDevIcon;
        private Button _miniVolBtn;
        private System.Windows.Shapes.Path _miniVolIcon;
        private TextBlock _miniVolText;
        private Button _miniPlayBtn;
        private System.Windows.Shapes.Path _miniPlayIcon;
        private Button _miniGameBtn;
        private System.Windows.Shapes.Path _miniGameIcon;
        private Button _miniExpandBtn;
        private System.Windows.Shapes.Path _miniExpandIcon;
        private bool _isMiniMode = false;
        private Border _bgDynamicBar;
        private Ellipse _bgDynamicPulse;
        private TextBlock _bgDynamicText;
        private TextBlock _bgDynamicMbText;
        private Button _bgDynamicCleanBtn;
        private Border _toastBanner;
        private TextBlock _toastText;

        private Border _mediaBox;
        private Border _mediaViewport;
        private StackPanel _mediaTrack;
        private TranslateTransform _mediaTrackTx;
        private TextBlock _specTag;
        private StackPanel _mediaDotsPanel;

        private readonly TileRefs[] _slotTiles = new TileRefs[4];

        // 双层精准裁切音量条（iOS 26 极简无字同心胶囊）
        private Border _volTrack;
        private Grid _volInnerGrid;
        private Border _volFill;
        private Grid _volOverlayFilled;
        private RectangleGeometry _volFilledTextClip;
        private System.Windows.Shapes.Path _volIconUnfilled;
        private TextBlock _volNumUnfilled;
        private System.Windows.Shapes.Path _volIconFilled;
        private TextBlock _volNumFilled;
        private bool _draggingVol = false;

        private Button _micBtn;
        private System.Windows.Shapes.Path _micIconPath;
        private TextBlock _micLabel;
        private Button _valBtn;
        private Button _drawerBtn;
        private System.Windows.Shapes.Path _drawerArrowPath;

        private Border _drawerPanel;
        private Border _tabBarBorder;
        private Button _tabMixerBtn, _tabFxBtn, _tabBgBtn, _tabLookBtn;
        private StackPanel _paneMixer, _paneFx, _paneBg, _paneLook;
        private StackPanel _sessionsHost;

        // 后台残留清理页 UI 引用（纯手动精准清理，绝不背着用户自动杀进程）
        private Border _bgTopCabin;
        private TextBlock _bgStatMain;
        private TextBlock _bgStatSub;
        private Button _bgRescanBtn;
        private Button _bgKillAllBtn;
        private Button _bgStyleBadgeBtn;
        private Button _bgStyleBarBtn;
        private StackPanel _bgListHost;
        private Button _bgRulesToggleBtn;
        private Border _bgRulesCabin;
        private WrapPanel _bgWhitelistWrap;
        private bool _bgRulesOpen = false;
        private Button _fxPowerBtn;
        private Button _fxTuneToggleBtn;
        private WrapPanel _presetWrap;
        private Border _fxTuneCabin;
        private Button _fxSubEffBtn, _fxSubEqBtn, _fxEqResetBtn;
        private Button _fxOverwriteBtn, _fxSaveAsBtn, _fxDeleteBtn;
        private Border _fxNameRow;
        private TextBox _fxNameBox;
        private Button _fxNameOkBtn, _fxNameCancelBtn;
        private bool _fxNameRowOpen = false;
        private bool _fxPresetManageMode = false;
        private bool _fxDeleteConfirm = false;
        private DispatcherTimer _fxDeleteResetTimer;
        private StackPanel _fxEffPane;
        private Grid _fxEqPane;
        private readonly Slider[] _fxEffSliders = new Slider[5];
        private readonly TextBlock[] _fxEffVals = new TextBlock[5];
        private readonly Border[] _fxEqFills = new Border[10];
        private readonly Border[] _fxEqTracks = new Border[10];
        private readonly TextBlock[] _fxEqDbLabels = new TextBlock[10];
        private readonly TextBlock[] _fxEqFreqLabels = new TextBlock[10];
        private bool _fxTuneOpen = false;
        private string _fxTuneSubTab = "eff"; // eff | eq
        private bool _syncingFxControls = false;

        // 行内展开式自定义游戏模式面板（彻底替代丑陋原生右键菜单）
        private Button _gameCfgToggleBtn;
        private Button _autoValBtn;
        private Border _gameCfgCabin;
        private WrapPanel _gamePresetWrap;
        private WrapPanel _gameDeviceWrap;
        private Button _gameMicToggleBtn;
        private Button _gameCleanToggleBtn;
        private Button _gameCompExitToggleBtn;
        private WrapPanel _gameCompanionsWrap;
        private bool _gameCfgOpen = false;

        // 外观页：质感预设 + 浓度/模糊双滑块分组舱 + 底板/主色
        private Border _lookGlassGroup;
        private Button _preCrystalBtn, _preLiquidBtn, _preMistBtn;
        private Slider _opacitySlider;
        private TextBlock _opacityValText;
        private Slider _blurSlider;
        private TextBlock _blurValText;
        private Button _baseDarkBtn, _baseLightBtn;
        private Button _accWpBtn, _accDefBtn;
        private Grid _swatchRow;
        private TextBlock _swatchRowLabel;
        private StackPanel _swatchesPanel;
        private TextBlock _defDeviceLabel;
        private Button _setCurrentAsDefaultBtn;
        private Button _topMostBtn;

        private readonly SolidColorBrush _accentSliderBrush = new SolidColorBrush(Color.FromRgb(242, 246, 252));
        private readonly SolidColorBrush _scrollThumbBrush = new SolidColorBrush(Color.FromArgb(118, 255, 255, 255));
        private static ControlTemplate _appleSliderTpl;

        private class TileRefs
        {
            public Button Button;
            public Border IconBg;
            public System.Windows.Shapes.Path IconPath;
            public Ellipse StatusDot;
            public TextBlock DefaultBadge;
            public TextBlock Title;
            public TextBlock Sub;
        }

        public MainWindow()
        {
            _cfg = ConfigStore.Load();
            _audio = new CoreAudioEngine();
            _fx = new FxSoundBridge();
            _smtc = new SmtcBridge();
            _bgHunter = new BackgroundHunter();

            _activeDeviceId = _cfg.CurrentDeviceId ?? "";
            _desiredDeviceId = _activeDeviceId;
            _isMiniMode = _cfg.IsMiniMode;
            _lastWallpaperSig = Win11Native.GetWallpaperSignature();
            _wpPalette = Win11Native.ExtractWallpaperPalette();
            _wpBitmap = Win11Native.LoadEnhancedWallpaperBitmap(640);

            Title = "AudioWidget Pro";
            Width = CardWidth + ShadowPad * 2;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = _cfg.TopMost;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            SnapsToDevicePixels = false;

            // 配合 app.manifest (PerMonitorV2 高分屏点对点渲染) + 100% 不透明壁纸玻璃底图上的硬件 ClearType 抗锯齿
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);
            FontFamily = UiFont;

            BuildUi();
            ApplyPosition();
            SetupTrayIcon();
            SetupTimers();

            _audio.DevicesChanged += OnCoreAudioChanged;
            MouseWheel += OnCardMouseWheel;
            LocationChanged += OnWindowLocationChanged;
            SizeChanged += delegate { UpdateWallpaperGlassViewbox(); };
            Loaded += OnWindowLoaded;
            Closing += OnWindowClosing;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwnd = new WindowInteropHelper(this).Handle;
            _hwndSource = HwndSource.FromHwnd(_hwnd);
            if (_hwndSource != null)
            {
                _hwndSource.AddHook(WndProc);
            }
            ApplyDesktopZOrder();

            Microsoft.Win32.SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;
            Microsoft.Win32.SystemEvents.SessionSwitch += OnSystemSessionSwitch;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnSystemDisplaySettingsChanged;

            ApplyTheme();
            UpdateWallpaperGlassViewbox();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (!_cfg.TopMost)
            {
                if (msg == Win11Native.WM_WINDOWPOSCHANGING)
                {
                    Win11Native.EnforceDesktopBottomInWindowPosChanging(lParam);
                }
                else if (msg == Win11Native.WM_MOUSEACTIVATE && !_fxNameRowOpen)
                {
                    handled = true;
                    return new IntPtr(Win11Native.MA_NOACTIVATE);
                }
            }
            return IntPtr.Zero;
        }

        private void ApplyDesktopZOrder()
        {
            Topmost = _cfg.TopMost;
            if (_hwnd == IntPtr.Zero) return;

            bool pinToDesktop = !_cfg.TopMost;
            Win11Native.ApplyToolWindowStyle(_hwnd, pinToDesktop && !_fxNameRowOpen);
            if (pinToDesktop)
            {
                Win11Native.ClearTopmostFlag(_hwnd);
                Win11Native.SendToDesktopBottom(_hwnd);
            }
        }

        private void OnSystemPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Resume)
            {
                Logger.Write("检测到系统从休眠/睡眠唤醒 -> 触发音频通道自检重握");
                ScheduleWakeAudioHeal(1400, "系统唤醒");
            }
        }

        private void OnSystemSessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock ||
                e.Reason == Microsoft.Win32.SessionSwitchReason.ConsoleConnect)
            {
                Logger.Write("检测到系统解锁/回到桌面 -> 触发音频通道自检重握");
                ScheduleWakeAudioHeal(1100, "系统解锁");
            }
        }

        private void OnSystemDisplaySettingsChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (!_cfg.TopMost) Win11Native.SendToDesktopBottom(_hwnd);
                UpdateWallpaperGlassViewbox();
                ScheduleWakeAudioHeal(1200, "显示器状态变更");
            }));
        }

        private void ScheduleWakeAudioHeal(int delayMs, string reason)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (_wakeHealTimer != null)
                {
                    _wakeHealTimer.Stop();
                    _wakeHealTimer = null;
                }
                _wakeHealTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delayMs) };
                _wakeHealTimer.Tick += delegate
                {
                    _wakeHealTimer.Stop();
                    _wakeHealTimer = null;
                    try
                    {
                        if (!_cfg.TopMost) Win11Native.SendToDesktopBottom(_hwnd);
                        RefreshDeviceMapFast();
                        _fx.NotifyDeviceChanged();

                        string targetId = !string.IsNullOrEmpty(_autoFallbackFromDeviceId)
                            ? _autoFallbackFromDeviceId
                            : (!string.IsNullOrEmpty(_desiredDeviceId) ? _desiredDeviceId : _activeDeviceId);
                        var target = FindDeviceById(targetId);
                        if (target != null)
                        {
                            Logger.Write("音频自愈触发(" + reason + ") -> 强制重握 " + target.FriendlyName);
                            _autoFallbackFromDeviceId = "";
                            SwitchToDevice(target, true, false, true);
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Write("音频唤醒自愈异常: " + ex.Message);
                    }
                };
                _wakeHealTimer.Start();
            }));
        }

        private Color GetAccentColor()
        {
            if (_cfg.AccentMode == "wallpaper" && _wpPalette != null && _wpPalette.Count > 0)
            {
                int idx = Math.Max(0, Math.Min(_wpPalette.Count - 1, _cfg.WallpaperSwatchIndex));
                return _wpPalette[idx];
            }
            int mIdx = Math.Max(0, Math.Min(MasterPalette.Length - 1, _cfg.MasterSwatchIndex));
            return MasterPalette[mIdx];
        }

        private bool IsClearWhiteAccent()
        {
            return (_cfg.AccentMode != "wallpaper" && _cfg.MasterSwatchIndex == 0);
        }

        private bool IsLightBase()
        {
            return _cfg.BaseTheme == "light";
        }

        // ============================================================
        // 构建方案 B · 292px / 34px 苹果同心液态玻璃界面
        // ============================================================
        private void BuildUi()
        {
            var outerWrap = new Grid
            {
                Margin = new Thickness(ShadowPad),
                Background = Brushes.Transparent
            };

            // 独立外阴影背板：严格向内缩进 3.5px，彻底杜绝黑色边缘从半透明液态玻璃边框缝隙漏出！
            _cardDropShadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 26,
                ShadowDepth = 6,
                Direction = 270,
                Opacity = 0.24
            };
            _shadowBackplate = new Border
            {
                Margin = new Thickness(3.5),
                CornerRadius = new CornerRadius(CardRadius - 3.5),
                Background = Brushes.Black,
                Effect = _cardDropShadow,
                CacheMode = new BitmapCache(),
                IsHitTestVisible = false
            };
            outerWrap.Children.Add(_shadowBackplate);

            _rootBorder = new Border
            {
                Width = CardWidth,
                CornerRadius = new CornerRadius(CardRadius),
                BorderThickness = new Thickness(1.4),
                Background = Brushes.Transparent,
                ClipToBounds = true
            };
            TextOptions.SetTextFormattingMode(_rootBorder, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(_rootBorder, TextRenderingMode.ClearType);
            RenderOptions.SetClearTypeHint(_rootBorder, ClearTypeHint.Enabled);

            _rootBorder.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                var src = e.OriginalSource as DependencyObject;
                if (IsSliderOrVolumeOrMedia(src)) return;
                _pointerDownOnCard = true;
                _dragStartPoint = e.GetPosition(this);
            };
            _rootBorder.PreviewMouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!_pointerDownOnCard || e.LeftButton != MouseButtonState.Pressed) return;
                var cur = e.GetPosition(this);
                if (Math.Abs(cur.X - _dragStartPoint.X) > 6 || Math.Abs(cur.Y - _dragStartPoint.Y) > 6)
                {
                    _pointerDownOnCard = false;
                    Win11Native.BeginDragWindow(_hwnd);
                }
            };
            _rootBorder.PreviewMouseLeftButtonUp += delegate { _pointerDownOnCard = false; };

            _glassClipHost = new Grid { ClipToBounds = true };
            _glassClipHost.SizeChanged += delegate
            {
                if (_glassClipHost.ActualWidth > 4 && _glassClipHost.ActualHeight > 4)
                {
                    double r = (_isMiniMode ? MiniRadius : CardRadius) - 1.3;
                    _glassClipHost.Clip = new RectangleGeometry(
                        new Rect(0, 0, _glassClipHost.ActualWidth, _glassClipHost.ActualHeight), r, r);
                    UpdateWallpaperGlassViewbox();
                }
            };

            // Layer A: 壁纸像素级精准折射模糊底层
            _wpBlurEffect = new BlurEffect
            {
                Radius = 31,
                KernelType = KernelType.Gaussian,
                RenderingBias = RenderingBias.Performance
            };
            _wpBackdropBrush = new ImageBrush
            {
                ImageSource = _wpBitmap,
                Stretch = Stretch.Fill,
                ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                Viewbox = new Rect(0, 0, 1, 1)
            };
            _wpBackdropRect = new Border
            {
                Margin = new Thickness(-44),
                Background = _wpBackdropBrush,
                Effect = _wpBlurEffect,
                CacheMode = new BitmapCache(),
                IsHitTestVisible = false
            };
            _glassClipHost.Children.Add(_wpBackdropRect);

            // Layer B: 独立底板浓度着色层 (0% ~ 100%)
            _tintOverlay = new Border { IsHitTestVisible = false };
            _glassClipHost.Children.Add(_tintOverlay);

            // Layer B2: 无缝羽化内光晕环（纯高斯羽化，彻底无硬切阶梯线，还原 iOS 26 弧面玻璃柔光）
            _innerGlowRing = new Border
            {
                Margin = new Thickness(-2),
                CornerRadius = new CornerRadius(CardRadius),
                BorderThickness = new Thickness(7),
                IsHitTestVisible = false,
                Effect = new BlurEffect { Radius = 14, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance },
                CacheMode = new BitmapCache()
            };
            _glassClipHost.Children.Add(_innerGlowRing);

            // Layer C: 顶部液态曲面反光层
            _sheenOverlay = new Border
            {
                Height = 70,
                VerticalAlignment = VerticalAlignment.Top,
                CornerRadius = new CornerRadius(CardRadius - 1, CardRadius - 1, 80, 80),
                IsHitTestVisible = false,
                Background = new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(68, 255, 255, 255), 0.0),
                        new GradientStop(Color.FromArgb(16, 255, 255, 255), 0.58),
                        new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0)
                    },
                    new Point(0.5, 0), new Point(0.5, 1))
            };
            _glassClipHost.Children.Add(_sheenOverlay);

            // Layer D: 顶/底 1px 镜面内高光丝线
            _innerRimBorder = new Border
            {
                CornerRadius = new CornerRadius(CardRadius - 1.3),
                BorderThickness = new Thickness(0, 1.2, 0, 0.9),
                IsHitTestVisible = false
            };
            _glassClipHost.Children.Add(_innerRimBorder);

            // Layer E: 前景交互内容（严格 15px 同心边距 + 显式开启 ClearTypeHint）
            var mainStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(15, 14, 15, 15)
            };
            _fullContentStack = mainStack;
            TextOptions.SetTextFormattingMode(mainStack, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(mainStack, TextRenderingMode.ClearType);
            RenderOptions.SetClearTypeHint(mainStack, ClearTypeHint.Enabled);

            // --- 顶部状态行（双击顶栏可一键折叠为袖珍悬浮岛） ---
            var headerGrid = new Grid { Margin = new Thickness(2, 0, 2, 10), Background = Brushes.Transparent };
            headerGrid.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ClickCount == 2 && !IsInsideButton(e.OriginalSource as DependencyObject))
                {
                    SetMiniMode(true, true);
                    e.Handled = true;
                }
            };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _statusDot = new Ellipse
            {
                Width = 9,
                Height = 9,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(_statusDot, 0);
            headerGrid.Children.Add(_statusDot);

            _statusText = new TextBlock
            {
                Text = "音频就绪",
                FontFamily = UiFontBold,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(_statusText, 1);
            headerGrid.Children.Add(_statusText);

            var rightHeader = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _valBadge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(196, 156, 36, 58)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 255, 198, 208)),
                BorderThickness = new Thickness(0.8),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(5, 1.5, 5, 1.5),
                Margin = new Thickness(4, 0, 0, 0),
                Visibility = Visibility.Collapsed,
                Child = new TextBlock
                {
                    Text = "FPS",
                    Foreground = Brushes.White,
                    FontFamily = MonoFont,
                    FontSize = 9.5,
                    FontWeight = FontWeights.Normal
                }
            };
            rightHeader.Children.Add(_valBadge);

            // 方案 2（默认）：顶栏极简圆形闪电微图标 + 残留角标（单击一键清杀，右键直达「后台」页）
            _bgHeaderWrap = new Grid
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _bgHeaderIcon = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(IconLibrary.Bolt),
                Fill = Brushes.White,
                Stretch = Stretch.Uniform,
                Width = 11.5,
                Height = 11.5
            };
            _bgHeaderBtn = MakeRoundedButton(_bgHeaderIcon, 11, new Thickness(0));
            _bgHeaderBtn.Width = 22;
            _bgHeaderBtn.Height = 22;
            _bgHeaderBtn.HorizontalAlignment = HorizontalAlignment.Center;
            _bgHeaderBtn.VerticalAlignment = VerticalAlignment.Center;
            _bgHeaderBtn.ToolTip = "后台残留清理：左键一键清杀，右键查看后台详情";
            _bgHeaderBtn.Click += delegate { RunManualCleanAll(); };
            _bgHeaderBtn.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                OpenDrawerToTab("bg");
            };
            _bgHeaderWrap.Children.Add(_bgHeaderBtn);

            _bgHeaderBadgeText = new TextBlock
            {
                Text = "0",
                Foreground = Brushes.White,
                FontFamily = MonoFont,
                FontSize = 8.5,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _bgHeaderBadge = new Border
            {
                MinWidth = 13,
                Height = 13,
                CornerRadius = new CornerRadius(6.5),
                Padding = new Thickness(3, 0, 3, 0),
                Background = new SolidColorBrush(Color.FromArgb(236, 225, 29, 72)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)),
                BorderThickness = new Thickness(0.9),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -2, -2, 0),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
                Child = _bgHeaderBadgeText
            };
            _bgHeaderWrap.Children.Add(_bgHeaderBadge);
            rightHeader.Children.Add(_bgHeaderWrap);

            // 折叠为方案 B 极致袖珍悬浮岛按钮（取代旧死横条，顶栏更精致对称）
            _collapseToMiniIcon = IconLibrary.CreateRawPath(IconLibrary.ChevronUp, 11.0, Brushes.White);
            _collapseToMiniBtn = MakeRoundedButton(_collapseToMiniIcon, 11, new Thickness(0));
            _collapseToMiniBtn.Width = 22;
            _collapseToMiniBtn.Height = 22;
            _collapseToMiniBtn.Margin = new Thickness(6, 0, 0, 0);
            _collapseToMiniBtn.VerticalAlignment = VerticalAlignment.Center;
            _collapseToMiniBtn.ToolTip = "折叠为袖珍悬浮岛（双击顶栏也可快速折叠）";
            _collapseToMiniBtn.Click += delegate { SetMiniMode(true, true); };
            rightHeader.Children.Add(_collapseToMiniBtn);
            Grid.SetColumn(rightHeader, 2);
            headerGrid.Children.Add(rightHeader);
            mainStack.Children.Add(headerGrid);

            // --- 轻量浮动提示条（柔雾通透液态玻璃） ---
            _toastBanner = new Border
            {
                CornerRadius = new CornerRadius(13),
                Padding = new Thickness(10, 5.5, 10, 5.5),
                Margin = new Thickness(0, 0, 0, 9),
                Background = new SolidColorBrush(Color.FromArgb(96, 15, 23, 42)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(68, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Visibility = Visibility.Collapsed
            };
            _toastText = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromArgb(238, 255, 255, 255)),
                FontFamily = UiFont,
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap
            };
            _toastBanner.Child = _toastText;
            mainStack.Children.Add(_toastBanner);

            // --- 方案 1（可选切换）：按需浮现灵动清理条（平时 0 元素，抓到残留才浮出，清完自动隐身） ---
            _bgDynamicBar = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(10, 5, 6, 5),
                Margin = new Thickness(0, 0, 0, 9),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed
            };
            var dynGrid = new Grid();
            dynGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            dynGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dynGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _bgDynamicPulse = new Ellipse
            {
                Width = 6.5,
                Height = 6.5,
                Fill = new SolidColorBrush(Color.FromRgb(251, 191, 36)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            };
            Grid.SetColumn(_bgDynamicPulse, 0);
            dynGrid.Children.Add(_bgDynamicPulse);

            var dynTextWrap = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _bgDynamicText = new TextBlock
            {
                Text = "0 组后台残留",
                FontFamily = UiFont,
                FontSize = 10.8,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _bgDynamicMbText = new TextBlock
            {
                Text = "",
                FontFamily = MonoFont,
                FontSize = 10,
                Opacity = 0.72,
                Margin = new Thickness(5, 0.5, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            dynTextWrap.Children.Add(_bgDynamicText);
            dynTextWrap.Children.Add(_bgDynamicMbText);
            dynTextWrap.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                OpenDrawerToTab("bg");
            };
            Grid.SetColumn(dynTextWrap, 1);
            dynGrid.Children.Add(dynTextWrap);

            _bgDynamicCleanBtn = CreatePillChip("一键清", delegate { RunManualCleanAll(); });
            _bgDynamicCleanBtn.Padding = new Thickness(9, 2.5, 9, 2.5);
            Grid.SetColumn(_bgDynamicCleanBtn, 2);
            dynGrid.Children.Add(_bgDynamicCleanBtn);

            _bgDynamicBar.Child = dynGrid;
            mainStack.Children.Add(_bgDynamicBar);

            // --- Layer 0: 顶部多声音源跟手轮播媒体舱（Canvas 承载水平轨道，彻底修复第 2 张空白 Bug！） ---
            _mediaBox = new Border
            {
                CornerRadius = new CornerRadius(InnerRadius),
                Padding = new Thickness(11, 10, 11, 9),
                Margin = new Thickness(0, 0, 0, 10),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Arrow,
                Visibility = Visibility.Collapsed
            };
            AttachMediaCarouselEvents();

            var mediaStack = new StackPanel();

            _mediaViewport = new Border { ClipToBounds = true, Height = 40 };
            _mediaViewport.SizeChanged += delegate
            {
                if (_mediaViewport.ActualWidth > 40)
                {
                    _mediaViewportWidth = _mediaViewport.ActualWidth;
                    _mediaViewport.Clip = new RectangleGeometry(new Rect(0, 0, _mediaViewport.ActualWidth, _mediaViewport.ActualHeight));
                    RebuildMediaTrackSlides(true);
                }
            };
            _mediaTrackTx = new TranslateTransform(0, 0);
            _mediaTrack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Height = 40,
                RenderTransform = _mediaTrackTx
            };
            // 用 Canvas 承载横向轮播轨道，赋予无限水平测量宽度，第 2/3/4 张卡绝不被挤没！
            var mediaCanvas = new Canvas { Height = 40, ClipToBounds = false };
            Canvas.SetLeft(_mediaTrack, 0);
            Canvas.SetTop(_mediaTrack, 0);
            mediaCanvas.Children.Add(_mediaTrack);
            _mediaViewport.Child = mediaCanvas;
            mediaStack.Children.Add(_mediaViewport);

            // 20 柱实时频谱 + 状态标（随 292px 宽度更舒展）
            var specRow = new Grid { Height = 18, Margin = new Thickness(0, 8, 0, 0) };
            specRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            specRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var barsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Bottom,
                Height = 16
            };
            for (int i = 0; i < BarCount; i++)
            {
                var r = new Rectangle
                {
                    Width = 5.4,
                    Height = 2,
                    RadiusX = 2.7,
                    RadiusY = 2.7,
                    Margin = new Thickness(0, 0, 3.8, 0),
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Fill = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255))
                };
                _specBars[i] = r;
                _barHeights[i] = 2;
                barsPanel.Children.Add(r);
            }
            Grid.SetColumn(barsPanel, 0);
            specRow.Children.Add(barsPanel);

            _specTag = new TextBlock
            {
                Text = "LIVE",
                FontFamily = MonoFont,
                FontSize = 10.5,
                FontWeight = FontWeights.Normal,
                Opacity = 0.90,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(6, 0, 1, 0)
            };
            Grid.SetColumn(_specTag, 1);
            specRow.Children.Add(_specTag);
            mediaStack.Children.Add(specRow);

            // 居中胶囊圆点指示器 ● ○ ○
            _mediaDotsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 7, 0, 0),
                Visibility = Visibility.Collapsed
            };
            mediaStack.Children.Add(_mediaDotsPanel);

            _mediaBox.Child = mediaStack;
            mainStack.Children.Add(_mediaBox);

            // --- Layer 1: 2x2 舒展通透琉璃磁贴 ---
            var tileGrid = new Grid();
            tileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            tileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            tileGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            tileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 4 个自适应动态磁贴（1~3 设备+内置音效 / 4 设备满格 / 5+ 设备含「更多」）
            int[,] pos = new int[,] { { 0, 0 }, { 0, 2 }, { 2, 0 }, { 2, 2 } };
            for (int si = 0; si < 4; si++)
            {
                int slotIdx = si;
                var tile = CreateTile(IconLibrary.SpeakerWave, "音频输出", "扫描中...", delegate { OnSlotTileClick(slotIdx); });
                tile.Button.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs ev)
                {
                    OnSlotTileRightClick(slotIdx);
                    ev.Handled = true;
                };
                Grid.SetRow(tile.Button, pos[si, 0]);
                Grid.SetColumn(tile.Button, pos[si, 1]);
                tileGrid.Children.Add(tile.Button);
                _slotTiles[si] = tile;
            }

            mainStack.Children.Add(tileGrid);

            // --- Layer 2: 苹果原生极简双层裁切液态音量胶囊（无冗余文字 + 同心圆端帽 + 零错位） ---
            _volTrack = new Border
            {
                Height = 39,
                CornerRadius = new CornerRadius(19.5),
                Margin = new Thickness(0, 10, 0, 0),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = "拖动或滚轮调音量 · 中键一键静音"
            };
            _volInnerGrid = new Grid();
            _volInnerGrid.SizeChanged += delegate
            {
                if (_volInnerGrid.ActualWidth > 4 && _volInnerGrid.ActualHeight > 4)
                {
                    double r = _volInnerGrid.ActualHeight / 2.0;
                    _volInnerGrid.Clip = new RectangleGeometry(new Rect(0, 0, _volInnerGrid.ActualWidth, _volInnerGrid.ActualHeight), r, r);
                    UpdateVolumeVisual();
                }
            };

            var volOverlayUnfilled = BuildVolumeTextLayer(out _volIconUnfilled, out _volNumUnfilled);
            _volInnerGrid.Children.Add(volOverlayUnfilled);

            _volFill = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = 140,
                CornerRadius = new CornerRadius(18.5)
            };
            _volInnerGrid.Children.Add(_volFill);

            _volFilledTextClip = new RectangleGeometry(new Rect(0, 0, 140, 37), 18.5, 18.5);
            _volOverlayFilled = BuildVolumeTextLayer(out _volIconFilled, out _volNumFilled);
            _volOverlayFilled.Clip = _volFilledTextClip;
            _volInnerGrid.Children.Add(_volOverlayFilled);

            _volTrack.Child = _volInnerGrid;

            _volTrack.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                _draggingVol = true;
                _volTrack.CaptureMouse();
                ApplyVolumeFromMouse(e.GetPosition(_volTrack).X);
                e.Handled = true;
            };
            _volTrack.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (_draggingVol && e.LeftButton == MouseButtonState.Pressed)
                {
                    ApplyVolumeFromMouse(e.GetPosition(_volTrack).X);
                }
            };
            _volTrack.MouseLeftButtonUp += delegate
            {
                if (_draggingVol)
                {
                    _draggingVol = false;
                    _volTrack.ReleaseMouseCapture();
                    SaveCurrentDeviceVolume();
                }
            };
            _volTrack.MouseDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.Middle)
                {
                    _masterMuted = !_masterMuted;
                    _audio.SetMasterMuted(_masterMuted);
                    UpdateVolumeVisual();
                    ShowToast(_masterMuted ? "已一键静音" : "已恢复声音");
                    e.Handled = true;
                }
            };
            mainStack.Children.Add(_volTrack);

            // --- Layer 3: 底部 3 枚舒展全胶囊键 ---
            var pillGrid = new Grid { Margin = new Thickness(0, 9, 0, 0) };
            pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7) });
            pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7) });
            pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _micBtn = CreateCapsulePill(IconLibrary.Mic, "麦开", out _micIconPath, out _micLabel);
            _micBtn.Click += delegate { ToggleMicMute(); };
            Grid.SetColumn(_micBtn, 0);
            pillGrid.Children.Add(_micBtn);

            System.Windows.Shapes.Path valIco; TextBlock valLbl;
            _valBtn = CreateCapsulePill(IconLibrary.Bolt, "游戏", out valIco, out valLbl);
            // 克制暗石榴红琉璃玻璃（平时与纯晶液态玻璃融为一体，不撞色不刺眼）
            _valBtn.Background = new LinearGradientBrush(
                Color.FromArgb(166, 168, 42, 64),
                Color.FromArgb(178, 118, 24, 42), 45);
            _valBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(115, 255, 198, 208));
            _valBtn.Foreground = Brushes.White;
            valIco.Fill = Brushes.White;
            _valBtn.ToolTip = "一键切耳机 + 挂内置「瓦」FPS 听声辨位预设 + 恢复游戏音量 + 开麦";
            _valBtn.Click += delegate { TriggerValorantMode(false); };
            Grid.SetColumn(_valBtn, 2);
            pillGrid.Children.Add(_valBtn);

            TextBlock dLbl;
            _drawerBtn = CreateCapsulePill(IconLibrary.ChevronDown, "混音", out _drawerArrowPath, out dLbl);
            _drawerBtn.Click += delegate { ToggleDrawer(); };
            Grid.SetColumn(_drawerBtn, 4);
            pillGrid.Children.Add(_drawerBtn);

            mainStack.Children.Add(pillGrid);

            // --- Layer 4: 下拉全能抽屉（紧凑分组布局，彻底告别细长条） ---
            _drawerPanel = new Border
            {
                Margin = new Thickness(0, 11, 0, 0),
                Padding = new Thickness(0, 10, 0, 0),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Visibility = Visibility.Collapsed
            };
            var drawerStack = new StackPanel();

            _tabBarBorder = new Border
            {
                CornerRadius = new CornerRadius(15),
                Padding = new Thickness(3),
                Margin = new Thickness(0, 0, 0, 9)
            };
            var tabGrid = new Grid();
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _tabMixerBtn = CreateTabButton("分应用", delegate { SwitchDrawerTab("mixer"); });
            _tabFxBtn = CreateTabButton("音效", delegate { SwitchDrawerTab("fx"); });
            _tabBgBtn = CreateTabButton("后台", delegate { SwitchDrawerTab("bg"); });
            _tabLookBtn = CreateTabButton("外观", delegate { SwitchDrawerTab("look"); });
            Grid.SetColumn(_tabMixerBtn, 0);
            Grid.SetColumn(_tabFxBtn, 1);
            Grid.SetColumn(_tabBgBtn, 2);
            Grid.SetColumn(_tabLookBtn, 3);
            tabGrid.Children.Add(_tabMixerBtn);
            tabGrid.Children.Add(_tabFxBtn);
            tabGrid.Children.Add(_tabBgBtn);
            tabGrid.Children.Add(_tabLookBtn);
            _tabBarBorder.Child = tabGrid;
            drawerStack.Children.Add(_tabBarBorder);

            // Tab A: 分应用混音器
            _paneMixer = new StackPanel();
            _sessionsHost = new StackPanel();
            _paneMixer.Children.Add(_sessionsHost);
            drawerStack.Children.Add(_paneMixer);

            // Tab B: 内置音效调音台（默认极简不臃肿，点「精调」才展开 5 效 / 10 段 EQ 舱）
            _paneFx = new StackPanel { Visibility = Visibility.Collapsed };
            var fxTop = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            fxTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fxTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            fxTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            fxTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            fxTop.Children.Add(new TextBlock
            {
                Text = "内置音效引擎",
                FontFamily = UiFont,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.90
            });
            _fxTuneToggleBtn = CreatePillChip("精调 ▾", delegate { ToggleFxTuneCabin(); });
            Grid.SetColumn(_fxTuneToggleBtn, 1);
            fxTop.Children.Add(_fxTuneToggleBtn);
            _fxPowerBtn = CreatePillChip("已开启", delegate { ToggleFxPowerAsync(); });
            Grid.SetColumn(_fxPowerBtn, 3);
            fxTop.Children.Add(_fxPowerBtn);
            _paneFx.Children.Add(fxTop);

            _presetWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            _paneFx.Children.Add(_presetWrap);

            // 可折叠紧凑精调舱（默认收起，绝不拉长卡片）
            _fxTuneCabin = new Border
            {
                CornerRadius = new CornerRadius(15),
                Padding = new Thickness(9, 8, 9, 8),
                Margin = new Thickness(0, 0, 0, 8),
                BorderThickness = new Thickness(1),
                Visibility = Visibility.Collapsed
            };
            var tuneStack = new StackPanel();

            var tuneHdr = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            tuneHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tuneHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            tuneHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tuneHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tuneHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _fxSubEffBtn = CreatePillChip("5 效", delegate { SwitchFxTuneSubTab("eff"); });
            _fxSubEqBtn = CreatePillChip("10 段 EQ", delegate { SwitchFxTuneSubTab("eq"); });
            _fxEqResetBtn = CreatePillChip("全部归零", delegate
            {
                _fx.ResetAllFlat();
                SyncTuningControlsFromEngine();
                ShowToast("5 效与 10 段 EQ 已全部归零平直");
            });

            Grid.SetColumn(_fxSubEffBtn, 0);
            Grid.SetColumn(_fxSubEqBtn, 2);
            Grid.SetColumn(_fxEqResetBtn, 4);
            tuneHdr.Children.Add(_fxSubEffBtn);
            tuneHdr.Children.Add(_fxSubEqBtn);
            tuneHdr.Children.Add(_fxEqResetBtn);
            tuneStack.Children.Add(tuneHdr);

            // 子页 1: 原厂 5 效精调（Clarity / Ambience / Surround / DynamicBoost / Bass）
            _fxEffPane = new StackPanel();
            string[] effNames = new string[] { "清晰度", "环境感", "环绕声", "动态", "低音" };
            for (int ei = 0; ei < 5; ei++)
            {
                int idx = ei;
                var erow = new Grid { Margin = new Thickness(0, 0, 0, ei < 4 ? 4 : 0) };
                erow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
                erow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                erow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });

                erow.Children.Add(new TextBlock
                {
                    Text = effNames[ei],
                    FontFamily = UiFont,
                    FontSize = 10.5,
                    Opacity = 0.86,
                    VerticalAlignment = VerticalAlignment.Center
                });

                var sl = CreateAppleSlider(0, 100, 0);
                sl.Margin = new Thickness(4, 0, 4, 0);
                sl.ValueChanged += delegate(object s, RoutedPropertyChangedEventArgs<double> ev)
                {
                    if (_syncingFxControls) return;
                    float val = (float)(Math.Round(ev.NewValue) / 10.0);
                    _fxEffVals[idx].Text = val.ToString("0.0");
                    _fx.SetEffect(idx, val);
                };
                Grid.SetColumn(sl, 1);
                erow.Children.Add(sl);
                _fxEffSliders[ei] = sl;

                var vtxt = new TextBlock
                {
                    Text = "0.0",
                    FontFamily = MonoFont,
                    FontSize = 10,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = 0.86
                };
                Grid.SetColumn(vtxt, 2);
                erow.Children.Add(vtxt);
                _fxEffVals[ei] = vtxt;

                _fxEffPane.Children.Add(erow);
            }
            tuneStack.Children.Add(_fxEffPane);

            // 子页 2: 紧凑 10 段竖条 EQ（总高仅 ~100px，拖动或滚轮调 ±12dB，右键归零）
            _fxEqPane = new Grid { Visibility = Visibility.Collapsed };
            for (int bi = 0; bi < 10; bi++)
            {
                _fxEqPane.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                int bandIdx = bi;

                var col = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center };
                var dbTxt = new TextBlock
                {
                    Text = "0",
                    FontFamily = MonoFont,
                    FontSize = 8.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Opacity = 0.82,
                    Margin = new Thickness(0, 0, 0, 3)
                };
                _fxEqDbLabels[bi] = dbTxt;
                col.Children.Add(dbTxt);

                var track = new Border
                {
                    Width = 14,
                    Height = 64,
                    CornerRadius = new CornerRadius(7),
                    Background = new SolidColorBrush(Color.FromArgb(46, 0, 0, 0)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(44, 255, 255, 255)),
                    BorderThickness = new Thickness(0.8),
                    Cursor = Cursors.Hand,
                    ClipToBounds = true,
                    ToolTip = "上下拖动或滚轮调增益 (±12dB) · 右键归零"
                };
                var trackHost = new Grid();
                // 0dB 中线
                var midLine = new Border
                {
                    Height = 1,
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(Color.FromArgb(62, 255, 255, 255)),
                    IsHitTestVisible = false
                };
                trackHost.Children.Add(midLine);

                var fill = new Border
                {
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Height = 32,
                    CornerRadius = new CornerRadius(6),
                    Background = _accentSliderBrush,
                    IsHitTestVisible = false
                };
                trackHost.Children.Add(fill);
                track.Child = trackHost;
                _fxEqTracks[bi] = track;
                _fxEqFills[bi] = fill;

                bool draggingBand = false;
                track.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs ev)
                {
                    draggingBand = true;
                    track.CaptureMouse();
                    ApplyEqFromPointer(bandIdx, ev.GetPosition(track).Y, track.ActualHeight);
                    ev.Handled = true;
                };
                track.MouseMove += delegate(object s, MouseEventArgs ev)
                {
                    if (draggingBand && ev.LeftButton == MouseButtonState.Pressed)
                    {
                        ApplyEqFromPointer(bandIdx, ev.GetPosition(track).Y, track.ActualHeight);
                    }
                };
                track.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs ev)
                {
                    if (draggingBand)
                    {
                        draggingBand = false;
                        track.ReleaseMouseCapture();
                    }
                };
                track.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs ev)
                {
                    _fx.SetEqGain(bandIdx, 0.0f);
                    UpdateEqBarVisual(bandIdx, 0.0f);
                    ev.Handled = true;
                };
                track.MouseWheel += delegate(object s, MouseWheelEventArgs ev)
                {
                    float[] freqs, gains;
                    _fx.GetEqBands(out freqs, out gains);
                    float cur = (bandIdx < gains.Length) ? gains[bandIdx] : 0.0f;
                    float next = Math.Max(-12.0f, Math.Min(12.0f, (float)Math.Round(cur + (ev.Delta > 0 ? 1.0f : -1.0f))));
                    _fx.SetEqGain(bandIdx, next);
                    UpdateEqBarVisual(bandIdx, next);
                    ev.Handled = true;
                };
                col.Children.Add(track);

                var fqTxt = new TextBlock
                {
                    Text = "",
                    FontFamily = MonoFont,
                    FontSize = 7.8,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Opacity = 0.68,
                    Margin = new Thickness(0, 3, 0, 0)
                };
                _fxEqFreqLabels[bi] = fqTxt;
                col.Children.Add(fqTxt);

                Grid.SetColumn(col, bi);
                _fxEqPane.Children.Add(col);
            }
            tuneStack.Children.Add(_fxEqPane);

            // 精调舱底栏：覆盖保存 / 另存为自定义 / 二次确认删除（零原生弹窗）
            var tuneActionBar = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            tuneActionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tuneActionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var leftActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _fxOverwriteBtn = CreatePillChip("覆盖保存", delegate { OverwriteCurrentUserPreset(); });
            _fxOverwriteBtn.Margin = new Thickness(0, 0, 5, 0);
            _fxSaveAsBtn = CreatePillChip("另存为...", delegate { OpenInlinePresetNameRow(false); });
            leftActions.Children.Add(_fxOverwriteBtn);
            leftActions.Children.Add(_fxSaveAsBtn);
            Grid.SetColumn(leftActions, 0);
            tuneActionBar.Children.Add(leftActions);

            _fxDeleteBtn = CreatePillChip("删除", delegate { HandleDeleteCurrentPresetClick(); });
            _fxDeleteBtn.ToolTip = "仅支持删除自定义预设，连点两次确认删除";
            Grid.SetColumn(_fxDeleteBtn, 1);
            tuneActionBar.Children.Add(_fxDeleteBtn);
            tuneStack.Children.Add(tuneActionBar);

            // 内嵌轻玻璃预设命名输入框（点击「另存为」或「+ 自定义」原地展开，回车即存）
            _fxNameRow = new Border
            {
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(6, 4, 5, 4),
                Margin = new Thickness(0, 7, 0, 0),
                BorderThickness = new Thickness(1),
                Visibility = Visibility.Collapsed
            };
            var nameGrid = new Grid();
            nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _fxNameBox = new TextBox
            {
                FontFamily = UiFont,
                FontSize = 11,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(2, 1, 2, 1),
                MaxLength = 20
            };
            _fxNameBox.KeyDown += delegate(object s, KeyEventArgs ke)
            {
                if (ke.Key == Key.Enter)
                {
                    ke.Handled = true;
                    ConfirmSaveNamedPreset();
                }
                else if (ke.Key == Key.Escape)
                {
                    ke.Handled = true;
                    CloseInlinePresetNameRow();
                }
            };
            Grid.SetColumn(_fxNameBox, 0);
            nameGrid.Children.Add(_fxNameBox);

            _fxNameOkBtn = CreatePillChip("保存", delegate { ConfirmSaveNamedPreset(); });
            Grid.SetColumn(_fxNameOkBtn, 2);
            nameGrid.Children.Add(_fxNameOkBtn);

            _fxNameCancelBtn = CreatePillChip("取消", delegate { CloseInlinePresetNameRow(); });
            Grid.SetColumn(_fxNameCancelBtn, 4);
            nameGrid.Children.Add(_fxNameCancelBtn);

            _fxNameRow.Child = nameGrid;
            tuneStack.Children.Add(_fxNameRow);

            _fxTuneCabin.Child = tuneStack;
            _paneFx.Children.Add(_fxTuneCabin);

            // 游戏模式行（极简 1 行：点击 ⚡ 预设胶囊原地展开液态玻璃自定义面板，告别丑右键）
            var autoValRow = new Grid { Margin = new Thickness(0, 2, 0, 0) };
            autoValRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            autoValRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            autoValRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            autoValRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            autoValRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            autoValRow.Children.Add(new TextBlock
            {
                Text = "游戏模式",
                FontFamily = UiFont,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.86
            });

            _gameCfgToggleBtn = CreatePillChip("\u26A1 瓦 ▾", delegate { ToggleGameCfgCabin(); });
            _gameCfgToggleBtn.HorizontalAlignment = HorizontalAlignment.Left;
            _gameCfgToggleBtn.ToolTip = "点击自定义游戏模式绑定的预设、输出设备与开麦行为";
            Grid.SetColumn(_gameCfgToggleBtn, 2);
            autoValRow.Children.Add(_gameCfgToggleBtn);

            _autoValBtn = CreatePillChip(_cfg.AutoValorant ? "自动:开" : "自动:关", delegate
            {
                _cfg.AutoValorant = !_cfg.AutoValorant;
                ConfigStore.Save(_cfg);
                RefreshDrawerControls();
                ShowToast(_cfg.AutoValorant ? "已开启 FPS 游戏进程自动联动（瓦/CS2/Apex 等）" : "已关闭游戏自动联动");
            });
            _autoValBtn.ToolTip = "检测到 FPS 游戏启动时自动切入游戏模式，退出自动恢复默认设备";
            Grid.SetColumn(_autoValBtn, 4);
            autoValRow.Children.Add(_autoValBtn);
            _paneFx.Children.Add(autoValRow);

            // 行内可折叠游戏模式自定义玻璃舱（预设 / 目标设备 / 开麦）
            _gameCfgCabin = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(9, 8, 9, 8),
                Margin = new Thickness(0, 6, 0, 2),
                BorderThickness = new Thickness(1),
                Visibility = Visibility.Collapsed
            };
            var gameStack = new StackPanel();
            gameStack.Children.Add(new TextBlock
            {
                Text = "绑定游戏预设（滚轮翻看全部）",
                FontFamily = UiFont,
                FontSize = 10,
                Opacity = 0.72,
                Margin = new Thickness(0, 0, 0, 4)
            });
            _gamePresetWrap = new WrapPanel();
            var gamePresetScroll = CreateMacScrollViewer(_gamePresetWrap, 62, new Thickness(0, 0, 0, 6));
            gameStack.Children.Add(gamePresetScroll);

            gameStack.Children.Add(new TextBlock
            {
                Text = "目标输出设备",
                FontFamily = UiFont,
                FontSize = 10,
                Opacity = 0.72,
                Margin = new Thickness(0, 0, 0, 4)
            });
            _gameDeviceWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            gameStack.Children.Add(_gameDeviceWrap);

            // 通用游戏伴侣联动启动（支持任意程序，如 Pavise / 加速器 / 语音等）
            gameStack.Children.Add(new TextBlock
            {
                Text = "联动启动伴侣（进游自动开 · 豁免清理）",
                FontFamily = UiFont,
                FontSize = 10,
                Opacity = 0.72,
                Margin = new Thickness(0, 0, 0, 4)
            });
            _gameCompanionsWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            gameStack.Children.Add(_gameCompanionsWrap);

            // 3 项二元开关合并为紧凑 1 行三颗点按反转胶囊
            var gameSwitchGrid = new Grid { Margin = new Thickness(0, 1, 0, 0) };
            gameSwitchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gameSwitchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            gameSwitchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gameSwitchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            gameSwitchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _gameMicToggleBtn = CreatePillChip("自动开麦", delegate
            {
                _cfg.GameModeAutoUnmuteMic = !_cfg.GameModeAutoUnmuteMic;
                ConfigStore.Save(_cfg);
                RefreshGameCfgPanel();
                UpdateGamePresetLabels();
                ShowToast(_cfg.GameModeAutoUnmuteMic ? "游戏模式：进入时自动开麦" : "游戏模式：进入时保持麦克风原状");
            });
            _gameMicToggleBtn.Padding = new Thickness(4, 4, 4, 4);
            _gameMicToggleBtn.ToolTip = "亮起：进游戏自动取消麦克风静音；暗态：保持原状";
            Grid.SetColumn(_gameMicToggleBtn, 0);
            gameSwitchGrid.Children.Add(_gameMicToggleBtn);

            _gameCleanToggleBtn = CreatePillChip("进游清后台", delegate
            {
                _cfg.GameModeCleanBg = !_cfg.GameModeCleanBg;
                ConfigStore.Save(_cfg);
                RefreshGameCfgPanel();
                UpdateGamePresetLabels();
                ShowToast(_cfg.GameModeCleanBg ? "游戏模式：进入时顺手清理后台残留" : "游戏模式：进入时不清理后台");
            });
            _gameCleanToggleBtn.Padding = new Thickness(4, 4, 4, 4);
            _gameCleanToggleBtn.ToolTip = "亮起：切入游戏模式时顺手清理无窗后台残留";
            Grid.SetColumn(_gameCleanToggleBtn, 2);
            gameSwitchGrid.Children.Add(_gameCleanToggleBtn);

            _gameCompExitToggleBtn = CreatePillChip("退游关伴侣", delegate
            {
                _cfg.GameModeCloseCompanionsOnExit = !_cfg.GameModeCloseCompanionsOnExit;
                ConfigStore.Save(_cfg);
                RefreshGameCfgPanel();
                ShowToast(_cfg.GameModeCloseCompanionsOnExit ? "退游后自动关闭已绑定的伴侣程序" : "退游后伴侣程序保持运行");
            });
            _gameCompExitToggleBtn.Padding = new Thickness(4, 4, 4, 4);
            _gameCompExitToggleBtn.ToolTip = "暗态（默认）：退游后伴侣保持运行；亮起：退游自动关闭伴侣";
            Grid.SetColumn(_gameCompExitToggleBtn, 4);
            gameSwitchGrid.Children.Add(_gameCompExitToggleBtn);

            gameStack.Children.Add(gameSwitchGrid);

            _gameCfgCabin.Child = gameStack;
            _paneFx.Children.Add(_gameCfgCabin);
            drawerStack.Children.Add(_paneFx);

            // Tab C: 后台残留清理（纯手动精准清理，只展示只能在任务管理器看到的残留缓存）
            _paneBg = new StackPanel { Visibility = Visibility.Collapsed };

            _bgTopCabin = new Border
            {
                CornerRadius = new CornerRadius(13),
                Padding = new Thickness(9, 7, 9, 7),
                Margin = new Thickness(0, 0, 0, 7),
                BorderThickness = new Thickness(1)
            };
            var bgTopGrid = new Grid();
            bgTopGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bgTopGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bgTopGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            bgTopGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var bgStatStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _bgStatMain = new TextBlock
            {
                Text = "后台很干净",
                FontFamily = UiFontBold,
                FontSize = 11.2,
                FontWeight = FontWeights.SemiBold
            };
            _bgStatSub = new TextBlock
            {
                Text = "未发现无窗残留缓存",
                FontFamily = MonoFont,
                FontSize = 9.5,
                Opacity = 0.72,
                Margin = new Thickness(0, 1, 0, 0)
            };
            bgStatStack.Children.Add(_bgStatMain);
            bgStatStack.Children.Add(_bgStatSub);
            Grid.SetColumn(bgStatStack, 0);
            bgTopGrid.Children.Add(bgStatStack);

            _bgRescanBtn = CreatePillChip("刷新", delegate
            {
                RunBgScan();
                RefreshBgDrawerUi();
                ShowToast("已重新扫描后台残留");
            });
            _bgRescanBtn.ToolTip = "立即重新扫描只能在任务管理器看到的无窗残留";
            Grid.SetColumn(_bgRescanBtn, 1);
            bgTopGrid.Children.Add(_bgRescanBtn);

            _bgKillAllBtn = CreatePillChip("全清", delegate { RunManualCleanAll(); });
            _bgKillAllBtn.ToolTip = "手动一键结束当前列表内全部普通权限后台残留（白名单/发声/游戏伴侣豁免）";
            Grid.SetColumn(_bgKillAllBtn, 3);
            bgTopGrid.Children.Add(_bgKillAllBtn);

            _bgTopCabin.Child = bgTopGrid;
            _paneBg.Children.Add(_bgTopCabin);

            // 残留列表容器（带最大高度限制 + macOS 3px 极细药丸滚动条）
            _bgListHost = new StackPanel();
            var bgScroll = CreateMacScrollViewer(_bgListHost, 196, new Thickness(0, 0, 0, 7));
            _paneBg.Children.Add(bgScroll);

            // 入口形态切换行（默认方案 2 顶栏角标 / 可一键切方案 1 灵动条）
            var bgEntryRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            bgEntryRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bgEntryRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bgEntryRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            bgEntryRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bgEntryRow.Children.Add(new TextBlock
            {
                Text = "主卡入口样式",
                FontFamily = UiFont,
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.78
            });
            _bgStyleBadgeBtn = CreatePillChip("顶栏角标", delegate
            {
                _cfg.BgEntryStyle = "badge";
                ConfigStore.Save(_cfg);
                UpdateBgIndicators();
                RefreshDrawerControls();
                ShowToast("已切为顶栏极简角标（高度固定）");
            });
            Grid.SetColumn(_bgStyleBadgeBtn, 1);
            bgEntryRow.Children.Add(_bgStyleBadgeBtn);

            _bgStyleBarBtn = CreatePillChip("灵动条", delegate
            {
                _cfg.BgEntryStyle = "bar";
                ConfigStore.Save(_cfg);
                UpdateBgIndicators();
                RefreshDrawerControls();
                ShowToast("已切为按需浮现灵动条（有残留才显示）");
            });
            Grid.SetColumn(_bgStyleBarBtn, 3);
            bgEntryRow.Children.Add(_bgStyleBarBtn);
            _paneBg.Children.Add(bgEntryRow);

            // 行内可折叠「永久白名单」管理栏
            _bgRulesToggleBtn = MakeRoundedButton(null, 10, new Thickness(9, 5, 9, 5));
            _bgRulesToggleBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            _bgRulesToggleBtn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _bgRulesToggleBtn.Click += delegate
            {
                _bgRulesOpen = !_bgRulesOpen;
                RefreshBgRulesPanel();
            };
            _paneBg.Children.Add(_bgRulesToggleBtn);

            _bgRulesCabin = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(8, 7, 8, 7),
                Margin = new Thickness(0, 5, 0, 0),
                BorderThickness = new Thickness(1),
                Visibility = Visibility.Collapsed
            };
            var rulesStack = new StackPanel();
            rulesStack.Children.Add(new TextBlock
            {
                Text = "永久白名单（点击胶囊移出）",
                FontFamily = UiFont,
                FontSize = 9.8,
                Opacity = 0.72,
                Margin = new Thickness(0, 0, 0, 4)
            });
            _bgWhitelistWrap = new WrapPanel();
            rulesStack.Children.Add(_bgWhitelistWrap);
            _bgRulesCabin.Child = rulesStack;
            _paneBg.Children.Add(_bgRulesCabin);

            drawerStack.Children.Add(_paneBg);

            // Tab C: 外观（紧凑玻璃质感分组舱：3 预设 + 浓度/模糊独立双滑块 + 主题色盘 + 默认设置）
            _paneLook = new StackPanel { Visibility = Visibility.Collapsed };

            // 分组舱：一键质感预设 + 浓度 & 模糊独立双滑块
            _lookGlassGroup = new Border
            {
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(10, 9, 10, 9),
                Margin = new Thickness(0, 0, 0, 8),
                BorderThickness = new Thickness(1)
            };
            var glassGrpStack = new StackPanel();

            var preGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            preGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            preGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            preGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            preGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            preGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _preCrystalBtn = CreatePillChip("水晶", delegate { ApplyGlassPreset(0.00, 0.10, "已切「水晶」极清透质感"); });
            _preLiquidBtn = CreatePillChip("液态玻璃", delegate { ApplyGlassPreset(0.16, 0.68, "已切「液态玻璃」苹果质感"); });
            _preMistBtn = CreatePillChip("深雾", delegate { ApplyGlassPreset(0.54, 0.84, "已切「深雾」高对比磨砂"); });
            Grid.SetColumn(_preCrystalBtn, 0);
            Grid.SetColumn(_preLiquidBtn, 2);
            Grid.SetColumn(_preMistBtn, 4);
            preGrid.Children.Add(_preCrystalBtn);
            preGrid.Children.Add(_preLiquidBtn);
            preGrid.Children.Add(_preMistBtn);
            glassGrpStack.Children.Add(preGrid);

            // 紧凑行：底板浓度
            var opRow = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            opRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            opRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            opRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            opRow.Children.Add(new TextBlock
            {
                Text = "底板浓度",
                FontFamily = UiFont,
                FontSize = 10.5,
                Opacity = 0.86,
                VerticalAlignment = VerticalAlignment.Center
            });
            _opacitySlider = CreateAppleSlider(0, 100, Math.Round(_cfg.BgOpacity * 100));
            _opacitySlider.Margin = new Thickness(4, 0, 4, 0);
            _opacitySlider.ValueChanged += delegate(object s, RoutedPropertyChangedEventArgs<double> ev)
            {
                if (_updatingGlassSliders) return;
                _cfg.BgOpacity = Math.Round(ev.NewValue) / 100.0;
                _opacityValText.Text = ((int)Math.Round(ev.NewValue)) + "%";
                ApplyTheme();
                ConfigStore.Save(_cfg);
            };
            Grid.SetColumn(_opacitySlider, 1);
            opRow.Children.Add(_opacitySlider);
            _opacityValText = new TextBlock
            {
                Text = ((int)Math.Round(_cfg.BgOpacity * 100)) + "%",
                FontFamily = MonoFont,
                FontSize = 10.5,
                FontWeight = FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_opacityValText, 2);
            opRow.Children.Add(_opacityValText);
            glassGrpStack.Children.Add(opRow);

            // 紧凑行：磨砂模糊度
            var blurRow = new Grid();
            blurRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            blurRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            blurRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            blurRow.Children.Add(new TextBlock
            {
                Text = "磨砂模糊",
                FontFamily = UiFont,
                FontSize = 10.5,
                Opacity = 0.86,
                VerticalAlignment = VerticalAlignment.Center
            });
            _blurSlider = CreateAppleSlider(0, 100, Math.Round(_cfg.BgBlur * 100));
            _blurSlider.Margin = new Thickness(4, 0, 4, 0);
            _blurSlider.ValueChanged += delegate(object s, RoutedPropertyChangedEventArgs<double> ev)
            {
                if (_updatingGlassSliders) return;
                _cfg.BgBlur = Math.Round(ev.NewValue) / 100.0;
                _cfg.HasBgBlur = true;
                _blurValText.Text = ((int)Math.Round(ev.NewValue)) + "%";
                ApplyTheme();
                ConfigStore.Save(_cfg);
            };
            Grid.SetColumn(_blurSlider, 1);
            blurRow.Children.Add(_blurSlider);
            _blurValText = new TextBlock
            {
                Text = ((int)Math.Round(_cfg.BgBlur * 100)) + "%",
                FontFamily = MonoFont,
                FontSize = 10.5,
                FontWeight = FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_blurValText, 2);
            blurRow.Children.Add(_blurValText);
            glassGrpStack.Children.Add(blurRow);

            _lookGlassGroup.Child = glassGrpStack;
            _paneLook.Children.Add(_lookGlassGroup);

            // 底板玻璃
            var baseRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            baseRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            baseRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            baseRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            baseRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            baseRow.Children.Add(new TextBlock
            {
                Text = "底板玻璃",
                FontFamily = UiFont,
                FontSize = 11,
                Opacity = 0.85,
                VerticalAlignment = VerticalAlignment.Center
            });
            _baseDarkBtn = CreatePillChip("深空黑", delegate { SetBaseTheme("dark"); });
            _baseLightBtn = CreatePillChip("雾面浅白", delegate { SetBaseTheme("light"); });
            Grid.SetColumn(_baseDarkBtn, 1);
            Grid.SetColumn(_baseLightBtn, 3);
            baseRow.Children.Add(_baseDarkBtn);
            baseRow.Children.Add(_baseLightBtn);
            _paneLook.Children.Add(baseRow);

            // 主题色解耦
            var accRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            accRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            accRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            accRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            accRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            accRow.Children.Add(new TextBlock
            {
                Text = "主题色",
                FontFamily = UiFont,
                FontSize = 11,
                Opacity = 0.85,
                VerticalAlignment = VerticalAlignment.Center
            });
            _accDefBtn = CreatePillChip("纯晶大师", delegate { SetAccentMode("default"); });
            _accWpBtn = CreatePillChip("壁纸取色", delegate { SetAccentMode("wallpaper"); });
            Grid.SetColumn(_accDefBtn, 1);
            Grid.SetColumn(_accWpBtn, 3);
            accRow.Children.Add(_accDefBtn);
            accRow.Children.Add(_accWpBtn);
            _paneLook.Children.Add(accRow);

            // 大师 5 色盘 / 壁纸高级 4 色盘
            _swatchRow = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            _swatchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _swatchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _swatchRowLabel = new TextBlock
            {
                Text = "大师高级色盘",
                FontFamily = UiFont,
                FontSize = 10.5,
                Opacity = 0.82,
                VerticalAlignment = VerticalAlignment.Center
            };
            _swatchRow.Children.Add(_swatchRowLabel);
            _swatchesPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_swatchesPanel, 1);
            _swatchRow.Children.Add(_swatchesPanel);
            _paneLook.Children.Add(_swatchRow);

            // 开机默认（通用：适用于任何电脑上的任意设备，也可右键任意设备磁贴直接设为默认）
            var defRow = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            defRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            defRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            defRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            defRow.Children.Add(new TextBlock
            {
                Text = "开机默认",
                FontFamily = UiFont,
                FontSize = 11,
                Opacity = 0.85,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });
            _defDeviceLabel = new TextBlock
            {
                Text = "未指定",
                FontFamily = UiFont,
                FontSize = 10.5,
                Opacity = 0.78,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 6, 0)
            };
            Grid.SetColumn(_defDeviceLabel, 1);
            defRow.Children.Add(_defDeviceLabel);
            _setCurrentAsDefaultBtn = CreatePillChip("设当前为默认", delegate
            {
                var cur = FindDeviceById(_activeDeviceId);
                if (cur != null) SetDefaultDevice(cur);
            });
            Grid.SetColumn(_setCurrentAsDefaultBtn, 2);
            defRow.Children.Add(_setCurrentAsDefaultBtn);
            _paneLook.Children.Add(defRow);

            // 快捷定位
            var utilGrid = new Grid();
            utilGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            utilGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            utilGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var dockBtn = CreatePillChip("贴回右侧", delegate { DockToRightCenter(); });
            _topMostBtn = CreatePillChip(_cfg.TopMost ? "置顶:开" : "贴桌面", delegate
            {
                _cfg.TopMost = !_cfg.TopMost;
                ApplyDesktopZOrder();
                ConfigStore.Save(_cfg);
                RefreshDrawerControls();
                ShowToast(_cfg.TopMost ? "已设为窗口置顶" : "已锁定贴桌面底层（不遮挡游戏与全屏）");
            });
            Grid.SetColumn(dockBtn, 0);
            Grid.SetColumn(_topMostBtn, 2);
            utilGrid.Children.Add(dockBtn);
            utilGrid.Children.Add(_topMostBtn);
            _paneLook.Children.Add(utilGrid);

            drawerStack.Children.Add(_paneLook);
            _drawerPanel.Child = drawerStack;
            mainStack.Children.Add(_drawerPanel);

            _glassClipHost.Children.Add(mainStack);

            // Layer E2: 方案 B · 214×44 极致袖珍液态玻璃悬浮岛（与原卡共享同一壁纸折射底层与镜面边）
            _miniDockGrid = BuildMiniIslandUi();
            _miniDockGrid.Visibility = Visibility.Collapsed;
            _glassClipHost.Children.Add(_miniDockGrid);

            _rootBorder.Child = _glassClipHost;
            outerWrap.Children.Add(_rootBorder);
            Content = outerWrap;

            if (_isMiniMode)
            {
                ApplyMiniGeometry(true, false);
            }

            RebuildSwatchesUi();
            ApplyTheme();
            RefreshPresetChips();
            RefreshDrawerControls();
        }

        private Grid BuildMiniIslandUi()
        {
            var g = new Grid
            {
                Margin = new Thickness(7, 6, 7, 6),
                Height = 30,
                Background = Brushes.Transparent
            };
            TextOptions.SetTextFormattingMode(g, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(g, TextRenderingMode.ClearType);
            RenderOptions.SetClearTypeHint(g, ClearTypeHint.Enabled);

            g.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ClickCount == 2 && !IsInsideButton(e.OriginalSource as DependencyObject))
                {
                    SetMiniMode(false, true);
                    e.Handled = true;
                }
            };

            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 设备胶囊
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // 音量胶囊
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 播/停
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 游戏
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 展开

            // 1) 设备切换胶囊（绿点 + 设备矢量标：左键循环切换，右键选指定设备）
            var devInner = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _miniStatusDot = new Ellipse
            {
                Width = 6,
                Height = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            };
            _miniDevIcon = IconLibrary.CreateRawPath(IconLibrary.HiFiSpeaker, 12.5, Brushes.White);
            devInner.Children.Add(_miniStatusDot);
            devInner.Children.Add(_miniDevIcon);
            _miniDevBtn = MakeRoundedButton(devInner, 14, new Thickness(8, 0, 8, 0));
            _miniDevBtn.Height = 28;
            _miniDevBtn.VerticalAlignment = VerticalAlignment.Center;
            _miniDevBtn.Click += delegate { CycleNextAudioDevice(); };
            _miniDevBtn.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                ShowAllDevicesContextMenu(_miniDevBtn);
                e.Handled = true;
            };
            Grid.SetColumn(_miniDevBtn, 0);
            g.Children.Add(_miniDevBtn);

            // 2) 音量胶囊（左键静音/恢复，整颗悬浮岛滚轮调音量）
            var volInner = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _miniVolIcon = IconLibrary.CreateRawPath(IconLibrary.SpeakerWave, 11.0, Brushes.White);
            _miniVolIcon.Margin = new Thickness(0, 0, 4, 0);
            _miniVolText = new TextBlock
            {
                Text = "68%",
                FontFamily = MonoFont,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            volInner.Children.Add(_miniVolIcon);
            volInner.Children.Add(_miniVolText);
            _miniVolBtn = MakeRoundedButton(volInner, 14, new Thickness(6, 0, 6, 0));
            _miniVolBtn.Height = 28;
            _miniVolBtn.Margin = new Thickness(5, 0, 5, 0);
            _miniVolBtn.VerticalAlignment = VerticalAlignment.Center;
            _miniVolBtn.ToolTip = "滚轮直接调节音量 · 左键一键静音/恢复";
            _miniVolBtn.Click += delegate
            {
                _masterMuted = !_masterMuted;
                _audio.SetMasterMuted(_masterMuted);
                UpdateVolumeVisual();
            };
            Grid.SetColumn(_miniVolBtn, 1);
            g.Children.Add(_miniVolBtn);

            // 3) 媒体播放/暂停圆钮
            _miniPlayIcon = IconLibrary.CreateRawPath(IconLibrary.Play, 10.5, Brushes.White);
            _miniPlayBtn = MakeRoundedButton(_miniPlayIcon, 14, new Thickness(0));
            _miniPlayBtn.Width = 28;
            _miniPlayBtn.Height = 28;
            _miniPlayBtn.Margin = new Thickness(0, 0, 5, 0);
            _miniPlayBtn.VerticalAlignment = VerticalAlignment.Center;
            _miniPlayBtn.ToolTip = "播放 / 暂停当前媒体";
            _miniPlayBtn.Click += async delegate { await ToggleActiveMediaPlayPauseAsync(); };
            Grid.SetColumn(_miniPlayBtn, 2);
            g.Children.Add(_miniPlayBtn);

            // 4) 暗石榴红琉璃「游戏模式」圆钮
            _miniGameIcon = IconLibrary.CreateRawPath(IconLibrary.Bolt, 11.5, Brushes.White);
            _miniGameBtn = MakeRoundedButton(_miniGameIcon, 14, new Thickness(0));
            _miniGameBtn.Width = 28;
            _miniGameBtn.Height = 28;
            _miniGameBtn.Margin = new Thickness(0, 0, 5, 0);
            _miniGameBtn.VerticalAlignment = VerticalAlignment.Center;
            _miniGameBtn.Background = new LinearGradientBrush(
                Color.FromArgb(182, 168, 42, 64),
                Color.FromArgb(196, 118, 24, 42), 45);
            _miniGameBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(128, 255, 198, 208));
            _miniGameBtn.Foreground = Brushes.White;
            _miniGameBtn.ToolTip = "一键游戏模式（切耳机 + 挂游戏预设 + 开麦 + 清后台）";
            _miniGameBtn.Click += delegate { TriggerValorantMode(false); };
            Grid.SetColumn(_miniGameBtn, 3);
            g.Children.Add(_miniGameBtn);

            // 5) 展开完整卡片圆钮
            _miniExpandIcon = IconLibrary.CreateRawPath(IconLibrary.ChevronDown, 11.0, Brushes.White);
            _miniExpandBtn = MakeRoundedButton(_miniExpandIcon, 14, new Thickness(0));
            _miniExpandBtn.Width = 28;
            _miniExpandBtn.Height = 28;
            _miniExpandBtn.VerticalAlignment = VerticalAlignment.Center;
            _miniExpandBtn.ToolTip = "展开完整音频中控卡片";
            _miniExpandBtn.Click += delegate { SetMiniMode(false, true); };
            Grid.SetColumn(_miniExpandBtn, 4);
            g.Children.Add(_miniExpandBtn);

            return g;
        }

        private void ApplyMiniGeometry(bool mini, bool anchorRightEdge)
        {
            double oldWidth = Width;
            double oldLeft = Left;
            double waMid = SystemParameters.WorkArea.Left + SystemParameters.WorkArea.Width / 2.0;
            bool alignRight = anchorRightEdge && ((oldLeft + oldWidth / 2.0) >= waMid);

            _isMiniMode = mini;
            double targetCardW = mini ? MiniWidth : CardWidth;
            double targetR = mini ? MiniRadius : CardRadius;
            double newWinW = targetCardW + ShadowPad * 2;

            Width = newWinW;
            _rootBorder.Width = targetCardW;
            _rootBorder.CornerRadius = new CornerRadius(targetR);
            _shadowBackplate.CornerRadius = new CornerRadius(targetR - 3.5);
            _innerGlowRing.CornerRadius = new CornerRadius(targetR);
            _innerRimBorder.CornerRadius = new CornerRadius(targetR - 1.3);
            _sheenOverlay.Height = mini ? 24 : 70;
            _sheenOverlay.CornerRadius = mini
                ? new CornerRadius(targetR - 1, targetR - 1, 18, 18)
                : new CornerRadius(targetR - 1, targetR - 1, 80, 80);

            if (_fullContentStack != null) _fullContentStack.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
            if (_miniDockGrid != null) _miniDockGrid.Visibility = mini ? Visibility.Visible : Visibility.Collapsed;

            if (alignRight)
            {
                _snapping = true;
                try
                {
                    Left = oldLeft + oldWidth - newWinW;
                }
                finally
                {
                    _snapping = false;
                }
            }
        }

        private void SetMiniMode(bool mini, bool saveConfig)
        {
            if (_isMiniMode == mini && _fullContentStack != null) return;
            ApplyMiniGeometry(mini, IsLoaded);
            if (saveConfig)
            {
                _cfg.IsMiniMode = mini;
                _cfg.HasPosition = true;
                _cfg.X = Left;
                _cfg.Y = Top;
                ConfigStore.Save(_cfg);
            }
            UpdateMiniVisuals();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                if (_glassClipHost.ActualWidth > 4 && _glassClipHost.ActualHeight > 4)
                {
                    double r = (_isMiniMode ? MiniRadius : CardRadius) - 1.3;
                    _glassClipHost.Clip = new RectangleGeometry(
                        new Rect(0, 0, _glassClipHost.ActualWidth, _glassClipHost.ActualHeight), r, r);
                }
                ClampIntoWorkingArea();
                UpdateWallpaperGlassViewbox();
                if (!_cfg.TopMost) Win11Native.SendToDesktopBottom(_hwnd);
            }));
        }

        private void CycleNextAudioDevice()
        {
            RefreshDeviceMapFast();
            if (_realDevices == null || _realDevices.Count == 0) return;
            int idx = _realDevices.FindIndex(d => string.Equals(d.Id, _activeDeviceId, StringComparison.OrdinalIgnoreCase));
            int nextIdx = (idx + 1) % _realDevices.Count;
            SwitchToDevice(_realDevices[nextIdx], false, false, true);
        }

        private void ShowAllDevicesContextMenu(UIElement target)
        {
            RefreshDeviceMapFast();
            var cm = new ContextMenu();
            foreach (var d in _realDevices)
            {
                var cap = d;
                bool isCur = string.Equals(cap.Id, _activeDeviceId, StringComparison.OrdinalIgnoreCase);
                var mi = new MenuItem { Header = (isCur ? "✓ " : "   ") + cap.ShortName + " · " + cap.FriendlyName };
                mi.Click += delegate { SwitchToDevice(cap, false, false, true); };
                cm.Items.Add(mi);
            }
            cm.Items.Add(new Separator());
            var miExpand = new MenuItem { Header = "展开完整音频卡片" };
            miExpand.Click += delegate { SetMiniMode(false, true); };
            cm.Items.Add(miExpand);
            cm.PlacementTarget = target;
            cm.IsOpen = true;
        }

        private async Task ToggleActiveMediaPlayPauseAsync()
        {
            var cur = GetCurrentMedia();
            if (cur != null && !cur.IsFallbackAudio)
            {
                await _smtc.TogglePlayPauseAsync(cur.SessionId);
            }
            else
            {
                Win11Native.SendMediaPlayPause();
            }
            await Task.Delay(240);
            await RefreshSmtcAsync();
        }

        private void UpdateMiniVisuals()
        {
            if (_miniDockGrid == null) return;
            bool isLight = IsLightBase();
            bool isClear = IsClearWhiteAccent();
            Color acc = GetAccentColor();
            Brush fg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;
            Brush pillBg = new SolidColorBrush(isLight ? Color.FromArgb(146, 255, 255, 255) : Color.FromArgb(38, 255, 255, 255));
            Brush pillBorder = new SolidColorBrush(isLight ? Color.FromArgb(208, 255, 255, 255) : Color.FromArgb(80, 255, 255, 255));

            var activeDev = FindDeviceById(_activeDeviceId);
            string devCat = (activeDev != null) ? activeDev.Category : "speaker";
            string devName = (activeDev != null) ? activeDev.ShortName : "音频输出";
            string dspTag = (!_fx.IsNativeReady) ? "直通" : (_fxPower ? _fxPreset : "直通");

            Color dotColor = (isLight && isClear) ? Color.FromRgb(30, 41, 59) : (isClear ? Color.FromRgb(52, 211, 153) : acc);
            if (_miniStatusDot != null)
            {
                _miniStatusDot.Fill = new SolidColorBrush(dotColor);
            }
            if (_miniDevIcon != null)
            {
                IconLibrary.SetPathIcon(_miniDevIcon, PickIconForCategory(devCat), fg);
            }
            if (_miniDevBtn != null)
            {
                _miniDevBtn.Background = pillBg;
                _miniDevBtn.BorderBrush = pillBorder;
                _miniDevBtn.ToolTip = devName + " · " + dspTag + "\n左键循环切换设备 · 右键选择设备";
            }

            if (_miniVolBtn != null)
            {
                _miniVolBtn.Background = pillBg;
                _miniVolBtn.BorderBrush = pillBorder;
            }
            if (_miniVolText != null)
            {
                _miniVolText.Text = _masterMuted ? "静音" : (_masterVol + "%");
                _miniVolText.Foreground = fg;
            }
            if (_miniVolIcon != null)
            {
                string vIco = (_masterMuted || _masterVol == 0) ? IconLibrary.SpeakerMute : IconLibrary.SpeakerWave;
                IconLibrary.SetPathIcon(_miniVolIcon, vIco, fg);
            }

            var curMedia = GetCurrentMedia();
            bool isPlaying = (curMedia != null && curMedia.IsPlaying && !curMedia.IsMuted);
            if (_miniPlayBtn != null)
            {
                _miniPlayBtn.Background = pillBg;
                _miniPlayBtn.BorderBrush = pillBorder;
                _miniPlayBtn.ToolTip = (curMedia != null)
                    ? (curMedia.Title + "（" + (isPlaying ? "点击暂停" : "点击播放") + "）")
                    : "播放 / 暂停媒体";
            }
            if (_miniPlayIcon != null)
            {
                IconLibrary.SetPathIcon(_miniPlayIcon, isPlaying ? IconLibrary.Pause : IconLibrary.Play, fg);
            }

            if (_miniExpandBtn != null)
            {
                _miniExpandBtn.Background = pillBg;
                _miniExpandBtn.BorderBrush = pillBorder;
            }
            if (_miniExpandIcon != null)
            {
                _miniExpandIcon.Fill = fg;
            }
        }

        private void ApplyGlassPreset(double op, double blur, string toastMsg)
        {
            _updatingGlassSliders = true;
            try
            {
                _cfg.BgOpacity = op;
                _cfg.BgBlur = blur;
                _cfg.HasBgBlur = true;
                _opacitySlider.Value = Math.Round(op * 100);
                _blurSlider.Value = Math.Round(blur * 100);
                _opacityValText.Text = ((int)Math.Round(op * 100)) + "%";
                _blurValText.Text = ((int)Math.Round(blur * 100)) + "%";
            }
            finally
            {
                _updatingGlassSliders = false;
            }
            ConfigStore.Save(_cfg);
            ApplyTheme();
            ShowToast(toastMsg);
        }

        private Grid BuildVolumeTextLayer(out System.Windows.Shapes.Path icoOut, out TextBlock numOut)
        {
            // 外层 Grid 保持 Margin=0，确保 Clip 坐标系与 _volFill 像素级 1:1 完全重合（零错位）
            var g = new Grid { IsHitTestVisible = false };

            // 左侧喇叭图标居中于 37px 圆形端帽（11 + 15/2 = 18.5 == 37/2，严格同心）
            icoOut = IconLibrary.CreateRawPath(IconLibrary.SpeakerWave, 15.0, Brushes.White);
            icoOut.HorizontalAlignment = HorizontalAlignment.Left;
            icoOut.VerticalAlignment = VerticalAlignment.Center;
            icoOut.Margin = new Thickness(11, 0, 0, 0);
            g.Children.Add(icoOut);

            numOut = new TextBlock
            {
                Text = "68%",
                FontFamily = MonoFont,
                FontSize = 12,
                FontWeight = FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };
            g.Children.Add(numOut);
            return g;
        }

        // ============================================================
        // 像素级对齐真实桌面壁纸
        // ============================================================
        private void UpdateWallpaperGlassViewbox()
        {
            if (_wpBackdropBrush == null || _wpBitmap == null || _wpBitmap.PixelWidth <= 0 || _wpBitmap.PixelHeight <= 0)
            {
                return;
            }
            double cardW = _rootBorder.ActualWidth > 40 ? _rootBorder.ActualWidth : (_isMiniMode ? MiniWidth : CardWidth);
            double cardH = _rootBorder.ActualHeight > 30 ? _rootBorder.ActualHeight : (_isMiniMode ? 44.0 : 340.0);

            double sw = SystemParameters.PrimaryScreenWidth;
            double sh = SystemParameters.PrimaryScreenHeight;
            if (sw <= 100 || sh <= 100) return;

            double bw = _wpBitmap.PixelWidth;
            double bh = _wpBitmap.PixelHeight;
            double scale = Math.Max(sw / bw, sh / bh);
            double rw = bw * scale;
            double rh = bh * scale;
            double offX = (sw - rw) / 2.0;
            double offY = (sh - rh) / 2.0;

            const double pad = 44.0;
            double rx = (Left + ShadowPad) - pad;
            double ry = (Top + ShadowPad) - pad;
            double rectW = cardW + pad * 2.0;
            double rectH = cardH + pad * 2.0;

            double u = (rx - offX) / rw;
            double v = (ry - offY) / rh;
            double uw = rectW / rw;
            double vh = rectH / rh;

            if (uw > 1.0) uw = 1.0;
            if (vh > 1.0) vh = 1.0;
            if (u < 0.0) u = 0.0;
            if (v < 0.0) v = 0.0;
            if (u + uw > 1.0) u = Math.Max(0.0, 1.0 - uw);
            if (v + vh > 1.0) v = Math.Max(0.0, 1.0 - vh);

            _wpBackdropBrush.Viewbox = new Rect(u, v, uw, vh);
        }

        // ============================================================
        // 顶部多声音源跟手横向轮播（Canvas 无限宽轨道 + 逐进程真播放判定）
        // ============================================================
        private void AttachMediaCarouselEvents()
        {
            _mediaBox.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                if (_mediaSessions.Count <= 1) return;
                StepMediaSource(e.Delta < 0 ? 1 : -1);
                e.Handled = true;
            };

            _mediaBox.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (_mediaSessions.Count <= 1) return;
                if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
                _mediaDragging = true;
                _mediaDragStartX = e.GetPosition(_mediaBox).X;
                _mediaDragDelta = 0;
                _mediaTrackTx.BeginAnimation(TranslateTransform.XProperty, null);
                _mediaBox.CaptureMouse();
            };

            _mediaBox.PreviewMouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!_mediaDragging || e.LeftButton != MouseButtonState.Pressed) return;
                _mediaDragDelta = e.GetPosition(_mediaBox).X - _mediaDragStartX;
                double baseX = -_mediaIndex * _mediaViewportWidth;
                bool atEdge = (_mediaIndex == 0 && _mediaDragDelta > 0) ||
                              (_mediaIndex == _mediaSessions.Count - 1 && _mediaDragDelta < 0);
                double damped = atEdge ? (_mediaDragDelta * 0.30) : _mediaDragDelta;
                _mediaTrackTx.X = baseX + damped;
            };

            _mediaBox.PreviewMouseLeftButtonUp += delegate
            {
                if (!_mediaDragging) return;
                _mediaDragging = false;
                _mediaBox.ReleaseMouseCapture();
                double dx = _mediaDragDelta;
                _mediaDragDelta = 0;

                if (dx < -34 && _mediaIndex < _mediaSessions.Count - 1)
                {
                    _mediaIndex++;
                    LockCurrentMediaSource();
                }
                else if (dx > 34 && _mediaIndex > 0)
                {
                    _mediaIndex--;
                    LockCurrentMediaSource();
                }
                AnimateMediaTrackToCurrent();
                RefreshMediaIndicators();
            };
        }

        private void StepMediaSource(int dir)
        {
            if (_mediaSessions.Count <= 1) return;
            _mediaIndex = (_mediaIndex + dir + _mediaSessions.Count) % _mediaSessions.Count;
            LockCurrentMediaSource();
            AnimateMediaTrackToCurrent();
            RefreshMediaIndicators();
        }

        private void JumpToMediaSource(int index)
        {
            if (index < 0 || index >= _mediaSessions.Count) return;
            _mediaIndex = index;
            LockCurrentMediaSource();
            AnimateMediaTrackToCurrent();
            RefreshMediaIndicators();
        }

        private void LockCurrentMediaSource()
        {
            var cur = GetCurrentMedia();
            if (cur != null)
            {
                _lockedSessionId = cur.SessionId;
                // 手动翻看暂停源时保留 12 秒操作窗口，其他源一开播或超时后自动切回真正在播的源
                _manualLockExpireUtc = DateTime.UtcNow.AddSeconds(12);
                _specTag.Text = _fullscreenSleeping ? "SLEEP 0%" : (cur.IsMuted ? "MUTED" : (cur.IsPlaying ? "LIVE" : "PAUSED"));
            }
        }

        private MediaInfo GetCurrentMedia()
        {
            if (_mediaSessions == null || _mediaSessions.Count == 0) return null;
            if (_mediaIndex < 0 || _mediaIndex >= _mediaSessions.Count) _mediaIndex = 0;
            return _mediaSessions[_mediaIndex];
        }

        private void AnimateMediaTrackToCurrent()
        {
            double targetX = -_mediaIndex * _mediaViewportWidth;
            var anim = new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(240))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            _mediaTrackTx.BeginAnimation(TranslateTransform.XProperty, anim);
        }

        private void RebuildMediaTrackSlides(bool force)
        {
            if (_mediaSessions == null || _mediaSessions.Count == 0) return;

            string key = (IsLightBase() ? "L|" : "D|") + ((int)_mediaViewportWidth) + "|";
            foreach (var s in _mediaSessions)
            {
                key += s.SessionId + ":" + s.Title + ":" + s.Artist + ":" + s.IsPlaying + ":" + s.IsMuted + ":" + (s.ThumbnailBytes != null ? s.ThumbnailBytes.Length : 0) + "|";
            }
            if (!force && key == _lastMediaRenderKey)
            {
                RefreshMediaIndicators();
                return;
            }
            _lastMediaRenderKey = key;

            bool isLight = IsLightBase();
            Brush fg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;
            Brush btnBg = new SolidColorBrush(isLight ? Color.FromArgb(28, 15, 23, 42) : Color.FromArgb(46, 255, 255, 255));

            _mediaTrack.Children.Clear();
            _mediaTrack.Width = _mediaViewportWidth * _mediaSessions.Count;

            foreach (var s in _mediaSessions)
            {
                var captured = s;
                var slide = new Grid { Width = _mediaViewportWidth, Height = 40 };
                slide.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                slide.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                slide.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var cover = new Border
                {
                    Width = 36,
                    Height = 36,
                    CornerRadius = new CornerRadius(11),
                    ClipToBounds = true,
                    Margin = new Thickness(0, 0, 9, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = PickSourceGradient(captured.SourceApp),
                    Cursor = captured.IsFallbackAudio ? Cursors.Hand : Cursors.Arrow,
                    ToolTip = captured.IsFallbackAudio ? "点击单应用静音 / 恢复声音" : captured.SourceApp
                };
                if (captured.ThumbnailBytes != null && captured.ThumbnailBytes.Length > 0)
                {
                    try
                    {
                        var bmp = new BitmapImage();
                        using (var ms = new MemoryStream(captured.ThumbnailBytes))
                        {
                            bmp.BeginInit();
                            bmp.DecodePixelWidth = 72;
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.StreamSource = ms;
                            bmp.EndInit();
                            bmp.Freeze();
                        }
                        var imgBrush = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
                        imgBrush.Freeze();
                        var imgLayer = new Border
                        {
                            CornerRadius = new CornerRadius(11),
                            Background = imgBrush
                        };
                        RenderOptions.SetBitmapScalingMode(imgLayer, BitmapScalingMode.HighQuality);
                        cover.Child = imgLayer;
                    }
                    catch
                    {
                        cover.Child = IconLibrary.CreateRawPath(PickSourceIcon(captured), 15.5, Brushes.White);
                    }
                }
                else
                {
                    cover.Child = IconLibrary.CreateRawPath(PickSourceIcon(captured), 15.5, Brushes.White);
                }

                if (captured.IsFallbackAudio && captured.FallbackProcessId > 0)
                {
                    cover.MouseLeftButtonUp += async delegate(object cs, MouseButtonEventArgs ce)
                    {
                        ce.Handled = true;
                        bool nextMute = !captured.IsMuted;
                        _audio.SetAppVolume(captured.FallbackProcessId, 100, nextMute);
                        ShowToast(captured.SourceApp + (nextMute ? " 已静音" : " 已恢复声音"));
                        await Task.Delay(120);
                        await RefreshSmtcAsync();
                    };
                }
                Grid.SetColumn(cover, 0);
                slide.Children.Add(cover);

                var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
                var titleTb = new TextBlock
                {
                    Text = string.IsNullOrEmpty(captured.Artist) ? captured.Title : (captured.Title + " · " + captured.Artist),
                    FontFamily = UiFont,
                    FontSize = 12,
                    FontWeight = FontWeights.Normal,
                    Foreground = fg,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                if (!isLight && _cfg.BgOpacity < 0.24)
                {
                    titleTb.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 3, ShadowDepth = 1, Opacity = 0.55 };
                }
                textStack.Children.Add(titleTb);

                string stateSub = captured.IsMuted ? " · 已静音" : (captured.IsPlaying ? " · 正在播放" : " · 已暂停");
                textStack.Children.Add(new TextBlock
                {
                    Text = captured.SourceApp + stateSub,
                    FontFamily = UiFont,
                    FontSize = 10.5,
                    Foreground = fg,
                    Opacity = 0.85,
                    Margin = new Thickness(0, 1.5, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                Grid.SetColumn(textStack, 1);
                slide.Children.Add(textStack);

                var ctrlPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var ppBtn = MakeVectorMiniButton(captured.IsPlaying ? IconLibrary.Pause : IconLibrary.Play, 11.5, fg, btnBg, "播放/暂停");
                ppBtn.Click += async delegate
                {
                    if (!captured.IsFallbackAudio)
                    {
                        await _smtc.TogglePlayPauseAsync(captured.SessionId);
                    }
                    else
                    {
                        if (captured.IsMuted && captured.FallbackProcessId > 0)
                        {
                            _audio.SetAppVolume(captured.FallbackProcessId, 100, false);
                        }
                        Win11Native.SendMediaPlayPause();
                    }
                    await Task.Delay(240);
                    await RefreshSmtcAsync();
                };
                var nxBtn = MakeVectorMiniButton(IconLibrary.Next, 11.5, fg, btnBg, "下一曲");
                nxBtn.Margin = new Thickness(5, 0, 0, 0);
                nxBtn.Click += async delegate
                {
                    if (!captured.IsFallbackAudio)
                    {
                        await _smtc.SkipNextAsync(captured.SessionId);
                    }
                    else
                    {
                        Win11Native.SendMediaNext();
                    }
                    await Task.Delay(280);
                    await RefreshSmtcAsync();
                };
                ctrlPanel.Children.Add(ppBtn);
                ctrlPanel.Children.Add(nxBtn);
                Grid.SetColumn(ctrlPanel, 2);
                slide.Children.Add(ctrlPanel);

                _mediaTrack.Children.Add(slide);
            }

            _mediaTrackTx.BeginAnimation(TranslateTransform.XProperty, null);
            _mediaTrackTx.X = -_mediaIndex * _mediaViewportWidth;
            RefreshMediaIndicators();
        }

        private static string PickSourceIcon(MediaInfo info)
        {
            if (info.IsMuted) return IconLibrary.SpeakerMute;
            string s = ((info.SourceApp ?? "") + " " + (info.FallbackProcessName ?? "")).ToLowerInvariant();
            if (s.Contains("抖音") || s.Contains("douyin") || s.Contains("哔哩") || s.Contains("bilibili") || s.Contains("potplayer") || s.Contains("vlc"))
                return IconLibrary.CatVideo;
            if (s.Contains("edge") || s.Contains("chrome") || s.Contains("firefox"))
                return IconLibrary.CatWeb;
            return IconLibrary.CatMusic;
        }

        private void RefreshMediaIndicators()
        {
            var cur = GetCurrentMedia();
            if (cur != null)
            {
                _specTag.Text = _fullscreenSleeping ? "SLEEP 0%" : (cur.IsMuted ? "MUTED" : (cur.IsPlaying ? "LIVE" : "PAUSED"));
            }
            UpdateMiniVisuals();

            _mediaDotsPanel.Children.Clear();
            if (_mediaSessions.Count <= 1)
            {
                _mediaDotsPanel.Visibility = Visibility.Collapsed;
                return;
            }
            _mediaDotsPanel.Visibility = Visibility.Visible;

            Color acc = GetAccentColor();
            bool isLight = IsLightBase();
            for (int i = 0; i < _mediaSessions.Count; i++)
            {
                int idx = i;
                bool act = (i == _mediaIndex);
                var dotBtn = new Button
                {
                    Width = act ? 16 : 6,
                    Height = 6,
                    Margin = new Thickness(3, 0, 3, 0),
                    Padding = new Thickness(0),
                    BorderThickness = new Thickness(0),
                    Cursor = Cursors.Hand,
                    Background = new SolidColorBrush(act
                        ? ((isLight && IsClearWhiteAccent()) ? Color.FromRgb(30, 41, 59) : acc)
                        : (isLight ? Color.FromArgb(72, 15, 23, 42) : Color.FromArgb(95, 255, 255, 255)))
                };
                var tpl = new ControlTemplate(typeof(Button));
                var bd = new FrameworkElementFactory(typeof(Border));
                bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
                bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
                tpl.VisualTree = bd;
                dotBtn.Template = tpl;
                dotBtn.Click += delegate { JumpToMediaSource(idx); };
                _mediaDotsPanel.Children.Add(dotBtn);
            }
        }

        private static Brush PickSourceGradient(string appName)
        {
            // 收敛高饱和霓虹，改用精致磨砂宝石质感封面底色
            string s = (appName ?? "");
            if (s.Contains("网易云")) return new LinearGradientBrush(Color.FromArgb(212, 194, 72, 74), Color.FromArgb(216, 134, 46, 56), 45);
            if (s.Contains("抖音")) return new LinearGradientBrush(Color.FromArgb(208, 62, 126, 154), Color.FromArgb(214, 132, 62, 108), 45);
            if (s.Contains("QQ音乐")) return new LinearGradientBrush(Color.FromArgb(208, 48, 148, 114), Color.FromArgb(214, 28, 96, 78), 45);
            if (s.Contains("哔哩") || s.Contains("Edge") || s.Contains("Chrome")) return new LinearGradientBrush(Color.FromArgb(208, 84, 128, 188), Color.FromArgb(214, 56, 78, 136), 45);
            return new LinearGradientBrush(Color.FromArgb(205, 110, 128, 152), Color.FromArgb(212, 68, 82, 104), 45);
        }

        // ============================================================
        // 控件工厂
        // ============================================================
        private TileRefs CreateTile(string iconPathData, string title, string sub, Action onClick)
        {
            var refs = new TileRefs();
            var contentGrid = new StackPanel { Orientation = Orientation.Vertical };

            var topRow = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            refs.IconBg = new Border
            {
                Width = 33,
                Height = 33,
                CornerRadius = new CornerRadius(16.5)
            };
            refs.IconPath = IconLibrary.CreateRawPath(iconPathData, 16, Brushes.White);
            refs.IconBg.Child = refs.IconPath;
            Grid.SetColumn(refs.IconBg, 0);
            topRow.Children.Add(refs.IconBg);

            var badgePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            refs.DefaultBadge = new TextBlock
            {
                Text = "默认",
                FontFamily = UiFont,
                FontSize = 10,
                FontWeight = FontWeights.Normal,
                Margin = new Thickness(0, 0, 4, 0),
                Visibility = Visibility.Collapsed
            };
            refs.StatusDot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center };
            badgePanel.Children.Add(refs.DefaultBadge);
            badgePanel.Children.Add(refs.StatusDot);
            Grid.SetColumn(badgePanel, 2);
            topRow.Children.Add(badgePanel);
            contentGrid.Children.Add(topRow);

            refs.Title = new TextBlock
            {
                Text = title,
                FontFamily = UiFontBold,
                FontSize = 13,
                FontWeight = FontWeights.Bold
            };
            refs.Sub = new TextBlock
            {
                Text = sub,
                FontFamily = UiFont,
                FontSize = 10.5,
                Opacity = 0.86,
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            contentGrid.Children.Add(refs.Title);
            contentGrid.Children.Add(refs.Sub);

            refs.Button = MakeRoundedButton(contentGrid, InnerRadius, new Thickness(11, 10, 11, 10));
            refs.Button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            refs.Button.Click += delegate { onClick(); };
            return refs;
        }

        private Button CreateCapsulePill(string iconPathData, string text, out System.Windows.Shapes.Path icoOut, out TextBlock lblOut)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            icoOut = IconLibrary.CreateRawPath(iconPathData, 13, Brushes.White);
            icoOut.Margin = new Thickness(0, 0, 5, 0);
            lblOut = new TextBlock
            {
                Text = text,
                FontFamily = UiFont,
                FontSize = 11.5,
                FontWeight = FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            };
            sp.Children.Add(icoOut);
            sp.Children.Add(lblOut);
            var b = MakeRoundedButton(sp, 17, new Thickness(4, 7, 4, 7));
            return b;
        }

        private Button MakeVectorMiniButton(string pathData, double iconSize, Brush fg, Brush bg, string tip)
        {
            var p = IconLibrary.CreateRawPath(pathData, iconSize, fg);
            var b = MakeRoundedButton(p, 13.5, new Thickness(0));
            b.Width = 27;
            b.Height = 27;
            b.Background = bg;
            b.BorderBrush = Brushes.Transparent;
            b.ToolTip = tip;
            return b;
        }

        private Button CreateTabButton(string text, Action onClick)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontFamily = UiFont,
                FontSize = 11,
                FontWeight = FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var b = MakeRoundedButton(tb, 12, new Thickness(4, 4.5, 4, 4.5));
            b.BorderBrush = Brushes.Transparent;
            b.Click += delegate { onClick(); };
            return b;
        }

        private Button CreatePillChip(string text, Action onClick)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontFamily = UiFont,
                FontSize = 11,
                FontWeight = FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var b = MakeRoundedButton(tb, 12, new Thickness(8, 4, 8, 4));
            b.Click += delegate { onClick(); };
            return b;
        }

        private ScrollViewer CreateMacScrollViewer(UIElement content, double maxHeight, Thickness margin)
        {
            var sv = new ScrollViewer
            {
                MaxHeight = maxHeight,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = margin,
                Content = content
            };

            // macOS 3px 极细半透明圆角悬浮药丸滚动条（纯 XAML ControlTemplate，去灰轨道、去上下箭头）
            const string sbTplXaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type ScrollBar}'>" +
                "<Grid Background='Transparent' SnapsToDevicePixels='True'>" +
                "<Track x:Name='PART_Track' IsDirectionReversed='True'>" +
                "<Track.DecreaseRepeatButton>" +
                "<RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/>" +
                "</Track.DecreaseRepeatButton>" +
                "<Track.Thumb>" +
                "<Thumb MinHeight='18'>" +
                "<Thumb.Template>" +
                "<ControlTemplate TargetType='{x:Type Thumb}'>" +
                "<Border Width='3' CornerRadius='1.5' HorizontalAlignment='Center' " +
                "Background='{Binding Foreground, RelativeSource={RelativeSource AncestorType={x:Type ScrollBar}}}'/>" +
                "</ControlTemplate>" +
                "</Thumb.Template>" +
                "</Thumb>" +
                "</Track.Thumb>" +
                "<Track.IncreaseRepeatButton>" +
                "<RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/>" +
                "</Track.IncreaseRepeatButton>" +
                "</Track>" +
                "</Grid>" +
                "</ControlTemplate>";

            var sbTpl = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(sbTplXaml);
            var sbStyle = new Style(typeof(System.Windows.Controls.Primitives.ScrollBar));
            sbStyle.Setters.Add(new Setter(FrameworkElement.WidthProperty, 5.0));
            sbStyle.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 5.0));
            sbStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(2, 2, 0, 2)));
            sbStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            sbStyle.Setters.Add(new Setter(Control.ForegroundProperty, _scrollThumbBrush));
            sbStyle.Setters.Add(new Setter(Control.TemplateProperty, sbTpl));
            sv.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = sbStyle;

            // 拦截滚轮，防止翻列表时冒泡误调主音量
            sv.PreviewMouseWheel += delegate (object s, MouseWheelEventArgs e)
            {
                if (sv.ScrollableHeight > 0.5)
                {
                    sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta * 0.35);
                    e.Handled = true;
                }
            };
            return sv;
        }

        private Button MakeRoundedButton(object content, double radius, Thickness padding)
        {
            var btn = new Button
            {
                Content = content,
                Padding = padding,
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255)),
                Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                Foreground = Brushes.White,
                Cursor = Cursors.Hand
            };

            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetBinding(ContentPresenter.HorizontalAlignmentProperty, new System.Windows.Data.Binding("HorizontalContentAlignment") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            cp.SetBinding(ContentPresenter.VerticalAlignmentProperty, new System.Windows.Data.Binding("VerticalContentAlignment") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.90));
            tpl.Triggers.Add(hoverTrigger);

            btn.Template = tpl;
            return btn;
        }

        private Slider CreateAppleSlider(double min, double max, double val)
        {
            if (_appleSliderTpl == null)
            {
                string xaml =
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Slider'>" +
                    "  <Grid VerticalAlignment='Center' Height='18'>" +
                    "    <Border Height='5' CornerRadius='2.5' Background='#5594A3B8' VerticalAlignment='Center'/>" +
                    "    <Track x:Name='PART_Track' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>" +
                    "      <Track.DecreaseRepeatButton>" +
                    "        <RepeatButton Command='Slider.DecreaseLarge'>" +
                    "          <RepeatButton.Template>" +
                    "            <ControlTemplate TargetType='RepeatButton'>" +
                    "              <Border Height='5' CornerRadius='2.5' Background='{Binding Foreground, RelativeSource={RelativeSource AncestorType=Slider}}' VerticalAlignment='Center'/>" +
                    "            </ControlTemplate>" +
                    "          </RepeatButton.Template>" +
                    "        </RepeatButton>" +
                    "      </Track.DecreaseRepeatButton>" +
                    "      <Track.IncreaseRepeatButton>" +
                    "        <RepeatButton Command='Slider.IncreaseLarge'>" +
                    "          <RepeatButton.Template>" +
                    "            <ControlTemplate TargetType='RepeatButton'>" +
                    "              <Border Height='14' Background='Transparent'/>" +
                    "            </ControlTemplate>" +
                    "          </RepeatButton.Template>" +
                    "        </RepeatButton>" +
                    "      </Track.IncreaseRepeatButton>" +
                    "      <Track.Thumb>" +
                    "        <Thumb Width='14' Height='14'>" +
                    "          <Thumb.Template>" +
                    "            <ControlTemplate TargetType='Thumb'>" +
                    "              <Ellipse Width='14' Height='14' Fill='#FFFFFF' Stroke='#550F172A' StrokeThickness='0.8'/>" +
                    "            </ControlTemplate>" +
                    "          </Thumb.Template>" +
                    "        </Thumb>" +
                    "      </Track.Thumb>" +
                    "    </Track>" +
                    "  </Grid>" +
                    "</ControlTemplate>";
                _appleSliderTpl = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
            }

            return new Slider
            {
                Minimum = min,
                Maximum = max,
                Value = val,
                Height = 18,
                IsMoveToPointEnabled = true,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Foreground = _accentSliderBrush,
                Template = _appleSliderTpl
            };
        }

        private bool IsSliderOrVolumeOrMedia(DependencyObject obj)
        {
            while (obj != null)
            {
                if (obj == _volTrack || obj == _mediaBox || obj is Slider || obj is System.Windows.Controls.Primitives.Thumb || obj is TextBox) return true;
                obj = VisualTreeHelper.GetParent(obj);
            }
            return false;
        }

        private bool IsInsideButton(DependencyObject obj)
        {
            while (obj != null)
            {
                if (obj is Button) return true;
                obj = VisualTreeHelper.GetParent(obj);
            }
            return false;
        }

        // ============================================================
        // iOS 26 通透琉璃液态玻璃主题系统（独立浓度 × 独立磨砂模糊）
        // ============================================================
        private void ApplyTheme()
        {
            bool isLight = IsLightBase();
            bool isClear = IsClearWhiteAccent();
            Color acc = GetAccentColor();
            _accentSliderBrush.Color = (isLight && isClear) ? Color.FromRgb(30, 41, 59) : acc;

            double opRatio = Math.Max(0.0, Math.Min(1.0, _cfg.BgOpacity));
            double blurRatio = Math.Max(0.0, Math.Min(1.0, _cfg.BgBlur));

            byte tintAlpha = (byte)Math.Round(opRatio * (isLight ? 246.0 : 248.0));
            if (_wpBitmap != null)
            {
                _wpBackdropRect.Visibility = Visibility.Visible;
                _shadowBackplate.Visibility = Visibility.Visible;

                // 0% 磨砂模糊 = 真正 0px 纯水晶锐利透视；68% = 31px 黄金液态玻璃；100% = 46px 丝滑重雾
                if (blurRatio < 0.01)
                {
                    _wpBackdropRect.Effect = null;
                }
                else
                {
                    _wpBlurEffect.Radius = blurRatio * 46.0;
                    _wpBackdropRect.Effect = _wpBlurEffect;
                }

                _tintOverlay.Background = new SolidColorBrush(isLight
                    ? Color.FromArgb(tintAlpha, 246, 250, 255)
                    : Color.FromArgb(tintAlpha, 12, 18, 30));
                _cardDropShadow.Opacity = 0.18 + opRatio * 0.14;
            }
            else
            {
                _wpBackdropRect.Visibility = Visibility.Collapsed;
                _shadowBackplate.Visibility = Visibility.Collapsed;
                byte fbAlpha = Math.Max((byte)20, tintAlpha);
                _tintOverlay.Background = new SolidColorBrush(isLight
                    ? Color.FromArgb(fbAlpha, 246, 250, 255)
                    : Color.FromArgb(fbAlpha, 14, 20, 32));
            }

            Brush fg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;

            // 方案 1 精修：纯净无色 135° 镜面高光外边（零老气彩虹、零黑线）
            _rootBorder.BorderBrush = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(isLight ? Color.FromArgb(245, 255, 255, 255) : Color.FromArgb(232, 255, 255, 255), 0.0),
                    new GradientStop(isLight ? Color.FromArgb(110, 255, 255, 255) : Color.FromArgb(42, 255, 255, 255),  0.34),
                    new GradientStop(isLight ? Color.FromArgb(70, 255, 255, 255)  : Color.FromArgb(16, 255, 255, 255),  0.66),
                    new GradientStop(isLight ? Color.FromArgb(215, 255, 255, 255) : Color.FromArgb(164, 255, 255, 255), 1.0)
                },
                new Point(0, 0), new Point(1, 1));

            // 无缝羽化内光晕（柔和融进玻璃里，无任何硬切阶梯线）
            _innerGlowRing.BorderBrush = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb((byte)(isLight ? 140 : 108), 255, 255, 255), 0.0),
                    new GradientStop(Color.FromArgb((byte)(isLight ? 45 : 28), 255, 255, 255), 0.50),
                    new GradientStop(Color.FromArgb((byte)(isLight ? 105 : 74), 255, 255, 255), 1.0)
                },
                new Point(0, 0), new Point(1, 1));

            _innerRimBorder.BorderBrush = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb((byte)(isLight ? 210 : 168), 255, 255, 255), 0.0),
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.22),
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.80),
                    new GradientStop(Color.FromArgb((byte)(isLight ? 120 : 68), 255, 255, 255), 1.0)
                },
                new Point(0.5, 0), new Point(0.5, 1));

            _sheenOverlay.Opacity = isLight ? 0.76 : (0.98 - opRatio * 0.36);

            bool needSoftShadow = (!isLight && opRatio < 0.26);
            _statusText.Effect = needSoftShadow
                ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 4, ShadowDepth = 1, Opacity = 0.62 }
                : null;

            Foreground = fg;
            _statusText.Foreground = fg;
            _specTag.Foreground = fg;
            if (_collapseToMiniBtn != null)
            {
                _collapseToMiniBtn.Background = new SolidColorBrush(isLight ? Color.FromArgb(128, 255, 255, 255) : Color.FromArgb(40, 255, 255, 255));
                _collapseToMiniBtn.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(190, 255, 255, 255) : Color.FromArgb(88, 255, 255, 255));
                if (_collapseToMiniIcon != null) _collapseToMiniIcon.Fill = fg;
            }

            _mediaBox.Background = new SolidColorBrush(isLight ? Color.FromArgb(132, 255, 255, 255) : Color.FromArgb(34, 255, 255, 255));
            _mediaBox.BorderBrush = CreateGlassCellBorderBrush(isLight);

            _toastBanner.Background = new SolidColorBrush(isLight ? Color.FromArgb(136, 255, 255, 255) : Color.FromArgb(96, 15, 23, 42));
            _toastBanner.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(185, 255, 255, 255) : Color.FromArgb(68, 255, 255, 255));
            _toastText.Foreground = new SolidColorBrush(isLight ? Color.FromArgb(232, 15, 23, 42) : Color.FromArgb(238, 255, 255, 255));

            _volTrack.Background = new SolidColorBrush(isLight ? Color.FromArgb(32, 15, 23, 42) : Color.FromArgb(76, 0, 0, 0));
            _volTrack.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(95, 255, 255, 255) : Color.FromArgb(68, 255, 255, 255));

            _drawerPanel.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(38, 15, 23, 42) : Color.FromArgb(52, 255, 255, 255));
            _tabBarBorder.Background = new SolidColorBrush(isLight ? Color.FromArgb(26, 15, 23, 42) : Color.FromArgb(70, 0, 0, 0));

            _lookGlassGroup.Background = new SolidColorBrush(isLight ? Color.FromArgb(115, 255, 255, 255) : Color.FromArgb(46, 0, 0, 0));
            _lookGlassGroup.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(165, 255, 255, 255) : Color.FromArgb(44, 255, 255, 255));
            if (_fxTuneCabin != null)
            {
                _fxTuneCabin.Background = new SolidColorBrush(isLight ? Color.FromArgb(115, 255, 255, 255) : Color.FromArgb(46, 0, 0, 0));
                _fxTuneCabin.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(165, 255, 255, 255) : Color.FromArgb(44, 255, 255, 255));
            }
            if (_fxNameRow != null)
            {
                _fxNameRow.Background = new SolidColorBrush(isLight ? Color.FromArgb(168, 255, 255, 255) : Color.FromArgb(62, 0, 0, 0));
                _fxNameRow.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(190, 255, 255, 255) : Color.FromArgb(72, 255, 255, 255));
            }
            if (_fxNameBox != null)
            {
                _fxNameBox.Foreground = fg;
                _fxNameBox.CaretBrush = fg;
            }
            if (_gameCfgCabin != null)
            {
                _gameCfgCabin.Background = new SolidColorBrush(isLight ? Color.FromArgb(115, 255, 255, 255) : Color.FromArgb(46, 0, 0, 0));
                _gameCfgCabin.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(165, 255, 255, 255) : Color.FromArgb(44, 255, 255, 255));
            }
            if (_bgHeaderBtn != null)
            {
                _bgHeaderBtn.Background = new SolidColorBrush(isLight ? Color.FromArgb(128, 255, 255, 255) : Color.FromArgb(40, 255, 255, 255));
                _bgHeaderBtn.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(190, 255, 255, 255) : Color.FromArgb(88, 255, 255, 255));
                if (_bgHeaderIcon != null) _bgHeaderIcon.Fill = fg;
            }
            if (_bgDynamicBar != null)
            {
                _bgDynamicBar.Background = new SolidColorBrush(isLight ? Color.FromArgb(145, 255, 255, 255) : Color.FromArgb(88, 15, 23, 42));
                _bgDynamicBar.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(195, 255, 255, 255) : Color.FromArgb(86, 255, 255, 255));
                if (_bgDynamicText != null) _bgDynamicText.Foreground = fg;
                if (_bgDynamicMbText != null) _bgDynamicMbText.Foreground = fg;
            }
            if (_bgTopCabin != null)
            {
                _bgTopCabin.Background = new SolidColorBrush(isLight ? Color.FromArgb(115, 255, 255, 255) : Color.FromArgb(46, 0, 0, 0));
                _bgTopCabin.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(165, 255, 255, 255) : Color.FromArgb(44, 255, 255, 255));
            }
            if (_bgRulesToggleBtn != null)
            {
                _bgRulesToggleBtn.Background = new SolidColorBrush(isLight ? Color.FromArgb(95, 255, 255, 255) : Color.FromArgb(42, 0, 0, 0));
                _bgRulesToggleBtn.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(150, 255, 255, 255) : Color.FromArgb(38, 255, 255, 255));
                _bgRulesToggleBtn.Foreground = fg;
            }
            if (_bgRulesCabin != null)
            {
                _bgRulesCabin.Background = new SolidColorBrush(isLight ? Color.FromArgb(115, 255, 255, 255) : Color.FromArgb(46, 0, 0, 0));
                _bgRulesCabin.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(165, 255, 255, 255) : Color.FromArgb(44, 255, 255, 255));
            }

            _drawerBtn.Foreground = fg;
            _drawerArrowPath.Fill = fg;
            _drawerBtn.Background = new SolidColorBrush(isLight ? Color.FromArgb(152, 255, 255, 255) : Color.FromArgb(38, 255, 255, 255));
            _drawerBtn.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(220, 255, 255, 255) : Color.FromArgb(72, 255, 255, 255));
            _scrollThumbBrush.Color = isLight ? Color.FromArgb(92, 15, 23, 42) : Color.FromArgb(118, 255, 255, 255);

            UpdateWallpaperGlassViewbox();
            UpdateTilesVisual();
            UpdateMicVisual();
            UpdateVolumeVisual();
            RefreshPresetChips();
            RefreshDrawerControls();
            RebuildSwatchesUi();
            RebuildMediaTrackSlides(true);
            UpdateBgIndicators();
            UpdateMiniVisuals();
            if (_drawerOpen && _activeTab == "mixer") RefreshAppMixerUi();
            if (_drawerOpen && _activeTab == "bg") RefreshBgDrawerUi();
        }

        private static Brush CreateGlassCellBorderBrush(bool isLight)
        {
            return new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(isLight ? Color.FromArgb(232, 255, 255, 255) : Color.FromArgb(118, 255, 255, 255), 0.0),
                    new GradientStop(isLight ? Color.FromArgb(120, 255, 255, 255) : Color.FromArgb(32, 255, 255, 255),  0.48),
                    new GradientStop(isLight ? Color.FromArgb(188, 255, 255, 255) : Color.FromArgb(84, 255, 255, 255),  1.0)
                },
                new Point(0, 0), new Point(1, 1));
        }

        private void RebuildSwatchesUi()
        {
            _swatchesPanel.Children.Clear();
            _swatchRow.Visibility = Visibility.Visible;
            bool isWp = (_cfg.AccentMode == "wallpaper");
            bool isLight = IsLightBase();

            if (_swatchRowLabel != null)
            {
                _swatchRowLabel.Text = isWp ? "壁纸高级色盘" : "大师高级色盘";
            }

            if (isWp)
            {
                if (_wpPalette == null) return;
                for (int i = 0; i < _wpPalette.Count; i++)
                {
                    int idx = i;
                    Color c = _wpPalette[i];
                    bool act = (idx == _cfg.WallpaperSwatchIndex);
                    var ring = new Border
                    {
                        Width = act ? 21 : 17,
                        Height = act ? 21 : 17,
                        CornerRadius = new CornerRadius(11),
                        Margin = new Thickness(5, 0, 0, 0),
                        Background = new SolidColorBrush(c),
                        BorderThickness = new Thickness(act ? 2.0 : 1.0),
                        BorderBrush = act ? Brushes.White : new SolidColorBrush(Color.FromArgb(125, 255, 255, 255)),
                        Cursor = Cursors.Hand,
                        ToolTip = "壁纸高级取色 #" + (idx + 1)
                    };
                    if (act)
                    {
                        ring.Effect = new DropShadowEffect { Color = c, BlurRadius = 9, ShadowDepth = 0, Opacity = 0.55 };
                    }
                    ring.MouseLeftButtonUp += delegate
                    {
                        _cfg.WallpaperSwatchIndex = idx;
                        ConfigStore.Save(_cfg);
                        ApplyTheme();
                    };
                    _swatchesPanel.Children.Add(ring);
                }
            }
            else
            {
                for (int i = 0; i < MasterPalette.Length; i++)
                {
                    int idx = i;
                    Color c = MasterPalette[i];
                    bool act = (idx == _cfg.MasterSwatchIndex);
                    var ring = new Border
                    {
                        Width = act ? 21 : 17,
                        Height = act ? 21 : 17,
                        CornerRadius = new CornerRadius(11),
                        Margin = new Thickness(5, 0, 0, 0),
                        Background = new SolidColorBrush(c),
                        BorderThickness = new Thickness(act ? 2.0 : 1.0),
                        BorderBrush = act
                            ? (isLight && idx == 0 ? (Brush)new SolidColorBrush(Color.FromRgb(30, 41, 59)) : Brushes.White)
                            : new SolidColorBrush(isLight ? Color.FromArgb(95, 15, 23, 42) : Color.FromArgb(125, 255, 255, 255)),
                        Cursor = Cursors.Hand,
                        ToolTip = "点击切换：" + MasterPaletteNames[idx]
                    };
                    if (act)
                    {
                        ring.Effect = new DropShadowEffect { Color = c, BlurRadius = 9, ShadowDepth = 0, Opacity = 0.55 };
                    }
                    ring.MouseLeftButtonUp += delegate
                    {
                        _cfg.MasterSwatchIndex = idx;
                        ConfigStore.Save(_cfg);
                        ApplyTheme();
                        ShowToast("已切配色：" + MasterPaletteNames[idx]);
                    };
                    _swatchesPanel.Children.Add(ring);
                }
            }
        }

        private static string PickIconForCategory(string category)
        {
            if (category == "headphone") return IconLibrary.Headphones;
            if (category == "speaker") return IconLibrary.HiFiSpeaker;
            if (category == "laptop") return IconLibrary.Laptop;
            if (category == "bluetooth") return IconLibrary.Bluetooth;
            return IconLibrary.SpeakerWave;
        }

        private AudioDeviceInfo FindDeviceById(string devId)
        {
            if (string.IsNullOrEmpty(devId)) return null;
            for (int i = 0; i < _realDevices.Count; i++)
            {
                if (string.Equals(_realDevices[i].Id, devId, StringComparison.OrdinalIgnoreCase))
                    return _realDevices[i];
            }
            return null;
        }

        private AudioDeviceInfo FindDefaultDevice()
        {
            var byId = FindDeviceById(_cfg.DefaultDeviceId);
            if (byId != null) return byId;
            if (!string.IsNullOrEmpty(_cfg.DefaultMode))
            {
                for (int i = 0; i < _realDevices.Count; i++)
                {
                    if (string.Equals(_realDevices[i].LegacyKey, _cfg.DefaultMode, StringComparison.OrdinalIgnoreCase))
                        return _realDevices[i];
                }
            }
            return _realDevices.Count > 0 ? _realDevices[0] : null;
        }

        private bool IsDefaultDevice(AudioDeviceInfo dev)
        {
            if (dev == null) return false;
            if (!string.IsNullOrEmpty(_cfg.DefaultDeviceId))
                return string.Equals(dev.Id, _cfg.DefaultDeviceId, StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(_cfg.DefaultMode) && !string.IsNullOrEmpty(dev.LegacyKey))
                return string.Equals(dev.LegacyKey, _cfg.DefaultMode, StringComparison.OrdinalIgnoreCase);
            return false;
        }

        private void UpdateTilesVisual()
        {
            bool isLight = IsLightBase();
            bool isClear = IsClearWhiteAccent();
            Color acc = GetAccentColor();
            bool needShadow = (!isLight && _cfg.BgOpacity < 0.26);

            var activeDev = FindDeviceById(_activeDeviceId);
            string activeLabel = (activeDev != null) ? activeDev.ShortName : "音频输出";
            string dspTag = (!_fx.IsNativeReady) ? "直通模式" : (_fxPower ? _fxPreset : "直通");

            Color dotColor = (isLight && isClear) ? Color.FromRgb(30, 41, 59) : acc;
            _statusDot.Fill = new SolidColorBrush(dotColor);
            _statusDot.Effect = isLight
                ? null
                : new DropShadowEffect { Color = dotColor, BlurRadius = 9, ShadowDepth = 0, Opacity = 0.72 };
            _statusText.Text = activeLabel + " · " + dspTag;

            Color unifiedDot = isClear
                ? (isLight ? Color.FromArgb(115, 15, 23, 42) : Color.FromArgb(158, 255, 255, 255))
                : Color.FromArgb(165, acc.R, acc.G, acc.B);

            // 动态分配 4 个磁贴槽位：
            // 1..3 设备 -> 前 3 格放设备（空位隐去），第 4 格放「内置音效 / 直通」
            // 4 设备    -> 4 格全放真实设备
            // 5+ 设备   -> 前 3 格放主力/当前设备，第 4 格放「更多设备 (+N)」
            for (int i = 0; i < 4; i++) _slotDevices[i] = null;
            _slot3IsMore = false;

            var ordered = new List<AudioDeviceInfo>(_realDevices);
            if (ordered.Count > 4 && activeDev != null)
            {
                int actIdx = ordered.FindIndex(d => string.Equals(d.Id, activeDev.Id, StringComparison.OrdinalIgnoreCase));
                if (actIdx >= 3)
                {
                    ordered.RemoveAt(actIdx);
                    ordered.Insert(2, activeDev);
                }
            }

            if (ordered.Count <= 3)
            {
                for (int i = 0; i < 3; i++)
                {
                    if (i < ordered.Count)
                    {
                        _slotDevices[i] = ordered[i];
                        _slotTiles[i].Button.Visibility = Visibility.Visible;
                        RenderDeviceTile(_slotTiles[i], ordered[i], unifiedDot);
                    }
                    else
                    {
                        _slotTiles[i].Button.Visibility = Visibility.Hidden;
                    }
                }
                _slotTiles[3].Button.Visibility = Visibility.Visible;
                RenderFxStatusTile(_slotTiles[3], isLight, isClear, acc, needShadow);
            }
            else if (ordered.Count == 4)
            {
                for (int i = 0; i < 4; i++)
                {
                    _slotDevices[i] = ordered[i];
                    _slotTiles[i].Button.Visibility = Visibility.Visible;
                    RenderDeviceTile(_slotTiles[i], ordered[i], unifiedDot);
                }
            }
            else
            {
                for (int i = 0; i < 3; i++)
                {
                    _slotDevices[i] = ordered[i];
                    _slotTiles[i].Button.Visibility = Visibility.Visible;
                    RenderDeviceTile(_slotTiles[i], ordered[i], unifiedDot);
                }
                _slot3IsMore = true;
                _slotTiles[3].Button.Visibility = Visibility.Visible;
                RenderMoreDevicesTile(_slotTiles[3], ordered.Count - 3, isLight, needShadow, unifiedDot);
            }
            UpdateMiniVisuals();
        }

        private void RenderFxStatusTile(TileRefs t, bool isLight, bool isClear, Color acc, bool needShadow)
        {
            IconLibrary.SetPathIcon(t.IconPath, IconLibrary.Sparkles, null);
            bool activeOn = _fx.IsNativeReady && _fxPower;
            t.Title.Text = _fx.IsNativeReady ? "内置音效" : "直通模式";
            t.Sub.Text = !_fx.IsNativeReady ? "未装虚拟声卡" : (_fxPower ? ("预设: " + _fxPreset) : "已直通关闭");
            t.Button.ToolTip = _fx.IsNativeReady ? "点击开关内置调音引擎（不占外部进程）" : "当前电脑未装虚拟声卡驱动，运行纯净系统直通模式";
            t.DefaultBadge.Visibility = Visibility.Collapsed;
            t.StatusDot.Fill = new SolidColorBrush(activeOn
                ? ((isLight && isClear) ? Color.FromRgb(30, 41, 59) : (isClear ? Color.FromArgb(205, 255, 255, 255) : acc))
                : Color.FromArgb(100, 148, 163, 184));

            if (activeOn)
            {
                if (isClear)
                {
                    t.Button.Background = isLight
                        ? (Brush)new LinearGradientBrush(Color.FromArgb(172, 255, 255, 255), Color.FromArgb(130, 255, 255, 255), 45)
                        : (Brush)new LinearGradientBrush(Color.FromArgb(38, 255, 255, 255), Color.FromArgb(20, 255, 255, 255), 45);
                    t.Button.BorderBrush = isLight
                        ? (Brush)new SolidColorBrush(Color.FromArgb(235, 255, 255, 255))
                        : (Brush)new LinearGradientBrush(Color.FromArgb(135, 255, 255, 255), Color.FromArgb(62, 255, 255, 255), 45);
                }
                else
                {
                    t.Button.Background = new LinearGradientBrush(
                        Color.FromArgb((byte)(isLight ? 58 : 44), acc.R, acc.G, acc.B),
                        Color.FromArgb((byte)(isLight ? 28 : 22), acc.R, acc.G, acc.B), 45);
                    t.Button.BorderBrush = new LinearGradientBrush(
                        Color.FromArgb(175, 255, 255, 255),
                        Color.FromArgb(128, acc.R, acc.G, acc.B), 45);
                }
            }
            else
            {
                t.Button.Background = new SolidColorBrush(isLight ? Color.FromArgb(132, 255, 255, 255) : Color.FromArgb(28, 255, 255, 255));
                t.Button.BorderBrush = CreateGlassCellBorderBrush(isLight);
            }

            t.Button.BorderThickness = new Thickness(1.0);
            t.Button.Effect = null;
            var fg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;
            t.Title.Foreground = fg;
            t.Sub.Foreground = fg;
            t.Title.Effect = needShadow ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 3, ShadowDepth = 1, Opacity = 0.45 } : null;

            if (activeOn)
            {
                if (isClear)
                {
                    t.IconBg.Background = new SolidColorBrush(isLight ? Color.FromArgb(32, 15, 23, 42) : Color.FromArgb(62, 255, 255, 255));
                    t.IconPath.Fill = fg;
                }
                else
                {
                    t.IconBg.Background = new SolidColorBrush(Color.FromArgb(68, acc.R, acc.G, acc.B));
                    t.IconPath.Fill = isLight ? (Brush)new SolidColorBrush(Color.FromRgb(15, 23, 42)) : new SolidColorBrush(acc);
                }
            }
            else
            {
                t.IconBg.Background = new SolidColorBrush(Color.FromArgb(46, 148, 163, 184));
                t.IconPath.Fill = fg;
            }
            t.IconBg.Effect = null;
            t.Button.Opacity = 1.0;
        }

        private void RenderMoreDevicesTile(TileRefs t, int extraCount, bool isLight, bool needShadow, Color dotColor)
        {
            IconLibrary.SetPathIcon(t.IconPath, IconLibrary.SpeakerWave, null);
            t.Title.Text = "更多设备";
            t.Sub.Text = "还有 " + extraCount + " 个输出";
            t.Button.ToolTip = "点击展开全部已连接音频设备";
            t.DefaultBadge.Visibility = Visibility.Collapsed;
            t.StatusDot.Fill = new SolidColorBrush(dotColor);
            t.Button.Background = new SolidColorBrush(isLight ? Color.FromArgb(142, 255, 255, 255) : Color.FromArgb(24, 255, 255, 255));
            t.Button.BorderBrush = CreateGlassCellBorderBrush(isLight);
            t.Button.BorderThickness = new Thickness(1);
            t.Button.Effect = null;
            var fg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;
            t.Title.Foreground = fg;
            t.Sub.Foreground = fg;
            t.Title.Effect = needShadow ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 3, ShadowDepth = 1, Opacity = 0.42 } : null;
            t.IconBg.Background = new SolidColorBrush(isLight ? Color.FromArgb(24, 15, 23, 42) : Color.FromArgb(42, 255, 255, 255));
            t.IconBg.Effect = null;
            t.IconPath.Fill = fg;
            t.Button.Opacity = 1.0;
        }

        private void RenderDeviceTile(TileRefs t, AudioDeviceInfo dev, Color onlineDotColor)
        {
            bool isLight = IsLightBase();
            bool isClear = IsClearWhiteAccent();
            bool isActive = string.Equals(_activeDeviceId, dev.Id, StringComparison.OrdinalIgnoreCase);
            Color acc = GetAccentColor();
            bool needShadow = (!isLight && _cfg.BgOpacity < 0.26);

            IconLibrary.SetPathIcon(t.IconPath, PickIconForCategory(dev.Category), null);
            t.Title.Text = dev.ShortName;
            t.Button.ToolTip = dev.FriendlyName + "\n左键切换 · 右键设为开机默认";
            t.DefaultBadge.Visibility = IsDefaultDevice(dev) ? Visibility.Visible : Visibility.Collapsed;
            t.StatusDot.Fill = new SolidColorBrush(onlineDotColor);
            string sub = dev.SubLabel;
            if (dev.Category == "laptop") sub = "扬声器 · " + GetSavedVol(dev) + "%";
            t.Sub.Text = isActive ? "正在播放" : sub;

            if (isActive)
            {
                if (isClear)
                {
                    t.Button.Background = isLight
                        ? new LinearGradientBrush(Color.FromArgb(215, 255, 255, 255), Color.FromArgb(165, 255, 255, 255), 45)
                        : new LinearGradientBrush(Color.FromArgb(74, 255, 255, 255), Color.FromArgb(36, 255, 255, 255), 45);
                    t.Button.BorderBrush = new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new GradientStop(Color.FromArgb(236, 255, 255, 255), 0.0),
                            new GradientStop(Color.FromArgb(168, 255, 255, 255), 0.50),
                            new GradientStop(Color.FromArgb(208, 255, 255, 255), 1.0)
                        },
                        new Point(0, 0), new Point(1, 1));
                    t.Button.BorderThickness = new Thickness(1.35);
                    t.Button.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 18, ShadowDepth = 2, Opacity = isLight ? 0.14 : 0.22 };

                    var activeFg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;
                    t.Title.Foreground = activeFg;
                    t.Sub.Foreground = activeFg;
                    t.Title.Effect = isLight ? null : new DropShadowEffect { Color = Colors.Black, BlurRadius = 3, ShadowDepth = 1, Opacity = 0.42 };
                    t.DefaultBadge.Foreground = activeFg;
                    t.StatusDot.Fill = activeFg;

                    if (isLight)
                    {
                        t.IconBg.Background = new SolidColorBrush(Color.FromRgb(24, 32, 46));
                        t.IconBg.Effect = null;
                        t.IconPath.Fill = Brushes.White;
                    }
                    else
                    {
                        t.IconBg.Background = new SolidColorBrush(Color.FromArgb(242, 255, 255, 255));
                        t.IconBg.Effect = new DropShadowEffect { Color = Colors.White, BlurRadius = 11, ShadowDepth = 0, Opacity = 0.42 };
                        t.IconPath.Fill = new SolidColorBrush(Color.FromRgb(18, 24, 34));
                    }
                }
                else
                {
                    t.Button.Background = isLight
                        ? new LinearGradientBrush(Color.FromArgb(148, acc.R, acc.G, acc.B), Color.FromArgb(92, acc.R, acc.G, acc.B), 45)
                        : new LinearGradientBrush(Color.FromArgb(92, acc.R, acc.G, acc.B), Color.FromArgb(44, acc.R, acc.G, acc.B), 45);
                    t.Button.BorderBrush = new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new GradientStop(Color.FromArgb(228, 255, 255, 255), 0.0),
                            new GradientStop(Color.FromArgb(156, acc.R, acc.G, acc.B), 0.48),
                            new GradientStop(Color.FromArgb(196, 255, 255, 255), 1.0)
                        },
                        new Point(0, 0), new Point(1, 1));
                    t.Button.BorderThickness = new Thickness(1.35);
                    t.Button.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 18, ShadowDepth = 2, Opacity = 0.24 };

                    var activeFg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;
                    t.Title.Foreground = activeFg;
                    t.Sub.Foreground = activeFg;
                    t.Title.Effect = isLight ? null : new DropShadowEffect { Color = Colors.Black, BlurRadius = 3, ShadowDepth = 1, Opacity = 0.42 };
                    t.DefaultBadge.Foreground = activeFg;
                    t.StatusDot.Fill = isLight ? activeFg : new SolidColorBrush(acc);
                    t.IconBg.Background = new SolidColorBrush(acc);
                    t.IconBg.Effect = new DropShadowEffect { Color = acc, BlurRadius = 10, ShadowDepth = 0, Opacity = 0.44 };
                    t.IconPath.Fill = new SolidColorBrush(Color.FromRgb(18, 24, 34));
                }
            }
            else
            {
                t.Button.Background = new SolidColorBrush(isLight ? Color.FromArgb(142, 255, 255, 255) : Color.FromArgb(24, 255, 255, 255));
                t.Button.BorderBrush = CreateGlassCellBorderBrush(isLight);
                t.Button.BorderThickness = new Thickness(1);
                t.Button.Effect = null;

                var normalFg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;
                t.Title.Foreground = normalFg;
                t.Sub.Foreground = normalFg;
                t.Title.Effect = needShadow ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 3, ShadowDepth = 1, Opacity = 0.42 } : null;
                t.DefaultBadge.Foreground = isClear ? normalFg : new SolidColorBrush(acc);
                t.IconBg.Background = new SolidColorBrush(isLight ? Color.FromArgb(24, 15, 23, 42) : Color.FromArgb(42, 255, 255, 255));
                t.IconBg.Effect = null;
                t.IconPath.Fill = normalFg;
            }
            t.Button.Opacity = 1.0;
        }

        private void UpdateVolumeVisual()
        {
            Color acc = GetAccentColor();
            bool isLight = IsLightBase();
            bool isClear = IsClearWhiteAccent();
            bool isChampagne = (_cfg.AccentMode != "wallpaper" && _cfg.MasterSwatchIndex == 1);
            double innerW = (_volInnerGrid != null && _volInnerGrid.ActualWidth > 10) ? _volInnerGrid.ActualWidth : 260;
            double innerH = (_volInnerGrid != null && _volInnerGrid.ActualHeight > 10) ? _volInnerGrid.ActualHeight : 37;
            double r = innerH / 2.0;
            int shown = _masterMuted ? 0 : _masterVol;
            // 0% 静音彻底收空；1%~100% 从正圆端帽（宽=高，包裹左喇叭）丝滑延伸到全宽，彻底杜绝低音量压扁成竖鸡蛋
            double fillW = (shown <= 0) ? 0.0 : (innerH + (innerW - innerH) * (shown / 100.0));

            if (shown <= 0)
            {
                _volFill.Visibility = Visibility.Collapsed;
                _volFill.Width = 0;
            }
            else
            {
                _volFill.Visibility = Visibility.Visible;
                _volFill.Width = fillW;
                _volFill.CornerRadius = new CornerRadius(r);
            }

            Brush filledTxt;
            if (isLight && isClear)
            {
                // 浅白底板 + 纯晶无色：深曜石玻璃滑块 + 净白反色字，清晰高级
                _volFill.Background = new LinearGradientBrush(
                    Color.FromArgb(228, 30, 41, 59),
                    Color.FromArgb(245, 15, 23, 42), 0);
                filledTxt = Brushes.White;
            }
            else if (isChampagne)
            {
                // 鎏金香槟大师色：丝缎香槟金渐层滑块
                _volFill.Background = new LinearGradientBrush(
                    Color.FromArgb(226, 212, 174, 106),
                    Color.FromArgb(244, 244, 222, 176), 0);
                filledTxt = new SolidColorBrush(Color.FromRgb(27, 21, 11));
            }
            else
            {
                // iOS 26 / visionOS 丝绸晶白透光胶囊（纯晶白与其他珠宝色统一走高级丝白滑块，彻底告别塑料荧光条）
                _volFill.Background = new LinearGradientBrush(
                    Color.FromArgb(204, 244, 248, 255),
                    Color.FromArgb(242, 255, 255, 255), 0);
                filledTxt = new SolidColorBrush(Color.FromRgb(18, 23, 33));
            }

            _volFilledTextClip.Rect = new Rect(0, 0, fillW, innerH);
            _volFilledTextClip.RadiusX = r;
            _volFilledTextClip.RadiusY = r;

            string volText = _masterMuted ? "静音" : (_masterVol + "%");
            string volIcon = (_masterMuted || _masterVol == 0) ? IconLibrary.SpeakerMute : IconLibrary.SpeakerWave;

            Brush darkTxt = new SolidColorBrush(Color.FromRgb(18, 23, 33));
            Brush unfilledTxt = isLight ? darkTxt : Brushes.White;

            _volNumUnfilled.Text = volText;
            _volNumFilled.Text = volText;
            IconLibrary.SetPathIcon(_volIconUnfilled, volIcon, unfilledTxt);
            IconLibrary.SetPathIcon(_volIconFilled, volIcon, filledTxt);

            _volNumUnfilled.Foreground = unfilledTxt;
            _volNumFilled.Foreground = filledTxt;
            UpdateMiniVisuals();
        }

        private void UpdateMicVisual()
        {
            Color acc = GetAccentColor();
            bool isLight = IsLightBase();
            bool isClear = IsClearWhiteAccent();
            if (_micMuted)
            {
                _micBtn.Background = new LinearGradientBrush(Color.FromArgb(214, 185, 34, 62), Color.FromArgb(226, 145, 22, 46), 45);
                _micBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(148, 255, 198, 208));
                _micBtn.Foreground = Brushes.White;
                IconLibrary.SetPathIcon(_micIconPath, IconLibrary.MicOff, Brushes.White);
                _micLabel.Text = "已闭麦";
            }
            else
            {
                if (isClear)
                {
                    _micBtn.Background = new SolidColorBrush(isLight ? Color.FromArgb(165, 255, 255, 255) : Color.FromArgb(42, 255, 255, 255));
                    _micBtn.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(225, 255, 255, 255) : Color.FromArgb(90, 255, 255, 255));
                }
                else
                {
                    _micBtn.Background = new SolidColorBrush(Color.FromArgb((byte)(isLight ? 56 : 44), acc.R, acc.G, acc.B));
                    _micBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(115, acc.R, acc.G, acc.B));
                }
                Brush fg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;
                _micBtn.Foreground = fg;
                IconLibrary.SetPathIcon(_micIconPath, IconLibrary.Mic, fg);
                _micLabel.Text = "麦开";
            }
        }

        // ============================================================
        // 通用音频切换 / 分设备音量与预设记忆 / 一键进瓦 / 跨电脑直通
        // ============================================================
        private int GetSavedVol(AudioDeviceInfo dev)
        {
            if (dev == null || _cfg.DeviceVolumes == null) return 50;
            int v;
            if (!string.IsNullOrEmpty(dev.Id) && _cfg.DeviceVolumes.TryGetValue(dev.Id, out v)) return v;
            if (!string.IsNullOrEmpty(dev.LegacyKey) && _cfg.DeviceVolumes.TryGetValue(dev.LegacyKey, out v)) return v;
            return dev.Category == "laptop" ? 28 : 50;
        }

        private string GetSavedPreset(AudioDeviceInfo dev)
        {
            if (dev == null || _cfg.DevicePresets == null) return "General";
            string p;
            if (!string.IsNullOrEmpty(dev.Id) && _cfg.DevicePresets.TryGetValue(dev.Id, out p) && !string.IsNullOrEmpty(p)) return p;
            if (!string.IsNullOrEmpty(dev.LegacyKey) && _cfg.DevicePresets.TryGetValue(dev.LegacyKey, out p) && !string.IsNullOrEmpty(p)) return p;
            return "General";
        }

        private void SaveCurrentDeviceVolume()
        {
            if (_cfg.DeviceVolumes == null) _cfg.DeviceVolumes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var cur = FindDeviceById(_activeDeviceId);
            if (cur != null)
            {
                _cfg.DeviceVolumes[cur.Id] = _masterVol;
                if (!string.IsNullOrEmpty(cur.LegacyKey)) _cfg.DeviceVolumes[cur.LegacyKey] = _masterVol;
            }
            ConfigStore.Save(_cfg);
            UpdateTilesVisual();
        }

        private void OnSlotTileClick(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= 4) return;
            if (slotIdx == 3 && _slot3IsMore)
            {
                ShowMoreDevicesMenu(_slotTiles[3].Button);
                return;
            }
            var dev = _slotDevices[slotIdx];
            if (dev != null)
            {
                bool alreadyActive = string.Equals(_activeDeviceId, dev.Id, StringComparison.OrdinalIgnoreCase);
                SwitchToDevice(dev, false, false, alreadyActive);
            }
            else if (slotIdx == 3)
            {
                ToggleFxPowerAsync();
            }
        }

        private void OnSlotTileRightClick(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= 4) return;
            var dev = _slotDevices[slotIdx];
            if (dev == null) return;
            var cm = new ContextMenu();
            var miDef = new MenuItem { Header = "设为开机默认输出（" + dev.ShortName + "）" };
            miDef.Click += delegate { SetDefaultDevice(dev); };
            cm.Items.Add(miDef);
            cm.PlacementTarget = _slotTiles[slotIdx].Button;
            cm.IsOpen = true;
        }

        private void ShowMoreDevicesMenu(UIElement target)
        {
            var cm = new ContextMenu();
            for (int i = 0; i < _realDevices.Count; i++)
            {
                var dev = _realDevices[i];
                bool isCur = string.Equals(dev.Id, _activeDeviceId, StringComparison.OrdinalIgnoreCase);
                var mi = new MenuItem { Header = (isCur ? "✓ " : "   ") + dev.ShortName + "  (" + dev.FriendlyName + ")" };
                mi.Click += delegate { SwitchToDevice(dev, false, false); };
                cm.Items.Add(mi);
            }
            cm.PlacementTarget = target;
            cm.IsOpen = true;
        }

        private void SwitchToDevice(AudioDeviceInfo dev, bool silentBoot, bool forceEnableFx)
        {
            SwitchToDevice(dev, silentBoot, forceEnableFx, false);
        }

        private void SwitchToDevice(AudioDeviceInfo dev, bool silentBoot, bool forceEnableFx, bool forceRebind)
        {
            if (dev == null) return;

            _lastSwitchUtc = DateTime.UtcNow;

            var prev = FindDeviceById(_activeDeviceId);
            if (!silentBoot && prev != null && !string.Equals(prev.Id, dev.Id, StringComparison.OrdinalIgnoreCase))
            {
                if (_cfg.DeviceVolumes == null) _cfg.DeviceVolumes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                _cfg.DeviceVolumes[prev.Id] = _masterVol;
                if (!string.IsNullOrEmpty(prev.LegacyKey)) _cfg.DeviceVolumes[prev.LegacyKey] = _masterVol;
            }

            bool isSameDeviceRebind = string.Equals(_activeDeviceId, dev.Id, StringComparison.OrdinalIgnoreCase);
            _activeDeviceId = dev.Id;
            if (!silentBoot)
            {
                _desiredDeviceId = dev.Id;
                _autoFallbackFromDeviceId = "";
            }
            else if (string.IsNullOrEmpty(_desiredDeviceId))
            {
                _desiredDeviceId = dev.Id;
            }
            _cfg.CurrentDeviceId = dev.Id;
            if (!string.IsNullOrEmpty(dev.LegacyKey)) _cfg.CurrentMode = dev.LegacyKey;

            string wantPreset = GetSavedPreset(dev);
            int targetVol = GetSavedVol(dev);
            bool applySavedVol = !silentBoot && !isSameDeviceRebind;

            if (forceEnableFx && _fx.IsNativeReady) _fxPower = true;
            _fxPreset = wantPreset;
            if (applySavedVol)
            {
                _masterVol = targetVol;
                _masterMuted = false;
            }

            _audio.SetDeviceUnmutedAndMinVolume(dev.Id, 0);

            if (_fx.IsNativeReady && _fxPower)
            {
                // 核心修复：严禁手动抢把默认设备设回 FxVirt！
                // 正确机制：把目标物理设备 dev.Id 设为系统默认（含 eMultimedia），
                // AudioPassthru 收到 OnDefaultDeviceChanged 后自动停旧线程、切新物理设备、并由它自己把默认切回虚拟声卡！
                if (forceRebind)
                {
                    _fx.NotifyDeviceChanged();
                }
                string curEngineOutId = _fx.GetSelectedOutputId();
                bool needRebind = forceRebind || !string.Equals(curEngineOutId, dev.Id, StringComparison.OrdinalIgnoreCase);
                if (needRebind)
                {
                    _fx.SwitchOutputAndPreset(dev.Id, dev.FriendlyName, wantPreset, true);
                    _audio.SetDefaultRenderAllRoles(dev.Id);
                    SchedulePostSwitchFinish(dev, targetVol, applySavedVol, forceRebind);
                }
                else
                {
                    _fx.LoadPreset(wantPreset);
                    if (applySavedVol) _audio.SetMasterVolumePercent(targetVol);
                }
                Logger.Write("切换请求(内置DSP) -> " + dev.ShortName + " (" + dev.FriendlyName + ") | 预设=" + wantPreset + " | 重绑=" + needRebind + (forceRebind ? "(强制)" : ""));
            }
            else
            {
                // 纯净系统直通模式（无虚拟声卡的新电脑 / 用户关闭内置音效时）
                _audio.SetDefaultRenderAllRoles(dev.Id);
                if (applySavedVol) _audio.SetMasterVolumePercent(targetVol);
                Logger.Write("切换请求(系统直通) -> " + dev.ShortName + " (" + dev.FriendlyName + ") | 音量=" + (applySavedVol ? (targetVol + "%") : "保持"));
            }

            UpdateTilesVisual();
            UpdateVolumeVisual();
            RefreshPresetChips();
            RefreshDrawerControls();
            if (_fxTuneOpen) SyncTuningControlsFromEngine();
            ConfigStore.Save(_cfg);

            if (!silentBoot)
            {
                if (isSameDeviceRebind && forceRebind)
                {
                    ShowToast("已重连 " + dev.ShortName + " · " + ((_fx.IsNativeReady && _fxPower) ? wantPreset : "直通"));
                }
                else
                {
                    string suffix = (_fx.IsNativeReady && _fxPower) ? (" · " + wantPreset) : " · 直通";
                    ShowToast("已切至 " + dev.ShortName + " · 音量 " + targetVol + "%" + suffix);
                }
            }
        }

        private void SchedulePostSwitchFinish(AudioDeviceInfo targetDev, int targetVol, bool applySavedVol, bool allowPowerBounce)
        {
            if (_postSwitchTimer != null)
            {
                _postSwitchTimer.Stop();
                _postSwitchTimer = null;
            }
            _postSwitchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _postSwitchTimer.Tick += delegate
            {
                _postSwitchTimer.Stop();
                _postSwitchTimer = null;
                try
                {
                    _fx.Tick();
                    if (applySavedVol)
                    {
                        _audio.SetMasterVolumePercent(targetVol);
                    }
                    string actualOutId = _fx.GetSelectedOutputId();
                    string actualOut = _fx.GetSelectedOutputName();
                    string sysDef = _audio.GetDefaultRenderDeviceId();
                    string fxVirt = _audio.FindFxSoundVirtualDeviceId();
                    bool linkBroken = _fx.IsNativeReady && _fxPower && (
                        string.IsNullOrEmpty(actualOutId) ||
                        !string.Equals(actualOutId, targetDev.Id, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrEmpty(fxVirt) && !string.Equals(sysDef, fxVirt, StringComparison.OrdinalIgnoreCase)));

                    Logger.Write("内置引擎真实硬件落地确认 -> 期望=" + targetDev.FriendlyName + " | 引擎当前=" + (string.IsNullOrEmpty(actualOut) ? "(同步中)" : actualOut) + (linkBroken ? " [需复活]" : ""));

                    if (linkBroken && allowPowerBounce)
                    {
                        BounceFxEngineOutput(targetDev, targetVol, applySavedVol);
                    }
                }
                catch { }
            };
            _postSwitchTimer.Start();
        }

        private void BounceFxEngineOutput(AudioDeviceInfo targetDev, int targetVol, bool applySavedVol)
        {
            if (targetDev == null || !_fx.IsNativeReady || !_fxPower) return;
            try
            {
                Logger.Write("启动引擎软重启复活通道 -> " + targetDev.FriendlyName);
                _fx.SetPower(false);
                _audio.SetDefaultRenderAllRoles(targetDev.Id);
                if (_powerBounceTimer != null)
                {
                    _powerBounceTimer.Stop();
                    _powerBounceTimer = null;
                }
                _powerBounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
                _powerBounceTimer.Tick += delegate
                {
                    _powerBounceTimer.Stop();
                    _powerBounceTimer = null;
                    try
                    {
                        if (!_fxPower || !_fx.IsNativeReady) return;
                        _fx.NotifyDeviceChanged();
                        _fx.SetPower(true);
                        _fx.SwitchOutputAndPreset(targetDev.Id, targetDev.FriendlyName, _fxPreset, true);
                        _fx.Tick();
                        if (applySavedVol) _audio.SetMasterVolumePercent(targetVol);
                        Logger.Write("引擎软重启复活完成 -> 当前输出=" + _fx.GetSelectedOutputName());
                    }
                    catch { }
                };
                _powerBounceTimer.Start();
            }
            catch { }
        }

        /// <summary>
        /// 2 秒轻量音频链路看门狗：检测 HDMI/DP 显示器音响息屏漂移、虚拟声卡脱离或流丢失，自动静默重连。
        /// </summary>
        private void CheckAudioLinkHealth()
        {
            if (!_fx.IsNativeReady || !_fxPower) return;
            if (string.IsNullOrEmpty(_activeDeviceId)) return;

            DateTime now = DateTime.UtcNow;
            if ((now - _lastSwitchUtc).TotalSeconds < 2.2) return;
            if ((now - _lastAutoHealUtc).TotalSeconds < 4.5) return;

            var activeDev = FindDeviceById(_activeDeviceId);
            if (activeDev == null) return;

            string engOutId = _fx.GetSelectedOutputId();
            string sysDefId = _audio.GetDefaultRenderDeviceId();
            string fxVirtId = _audio.FindFxSoundVirtualDeviceId();

            bool engineMismatch = string.IsNullOrEmpty(engOutId) ||
                !string.Equals(engOutId, activeDev.Id, StringComparison.OrdinalIgnoreCase);
            bool sysDefaultStolen = !string.IsNullOrEmpty(fxVirtId) &&
                !string.IsNullOrEmpty(sysDefId) &&
                !string.Equals(sysDefId, fxVirtId, StringComparison.OrdinalIgnoreCase);

            if (engineMismatch || sysDefaultStolen)
            {
                _lastAutoHealUtc = now;
                Logger.Write("看门狗检测到音频链路脱离(引擎错位=" + engineMismatch + ", 默认口被抢=" + sysDefaultStolen + ") -> 自动静默重连 " + activeDev.FriendlyName);
                SwitchToDevice(activeDev, true, true, true);
                if (Visibility == Visibility.Visible && !_fullscreenSleeping && !_isMiniMode)
                {
                    ShowToast("已自动重连 " + activeDev.ShortName);
                }
            }
        }

        private string GetEffectiveGamePreset()
        {
            string wanted = (_cfg != null && !string.IsNullOrWhiteSpace(_cfg.GameModePreset))
                ? _cfg.GameModePreset.Trim()
                : "\u74e6";
            if (_fxPresets.Any(p => string.Equals(p, wanted, StringComparison.OrdinalIgnoreCase)))
                return _fxPresets.First(p => string.Equals(p, wanted, StringComparison.OrdinalIgnoreCase));
            if (_fxPresets.Any(p => string.Equals(p, "\u74e6", StringComparison.OrdinalIgnoreCase)))
                return "\u74e6";
            return _fxPresets.Any(p => string.Equals(p, "Gaming", StringComparison.OrdinalIgnoreCase)) ? "Gaming" : wanted;
        }

        private void SetGameModePreset(string presetName)
        {
            if (string.IsNullOrWhiteSpace(presetName)) return;
            _cfg.GameModePreset = presetName.Trim();
            ConfigStore.Save(_cfg);
            RefreshPresetChips();
            RefreshGameCfgPanel();
            UpdateGamePresetLabels();
            ShowToast("游戏模式预设已设为「" + _cfg.GameModePreset + "」");
        }

        private void ToggleGameCfgCabin()
        {
            _gameCfgOpen = !_gameCfgOpen;
            if (_gameCfgCabin != null)
            {
                _gameCfgCabin.Visibility = _gameCfgOpen ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_gameCfgOpen) RefreshGameCfgPanel();
            UpdateGamePresetLabels();
            RefreshDrawerControls();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                ClampIntoWorkingArea();
                UpdateWallpaperGlassViewbox();
            }));
        }

        private void UpdateGamePresetLabels()
        {
            string gp = GetEffectiveGamePreset();
            if (_gameCfgToggleBtn != null)
            {
                string arrow = _gameCfgOpen ? " \u25B4" : " \u25BE";
                _gameCfgToggleBtn.Content = new TextBlock
                {
                    Text = "\u26A1 " + gp + arrow,
                    FontFamily = UiFont,
                    FontSize = 11,
                    FontWeight = FontWeights.Normal
                };
            }
            if (_valBtn != null)
            {
                AudioDeviceInfo chosen = !string.IsNullOrEmpty(_cfg.GameModeDeviceId) ? FindDeviceById(_cfg.GameModeDeviceId) : null;
                string devTxt = (chosen != null) ? chosen.ShortName : "耳机";
                string micTxt = _cfg.GameModeAutoUnmuteMic ? " + 开麦" : "";
                _valBtn.ToolTip = "一键切 " + devTxt + " + 挂「" + gp + "」预设" + micTxt + "（在音效抽屉可自定义）";
            }
        }

        private void RefreshGameCfgPanel()
        {
            if (_gamePresetWrap == null || _gameDeviceWrap == null) return;
            bool isLight = IsLightBase();
            bool isClear = IsClearWhiteAccent();
            Color acc = GetAccentColor();
            Brush normalBg = new SolidColorBrush(isLight ? Color.FromArgb(26, 15, 23, 42) : Color.FromArgb(36, 255, 255, 255));
            Brush normalFg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;
            Brush accBg = (isLight && isClear)
                ? (Brush)new SolidColorBrush(Color.FromRgb(24, 32, 46))
                : new SolidColorBrush(Color.FromArgb(236, acc.R, acc.G, acc.B));
            Brush accFg = (isLight && isClear)
                ? Brushes.White
                : (Brush)new SolidColorBrush(Color.FromRgb(18, 23, 33));

            string curGamePreset = GetEffectiveGamePreset();
            _gamePresetWrap.Children.Clear();
            var list = new List<string>();
            if (!string.IsNullOrEmpty(curGamePreset)) list.Add(curGamePreset);
            foreach (var p in _fxPresets)
            {
                if (_fx.IsUserPreset(p) && !list.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
                    list.Add(p);
            }
            foreach (var p in _fxPresets)
            {
                if (!list.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
                    list.Add(p);
            }
            foreach (var p in list)
            {
                string cap = p;
                bool sel = string.Equals(cap, curGamePreset, StringComparison.OrdinalIgnoreCase);
                var btn = CreatePillChip(cap == "Bass Boost" ? "Bass" : cap, delegate { SetGameModePreset(cap); });
                btn.Margin = new Thickness(0, 0, 5, 5);
                StyleAccentChip(btn, sel, accBg, accFg, normalBg, normalFg);
                _gamePresetWrap.Children.Add(btn);
            }

            _gameDeviceWrap.Children.Clear();
            bool autoDev = string.IsNullOrEmpty(_cfg.GameModeDeviceId) || FindDeviceById(_cfg.GameModeDeviceId) == null;
            var autoBtn = CreatePillChip("自动选耳机", delegate
            {
                _cfg.GameModeDeviceId = "";
                ConfigStore.Save(_cfg);
                RefreshGameCfgPanel();
                UpdateGamePresetLabels();
                ShowToast("游戏模式目标设备：自动识别耳机");
            });
            autoBtn.Margin = new Thickness(0, 0, 5, 5);
            StyleAccentChip(autoBtn, autoDev, accBg, accFg, normalBg, normalFg);
            _gameDeviceWrap.Children.Add(autoBtn);

            foreach (var dev in _realDevices)
            {
                var capDev = dev;
                bool selDev = !autoDev && string.Equals(capDev.Id, _cfg.GameModeDeviceId, StringComparison.OrdinalIgnoreCase);
                var dbtn = CreatePillChip(capDev.ShortName, delegate
                {
                    _cfg.GameModeDeviceId = capDev.Id;
                    ConfigStore.Save(_cfg);
                    RefreshGameCfgPanel();
                    UpdateGamePresetLabels();
                    ShowToast("游戏模式目标设备已绑定：" + capDev.ShortName);
                });
                dbtn.Margin = new Thickness(0, 0, 5, 5);
                dbtn.ToolTip = capDev.FriendlyName;
                StyleAccentChip(dbtn, selDev, accBg, accFg, normalBg, normalFg);
                _gameDeviceWrap.Children.Add(dbtn);
            }

            if (_gameMicToggleBtn != null)
            {
                StyleAccentChip(_gameMicToggleBtn, _cfg.GameModeAutoUnmuteMic, accBg, accFg, normalBg, normalFg);
            }
            if (_gameCleanToggleBtn != null)
            {
                StyleAccentChip(_gameCleanToggleBtn, _cfg.GameModeCleanBg, accBg, accFg, normalBg, normalFg);
            }
            if (_gameCompExitToggleBtn != null)
            {
                StyleAccentChip(_gameCompExitToggleBtn, _cfg.GameModeCloseCompanionsOnExit, accBg, accFg, normalBg, normalFg);
            }
            if (_gameCompanionsWrap != null)
            {
                _gameCompanionsWrap.Children.Clear();
                if (_cfg.GameModeCompanions == null) _cfg.GameModeCompanions = new List<GameCompanionApp>();
                for (int ci = 0; ci < _cfg.GameModeCompanions.Count; ci++)
                {
                    var capComp = _cfg.GameModeCompanions[ci];
                    if (capComp == null) continue;
                    string label = !string.IsNullOrEmpty(capComp.Name) ? capComp.Name : BackgroundHunter.NormalizeProcName(capComp.ExePath);
                    var cbtn = CreatePillChip(label + " ×", delegate
                    {
                        _cfg.GameModeCompanions.Remove(capComp);
                        ConfigStore.Save(_cfg);
                        RefreshGameCfgPanel();
                        ShowToast("已移出游戏联动：" + label);
                    });
                    cbtn.Margin = new Thickness(0, 0, 5, 5);
                    cbtn.ToolTip = "点击移出联动启动 · 路径：" + (capComp.ExePath ?? "");
                    StyleAccentChip(cbtn, true, accBg, accFg, normalBg, normalFg);
                    _gameCompanionsWrap.Children.Add(cbtn);
                }

                var addCompBtn = CreatePillChip("+ 添加程序", delegate { AddGameCompanionDialog(); });
                addCompBtn.Margin = new Thickness(0, 0, 5, 5);
                addCompBtn.ToolTip = "选择任意 .exe 或桌面快捷方式（如 Pavise / 加速器 / 语音）进游戏自动启动";
                StyleAccentChip(addCompBtn, false, accBg, accFg, normalBg, normalFg);
                _gameCompanionsWrap.Children.Add(addCompBtn);
            }
        }

        private void AddGameCompanionDialog()
        {
            try
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "选择进游戏时自动启动的伴侣程序（支持快捷方式）",
                    Filter = "程序或快捷方式 (*.exe;*.lnk)|*.exe;*.lnk|所有文件 (*.*)|*.*",
                    DereferenceLinks = true,
                    CheckFileExists = true
                };
                if (dlg.ShowDialog() == true && !string.IsNullOrEmpty(dlg.FileName))
                {
                    string exePath = dlg.FileName;
                    string procName = BackgroundHunter.NormalizeProcName(exePath);
                    string dispName = System.IO.Path.GetFileNameWithoutExtension(exePath);
                    if (_cfg.GameModeCompanions == null) _cfg.GameModeCompanions = new List<GameCompanionApp>();

                    bool exists = _cfg.GameModeCompanions.Any(x =>
                        x != null && string.Equals(x.ExePath, exePath, StringComparison.OrdinalIgnoreCase));
                    if (!exists)
                    {
                        _cfg.GameModeCompanions.Add(new GameCompanionApp
                        {
                            Name = dispName,
                            ExePath = exePath,
                            ProcessName = procName
                        });
                        ConfigStore.Save(_cfg);
                        RefreshGameCfgPanel();
                        RunBgScan();
                        ShowToast("已添加游戏伴侣「" + dispName + "」（自动免清理）");
                    }
                    else
                    {
                        ShowToast("「" + dispName + "」已在联动启动列表中");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Write("添加游戏伴侣失败: " + ex.Message);
            }
        }

        private void TriggerValorantMode(bool fromAutoDetect)
        {
            RefreshDeviceMapFast();
            AudioDeviceInfo hp = null;
            if (!string.IsNullOrEmpty(_cfg.GameModeDeviceId))
            {
                hp = FindDeviceById(_cfg.GameModeDeviceId);
            }
            if (hp == null)
            {
                hp = _realDevices.FirstOrDefault(d => d.Category == "headphone")
                     ?? _realDevices.FirstOrDefault(d => d.Category == "bluetooth")
                     ?? _realDevices.FirstOrDefault();
            }
            if (hp == null)
            {
                ShowToast("未检测到可用输出设备");
                return;
            }

            string gamePreset = GetEffectiveGamePreset();
            if (_cfg.DevicePresets == null) _cfg.DevicePresets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _cfg.DevicePresets[hp.Id] = gamePreset;
            if (!string.IsNullOrEmpty(hp.LegacyKey)) _cfg.DevicePresets[hp.LegacyKey] = gamePreset;

            if (_cfg.GameModeAutoUnmuteMic)
            {
                _micMuted = false;
                _audio.SetMicMuted(false);
                UpdateMicVisual();
            }
            SwitchToDevice(hp, false, true);

            // 游戏模式联动 1：顺手清理当前后台残留（伴侣与出声软件自动豁免）
            string extraNote = "";
            if (_cfg.GameModeCleanBg)
            {
                try
                {
                    var scan = _bgHunter.ScanBackgroundResidues(_cfg, CollectActiveAudioProcNames());
                    var kr = _bgHunter.KillAllGroups(scan.Groups);
                    _lastBgScan = _bgHunter.ScanBackgroundResidues(_cfg, CollectActiveAudioProcNames());
                    UpdateBgIndicators();
                    if (_drawerOpen && _activeTab == "bg") RefreshBgDrawerUi();
                    if (kr.KilledGroups > 0)
                    {
                        extraNote += " · 清 " + kr.KilledGroups + " 组(" + kr.FreedMb + "MB)";
                    }
                }
                catch (Exception ex) { Logger.Write("游戏模式清后台异常: " + ex.Message); }
            }

            // 游戏模式联动 2：自动启动通用游戏伴侣程序（如 Pavise / 加速器 / 语音）
            if (_cfg.GameModeCompanions != null && _cfg.GameModeCompanions.Count > 0)
            {
                var launched = BackgroundHunter.LaunchCompanions(_cfg.GameModeCompanions);
                if (launched.Count > 0)
                {
                    extraNote += " · 已启 " + string.Join("/", launched.Take(2).ToArray());
                }
            }

            string micNote = _cfg.GameModeAutoUnmuteMic ? " + 开麦" : "";
            ShowToast(fromAutoDetect
                ? ("检测到游戏启动：" + hp.ShortName + " + " + gamePreset + micNote + extraNote)
                : ("游戏模式就绪：" + hp.ShortName + " + " + gamePreset + micNote + extraNote));
        }

        private void ToggleFxPowerAsync()
        {
            if (!_fx.IsNativeReady)
            {
                ShowToast("当前电脑未安装虚拟声卡驱动，运行在纯净直通模式");
                return;
            }
            _fxPower = !_fxPower;
            _fx.SetPower(_fxPower);
            if (!_fxPower)
            {
                var cur = FindDeviceById(_activeDeviceId);
                if (cur != null) _audio.SetDefaultRenderAllRoles(cur.Id);
            }
            UpdateTilesVisual();
            RefreshDrawerControls();
            ShowToast(_fxPower ? "内置音效增强已开启" : "已切为直通关闭（零开销）");
        }

        private void SelectFxPresetAsync(string presetName)
        {
            _fxPreset = presetName;
            var cur = FindDeviceById(_activeDeviceId);
            if (cur != null)
            {
                if (_cfg.DevicePresets == null) _cfg.DevicePresets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _cfg.DevicePresets[cur.Id] = presetName;
                if (!string.IsNullOrEmpty(cur.LegacyKey)) _cfg.DevicePresets[cur.LegacyKey] = presetName;
            }
            ConfigStore.Save(_cfg);

            if (_fx.IsNativeReady)
            {
                _fxPower = true;
                _fx.SetPower(true);
                _fx.LoadPreset(presetName);
                ShowToast("预设 -> " + presetName);
            }
            else
            {
                ShowToast("当前为直通模式，装入 Driver 虚拟声卡后即可启用「" + presetName + "」");
            }
            UpdateTilesVisual();
            RefreshPresetChips();
            ResetDeleteConfirmState();
            RefreshDrawerControls();
            if (_fxTuneOpen) SyncTuningControlsFromEngine();
        }

        private void StartCreateCustomPresetFlow()
        {
            if (!_fx.IsNativeReady)
            {
                ShowToast("当前为直通模式，安装 Driver 虚拟声卡后即可自定义调音");
                return;
            }
            _fxPower = true;
            _fx.SetPower(true);
            _fx.ResetAllFlat();
            if (!_fxTuneOpen)
            {
                _fxTuneOpen = true;
                _fxTuneCabin.Visibility = Visibility.Visible;
            }
            SyncTuningControlsFromEngine();
            OpenInlinePresetNameRow(true);
            RefreshDrawerControls();
            ShowToast("已进入空白自定义模式（参数已归零），调好后起名保存");
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                ClampIntoWorkingArea();
                UpdateWallpaperGlassViewbox();
            }));
        }

        private void OpenInlinePresetNameRow(bool blankDefault)
        {
            if (!_fx.IsNativeReady)
            {
                ShowToast("当前为直通模式，无法保存音效预设");
                return;
            }
            _fxNameRowOpen = true;
            Win11Native.ApplyToolWindowStyle(_hwnd, false);
            _fxNameRow.Visibility = Visibility.Visible;
            ResetDeleteConfirmState();

            string suggest = "自调 1";
            if (!blankDefault && !string.IsNullOrWhiteSpace(_fxPreset))
            {
                suggest = _fx.CanDeletePreset(_fxPreset) ? (_fxPreset + " 2") : (_fxPreset + " 自定义");
            }
            else
            {
                for (int n = 1; n <= 99; n++)
                {
                    string cand = "自调 " + n;
                    if (!_fxPresets.Any(p => string.Equals(p, cand, StringComparison.OrdinalIgnoreCase)))
                    {
                        suggest = cand;
                        break;
                    }
                }
            }
            _fxNameBox.Text = suggest;
            _fxNameBox.Focus();
            _fxNameBox.SelectAll();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                ClampIntoWorkingArea();
                UpdateWallpaperGlassViewbox();
            }));
        }

        private void CloseInlinePresetNameRow()
        {
            _fxNameRowOpen = false;
            ApplyDesktopZOrder();
            if (_fxNameRow != null) _fxNameRow.Visibility = Visibility.Collapsed;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                ClampIntoWorkingArea();
                UpdateWallpaperGlassViewbox();
            }));
        }

        private void ConfirmSaveNamedPreset()
        {
            string name = FxSoundBridge.SanitizePresetName(_fxNameBox != null ? _fxNameBox.Text : "");
            if (string.IsNullOrWhiteSpace(name))
            {
                ShowToast("请输入预设名称");
                if (_fxNameBox != null) _fxNameBox.Focus();
                return;
            }
            SaveCurrentFxTuningAs(name);
            CloseInlinePresetNameRow();
        }

        private void OverwriteCurrentUserPreset()
        {
            if (!_fx.IsNativeReady) return;
            if (!_fx.CanDeletePreset(_fxPreset))
            {
                OpenInlinePresetNameRow(false);
                return;
            }
            SaveCurrentFxTuningAs(_fxPreset);
        }

        private void ResetDeleteConfirmState()
        {
            _fxDeleteConfirm = false;
            if (_fxDeleteResetTimer != null)
            {
                _fxDeleteResetTimer.Stop();
            }
        }

        private void HandleDeleteCurrentPresetClick()
        {
            if (!_fx.CanDeletePreset(_fxPreset))
            {
                ShowToast("内置预设受保护不可删除");
                return;
            }
            if (!_fxDeleteConfirm)
            {
                _fxDeleteConfirm = true;
                RefreshDrawerControls();
                if (_fxDeleteResetTimer == null)
                {
                    _fxDeleteResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                    _fxDeleteResetTimer.Tick += delegate
                    {
                        ResetDeleteConfirmState();
                        RefreshDrawerControls();
                    };
                }
                _fxDeleteResetTimer.Stop();
                _fxDeleteResetTimer.Start();
                ShowToast("再次点击「确认删?」即可永久删除「" + _fxPreset + "」");
                return;
            }

            string target = _fxPreset;
            ResetDeleteConfirmState();
            DeleteCustomPresetByName(target);
        }

        private void DeleteCustomPresetByName(string target)
        {
            if (!_fx.CanDeletePreset(target))
            {
                ShowToast("内置预设受保护不可删除");
                return;
            }
            if (_fx.DeleteUserPreset(target))
            {
                _fxPresets = _fx.GetPresetNames();
                bool deletedCurrent = string.Equals(_fxPreset, target, StringComparison.OrdinalIgnoreCase);
                // 若删除的是当前游戏模式预设，安全回退到内置「瓦」
                if (string.Equals(_cfg.GameModePreset, target, StringComparison.OrdinalIgnoreCase))
                {
                    _cfg.GameModePreset = "\u74e6";
                }
                if (deletedCurrent)
                {
                    string fallback = _fxPresets.Any(p => string.Equals(p, "General", StringComparison.OrdinalIgnoreCase))
                        ? "General"
                        : (_fxPresets.Count > 0 ? _fxPresets[0] : "\u74e6");
                    _fxPreset = fallback;
                    var cur = FindDeviceById(_activeDeviceId);
                    if (cur != null)
                    {
                        _cfg.DevicePresets[cur.Id] = fallback;
                        if (!string.IsNullOrEmpty(cur.LegacyKey)) _cfg.DevicePresets[cur.LegacyKey] = fallback;
                    }
                    if (_fx.IsNativeReady && _fxPower) _fx.LoadPreset(fallback);
                }
                if (!_fxPresets.Any(p => _fx.CanDeletePreset(p)))
                {
                    _fxPresetManageMode = false;
                }
                ConfigStore.Save(_cfg);
                UpdateTilesVisual();
                RefreshPresetChips();
                if (_gameCfgOpen) RefreshGameCfgPanel();
                if (_fxTuneOpen) SyncTuningControlsFromEngine();
                RefreshDrawerControls();
                ShowToast("已删除自定义预设「" + target + "」");
            }
            else
            {
                ShowToast("删除失败，请查看运行日志");
            }
        }

        private void ToggleFxTuneCabin()
        {
            _fxTuneOpen = !_fxTuneOpen;
            _fxTuneCabin.Visibility = _fxTuneOpen ? Visibility.Visible : Visibility.Collapsed;
            if (_fxTuneOpen)
            {
                SyncTuningControlsFromEngine();
            }
            else
            {
                CloseInlinePresetNameRow();
                ResetDeleteConfirmState();
            }
            RefreshDrawerControls();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                ClampIntoWorkingArea();
                UpdateWallpaperGlassViewbox();
            }));
        }

        private void SwitchFxTuneSubTab(string sub)
        {
            _fxTuneSubTab = sub;
            _fxEffPane.Visibility = (sub == "eff") ? Visibility.Visible : Visibility.Collapsed;
            _fxEqPane.Visibility = (sub == "eq") ? Visibility.Visible : Visibility.Collapsed;
            SyncTuningControlsFromEngine();
            RefreshDrawerControls();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                ClampIntoWorkingArea();
                UpdateWallpaperGlassViewbox();
            }));
        }

        private void SyncTuningControlsFromEngine()
        {
            if (!_fx.IsNativeReady) return;
            _syncingFxControls = true;
            try
            {
                float[] eff = _fx.GetEffects();
                for (int i = 0; i < 5 && i < eff.Length; i++)
                {
                    double v = Math.Max(0, Math.Min(100, Math.Round(eff[i] * 10.0)));
                    _fxEffSliders[i].Value = v;
                    _fxEffVals[i].Text = (v / 10.0).ToString("0.0");
                }

                float[] freqs, gains;
                _fx.GetEqBands(out freqs, out gains);
                for (int i = 0; i < 10 && i < gains.Length; i++)
                {
                    UpdateEqBarVisual(i, gains[i]);
                    if (i < freqs.Length && freqs[i] > 0)
                    {
                        float f = freqs[i];
                        _fxEqFreqLabels[i].Text = (f >= 1000.0f)
                            ? ((f >= 10000.0f) ? Math.Round(f / 1000.0f).ToString("0") + "k" : (f / 1000.0f).ToString("0.0") + "k")
                            : Math.Round(f).ToString("0");
                    }
                }
            }
            finally
            {
                _syncingFxControls = false;
            }
        }

        private void ApplyEqFromPointer(int band, double y, double h)
        {
            if (h < 10) h = 64;
            double ratio = Math.Max(0.0, Math.Min(1.0, 1.0 - y / h));
            float db = (float)(Math.Round((ratio * 24.0 - 12.0) * 2.0) / 2.0);
            _fx.SetEqGain(band, db);
            UpdateEqBarVisual(band, db);
        }

        private void UpdateEqBarVisual(int band, float db)
        {
            if (band < 0 || band >= 10) return;
            double norm = Math.Max(0.0, Math.Min(1.0, (db + 12.0) / 24.0));
            _fxEqFills[band].Height = Math.Max(3.0, norm * 62.0);
            string txt = (db > 0.05f) ? ("+" + db.ToString("0.#")) : ((db < -0.05f) ? db.ToString("0.#") : "0");
            _fxEqDbLabels[band].Text = txt;
        }

        private void SaveCurrentFxTuningAs(string targetName)
        {
            if (!_fx.IsNativeReady || string.IsNullOrWhiteSpace(targetName)) return;
            if (_fx.SaveCurrentPreset(targetName))
            {
                _fxPreset = targetName;
                _fxPresets = _fx.GetPresetNames();
                var cur = FindDeviceById(_activeDeviceId);
                if (cur != null)
                {
                    _cfg.DevicePresets[cur.Id] = targetName;
                    if (!string.IsNullOrEmpty(cur.LegacyKey)) _cfg.DevicePresets[cur.LegacyKey] = targetName;
                }
                ConfigStore.Save(_cfg);
                UpdateTilesVisual();
                RefreshPresetChips();
                if (_gameCfgOpen) RefreshGameCfgPanel();
                RefreshDrawerControls();
                ShowToast("已保存自定义预设「" + targetName + "」");
            }
            else
            {
                ShowToast("保存预设失败，请查看运行日志");
            }
        }

        private void ToggleMicMute()
        {
            _micMuted = !_micMuted;
            _audio.SetMicMuted(_micMuted);
            UpdateMicVisual();
            ShowToast(_micMuted ? "麦克风已全局静音（防社死）" : "麦克风已打开");
        }

        private void ApplyVolumeFromMouse(double x)
        {
            double w = _volTrack.ActualWidth > 10 ? _volTrack.ActualWidth : 262;
            int pct = (int)Math.Round(Math.Max(0, Math.Min(100, x / w * 100.0)));
            if (pct == _masterVol && !_masterMuted) return;
            _masterVol = pct;
            _masterMuted = (pct == 0);
            _audio.SetMasterVolumePercent(pct);
            UpdateVolumeVisual();
        }

        private void OnCardMouseWheel(object sender, MouseWheelEventArgs e)
        {
            int delta = e.Delta > 0 ? 4 : -4;
            int next = Math.Max(0, Math.Min(100, _masterVol + delta));
            _masterVol = next;
            _masterMuted = (next == 0);
            _audio.SetMasterVolumePercent(next);
            SaveCurrentDeviceVolume();
            UpdateVolumeVisual();
            e.Handled = true;
        }

        // ============================================================
        // 下拉抽屉 & 分应用混音器
        // ============================================================
        private void ToggleDrawer()
        {
            _drawerOpen = !_drawerOpen;
            _drawerPanel.Visibility = _drawerOpen ? Visibility.Visible : Visibility.Collapsed;
            IconLibrary.SetPathIcon(_drawerArrowPath, _drawerOpen ? IconLibrary.ChevronUp : IconLibrary.ChevronDown, null);
            if (_drawerOpen && _activeTab == "mixer") RefreshAppMixerUi();
            var op = Dispatcher.BeginInvoke(new Action(delegate
            {
                ClampIntoWorkingArea();
                UpdateWallpaperGlassViewbox();
            }), DispatcherPriority.Loaded);
            if (op == null) return;
        }

        private void OpenDrawerToTab(string tab)
        {
            if (!_drawerOpen)
            {
                ToggleDrawer();
            }
            SwitchDrawerTab(tab);
        }

        private void SwitchDrawerTab(string tab)
        {
            _activeTab = tab;
            _paneMixer.Visibility = (tab == "mixer") ? Visibility.Visible : Visibility.Collapsed;
            _paneFx.Visibility = (tab == "fx") ? Visibility.Visible : Visibility.Collapsed;
            if (_paneBg != null) _paneBg.Visibility = (tab == "bg") ? Visibility.Visible : Visibility.Collapsed;
            _paneLook.Visibility = (tab == "look") ? Visibility.Visible : Visibility.Collapsed;
            if (tab == "mixer") RefreshAppMixerUi();
            if (tab == "bg")
            {
                RunBgScan();
                RefreshBgDrawerUi();
            }
            RefreshDrawerControls();
            var op = Dispatcher.BeginInvoke(new Action(delegate
            {
                ClampIntoWorkingArea();
                UpdateWallpaperGlassViewbox();
            }), DispatcherPriority.Loaded);
            if (op == null) return;
        }

        private void RefreshAppMixerUi()
        {
            _sessionsHost.Children.Clear();
            bool isLight = IsLightBase();
            Brush fg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;

            var sessions = _audio.GetAppAudioSessions();
            if (sessions.Count == 0)
            {
                _sessionsHost.Children.Add(new TextBlock
                {
                    Text = "当前没有正在出声的应用",
                    FontFamily = UiFont,
                    FontSize = 11.5,
                    Opacity = 0.72,
                    Foreground = fg,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 6, 0, 6)
                });
                return;
            }

            foreach (var sess in sessions.Take(6))
            {
                var captured = sess;
                var cat = IconLibrary.ClassifyApp(captured.ProcessName, captured.DisplayName);

                var row = new Grid { Margin = new Thickness(0, 0, 0, 7) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });

                string iconData = captured.IsMuted ? IconLibrary.SpeakerMute : cat.GeometryData;
                Color icoColor = captured.IsMuted ? Color.FromRgb(251, 113, 133) : cat.IconColor;
                Color icoBg = captured.IsMuted ? Color.FromArgb(72, 244, 63, 94) : cat.BgColor;

                var catBtn = MakeVectorMiniButton(iconData, 12.5, new SolidColorBrush(icoColor), new SolidColorBrush(icoBg), "点击单应用静音/恢复");
                catBtn.Width = 25;
                catBtn.Height = 25;
                catBtn.Margin = new Thickness(0, 0, 8, 0);
                catBtn.Click += delegate
                {
                    captured.IsMuted = !captured.IsMuted;
                    _audio.SetAppVolume(captured.ProcessId, captured.VolumePercent, captured.IsMuted);
                    RefreshAppMixerUi();
                };
                Grid.SetColumn(catBtn, 0);
                row.Children.Add(catBtn);

                var nameTxt = new TextBlock
                {
                    Text = captured.DisplayName,
                    FontFamily = UiFont,
                    FontSize = 11.5,
                    FontWeight = FontWeights.Normal,
                    Foreground = fg,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = captured.ProcessName + " (PID " + captured.ProcessId + ")"
                };
                Grid.SetColumn(nameTxt, 1);
                row.Children.Add(nameTxt);

                var pctTxt = new TextBlock
                {
                    Text = captured.IsMuted ? "静" : (captured.VolumePercent + "%"),
                    FontFamily = MonoFont,
                    FontSize = 10.5,
                    Foreground = fg,
                    Opacity = 0.88,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(pctTxt, 3);
                row.Children.Add(pctTxt);

                var sl = CreateAppleSlider(0, 100, captured.VolumePercent);
                sl.Margin = new Thickness(4, 0, 4, 0);
                sl.ValueChanged += delegate(object s, RoutedPropertyChangedEventArgs<double> ev)
                {
                    int v = (int)Math.Round(ev.NewValue);
                    pctTxt.Text = v + "%";
                    _audio.SetAppVolume(captured.ProcessId, v, null);
                };
                Grid.SetColumn(sl, 2);
                row.Children.Add(sl);

                _sessionsHost.Children.Add(row);
            }
        }

        private void RefreshPresetChips()
        {
            _presetWrap.Children.Clear();
            bool isLight = IsLightBase();
            bool isClear = IsClearWhiteAccent();
            Color acc = GetAccentColor();
            Brush activeChipBg = (isLight && isClear)
                ? (Brush)new SolidColorBrush(Color.FromRgb(24, 32, 46))
                : new SolidColorBrush(Color.FromArgb(236, acc.R, acc.G, acc.B));
            Brush activeChipFg = (isLight && isClear)
                ? Brushes.White
                : (Brush)new SolidColorBrush(Color.FromRgb(18, 23, 33));
            string gamePreset = GetEffectiveGamePreset();
            UpdateGamePresetLabels();
            var showList = new List<string>();
            // 1. 优先保留当前绑定的游戏预设 + 用户自调保存的所有预设，保证永远可见
            if (!string.IsNullOrEmpty(gamePreset)) showList.Add(gamePreset);
            foreach (var p in _fxPresets)
            {
                if (_fx.IsUserPreset(p) && !showList.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
                    showList.Add(p);
            }
            // 2. 常用经典预设
            string[] preferred = new string[] { "\u74e6", "General", "Music", "Movies", "Bass Boost", "Gaming", "Voice" };
            foreach (var p in preferred)
            {
                if (_fxPresets.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)) || p == "\u74e6" || p == "General")
                {
                    if (!showList.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
                        showList.Add(p);
                }
            }
            foreach (var p in _fxPresets)
            {
                if (showList.Count >= 12) break;
                if (!showList.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
                    showList.Add(p);
            }

            bool hasDeletableCustom = _fxPresets.Any(p => _fx.CanDeletePreset(p));
            if (!hasDeletableCustom) _fxPresetManageMode = false;

            foreach (var preset in showList)
            {
                string captured = preset;
                bool isCur = string.Equals(captured, _fxPreset, StringComparison.OrdinalIgnoreCase) && _fxPower;
                bool isGame = string.Equals(captured, gamePreset, StringComparison.OrdinalIgnoreCase);
                bool canDel = _fx.CanDeletePreset(captured);
                string baseLabel = captured == "Bass Boost" ? "Bass" : captured;
                string chipLabel = isGame ? ("\u26A1 " + baseLabel) : baseLabel;
                var chip = CreatePillChip(chipLabel, delegate { SelectFxPresetAsync(captured); });
                chip.ToolTip = isGame
                    ? "当前游戏模式预设（点击切换）"
                    : (canDel ? "自定义预设（点「管理」可一键删除）" : "点击切换预设");

                if (isCur)
                {
                    chip.Background = activeChipBg;
                    chip.Foreground = activeChipFg;
                    chip.BorderBrush = Brushes.Transparent;
                }
                else
                {
                    chip.Background = new SolidColorBrush(isLight ? Color.FromArgb(26, 15, 23, 42) : Color.FromArgb(36, 255, 255, 255));
                    chip.Foreground = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;
                }

                if (_fxPresetManageMode && canDel)
                {
                    var host = new Grid { Margin = new Thickness(0, 0, 7, 6) };
                    host.Children.Add(chip);

                    var delBadge = new Border
                    {
                        Width = 15,
                        Height = 15,
                        CornerRadius = new CornerRadius(7.5),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Top,
                        Margin = new Thickness(0, -4, -4, 0),
                        Background = new SolidColorBrush(Color.FromArgb(228, 186, 36, 58)),
                        BorderBrush = new SolidColorBrush(Color.FromArgb(195, 255, 255, 255)),
                        BorderThickness = new Thickness(0.9),
                        Cursor = Cursors.Hand,
                        ToolTip = "删除自定义预设「" + captured + "」",
                        Child = new TextBlock
                        {
                            Text = "\u00D7",
                            Foreground = Brushes.White,
                            FontFamily = UiFontBold,
                            FontSize = 10,
                            FontWeight = FontWeights.Bold,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(0, -1, 0, 0)
                        }
                    };
                    delBadge.MouseEnter += delegate { delBadge.Background = new SolidColorBrush(Color.FromArgb(250, 224, 42, 68)); };
                    delBadge.MouseLeave += delegate { delBadge.Background = new SolidColorBrush(Color.FromArgb(228, 186, 36, 58)); };
                    delBadge.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs ev)
                    {
                        ev.Handled = true;
                        DeleteCustomPresetByName(captured);
                    };
                    host.Children.Add(delBadge);
                    _presetWrap.Children.Add(host);
                }
                else
                {
                    chip.Margin = new Thickness(0, 0, 5, 5);
                    _presetWrap.Children.Add(chip);
                }
            }

            // 末尾追加轻量「+ 自定义」玻璃胶囊，一键进入空白完全自定义调音
            var addBtn = CreatePillChip("+ 自定义", delegate { StartCreateCustomPresetFlow(); });
            addBtn.Margin = new Thickness(0, 0, 5, 5);
            addBtn.ToolTip = "从零新建完全自定义音效预设";
            addBtn.Background = new SolidColorBrush(isLight ? Color.FromArgb(14, 15, 23, 42) : Color.FromArgb(20, 255, 255, 255));
            addBtn.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(72, 15, 23, 42) : Color.FromArgb(88, 255, 255, 255));
            addBtn.Foreground = isLight ? new SolidColorBrush(Color.FromArgb(210, 15, 23, 42)) : new SolidColorBrush(Color.FromArgb(228, 255, 255, 255));
            _presetWrap.Children.Add(addBtn);

            // 有自建预设时自动显示「管理 / 完成」胶囊，点开后所有自建预设右上角浮出小圆 ×
            if (hasDeletableCustom)
            {
                var mgrBtn = CreatePillChip(_fxPresetManageMode ? "完成" : "管理", delegate
                {
                    _fxPresetManageMode = !_fxPresetManageMode;
                    RefreshPresetChips();
                });
                mgrBtn.Margin = new Thickness(0, 0, 5, 5);
                mgrBtn.ToolTip = _fxPresetManageMode ? "退出管理模式" : "管理并删除自定义预设";
                if (_fxPresetManageMode)
                {
                    mgrBtn.Background = new SolidColorBrush(Color.FromArgb(196, 172, 38, 60));
                    mgrBtn.Foreground = Brushes.White;
                    mgrBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(115, 255, 198, 208));
                }
                else
                {
                    mgrBtn.Background = new SolidColorBrush(isLight ? Color.FromArgb(14, 15, 23, 42) : Color.FromArgb(20, 255, 255, 255));
                    mgrBtn.BorderBrush = new SolidColorBrush(isLight ? Color.FromArgb(72, 15, 23, 42) : Color.FromArgb(88, 255, 255, 255));
                    mgrBtn.Foreground = isLight ? new SolidColorBrush(Color.FromArgb(210, 15, 23, 42)) : new SolidColorBrush(Color.FromArgb(228, 255, 255, 255));
                }
                _presetWrap.Children.Add(mgrBtn);
            }
        }

        private void RefreshDrawerControls()
        {
            bool isLight = IsLightBase();
            bool isClear = IsClearWhiteAccent();
            Color acc = GetAccentColor();
            Brush normalBg = new SolidColorBrush(isLight ? Color.FromArgb(26, 15, 23, 42) : Color.FromArgb(34, 255, 255, 255));
            Brush normalFg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;
            Brush accBg = (isLight && isClear)
                ? (Brush)new SolidColorBrush(Color.FromRgb(24, 32, 46))
                : new SolidColorBrush(Color.FromArgb(236, acc.R, acc.G, acc.B));
            Brush darkTxt = (isLight && isClear)
                ? Brushes.White
                : (Brush)new SolidColorBrush(Color.FromRgb(18, 23, 33));

            StyleTab(_tabMixerBtn, _activeTab == "mixer");
            StyleTab(_tabFxBtn, _activeTab == "fx");
            if (_tabBgBtn != null) StyleTab(_tabBgBtn, _activeTab == "bg");
            StyleTab(_tabLookBtn, _activeTab == "look");

            if (_bgRescanBtn != null)
            {
                StyleAccentChip(_bgRescanBtn, false, accBg, darkTxt, normalBg, normalFg);
            }
            if (_bgKillAllBtn != null)
            {
                StyleAccentChip(_bgKillAllBtn, _lastBgScan != null && _lastBgScan.Groups.Count > 0, accBg, darkTxt, normalBg, normalFg);
            }
            if (_bgDynamicCleanBtn != null)
            {
                StyleAccentChip(_bgDynamicCleanBtn, true, accBg, darkTxt, normalBg, normalFg);
            }
            if (_bgStyleBadgeBtn != null && _bgStyleBarBtn != null)
            {
                bool isBar = (_cfg.BgEntryStyle == "bar");
                StyleAccentChip(_bgStyleBadgeBtn, !isBar, accBg, darkTxt, normalBg, normalFg);
                StyleAccentChip(_bgStyleBarBtn, isBar, accBg, darkTxt, normalBg, normalFg);
            }

            _fxPowerBtn.Content = new TextBlock { Text = _fxPower ? "已开启" : "已直通", FontFamily = UiFont, FontSize = 11, FontWeight = FontWeights.Normal };
            _fxPowerBtn.Background = _fxPower ? accBg : normalBg;
            _fxPowerBtn.Foreground = _fxPower ? darkTxt : normalFg;

            if (_fxTuneToggleBtn != null)
            {
                _fxTuneToggleBtn.Content = new TextBlock { Text = _fxTuneOpen ? "收起 ▴" : "精调 ▾", FontFamily = UiFont, FontSize = 11, FontWeight = FontWeights.Normal };
                StyleAccentChip(_fxTuneToggleBtn, _fxTuneOpen, accBg, darkTxt, normalBg, normalFg);
                StyleAccentChip(_fxSubEffBtn, _fxTuneSubTab == "eff", accBg, darkTxt, normalBg, normalFg);
                StyleAccentChip(_fxSubEqBtn, _fxTuneSubTab == "eq", accBg, darkTxt, normalBg, normalFg);
                StyleAccentChip(_fxEqResetBtn, false, accBg, darkTxt, normalBg, normalFg);

                bool canDel = _fx.CanDeletePreset(_fxPreset);
                if (_fxOverwriteBtn != null)
                {
                    _fxOverwriteBtn.Visibility = canDel ? Visibility.Visible : Visibility.Collapsed;
                    StyleAccentChip(_fxOverwriteBtn, false, accBg, darkTxt, normalBg, normalFg);
                }
                if (_fxSaveAsBtn != null)
                {
                    _fxSaveAsBtn.Content = new TextBlock
                    {
                        Text = canDel ? "另存为..." : "另存为自定义",
                        FontFamily = UiFont,
                        FontSize = 11,
                        FontWeight = FontWeights.Normal
                    };
                    StyleAccentChip(_fxSaveAsBtn, _fxNameRowOpen, accBg, darkTxt, normalBg, normalFg);
                }
                if (_fxDeleteBtn != null)
                {
                    _fxDeleteBtn.Visibility = canDel ? Visibility.Visible : Visibility.Collapsed;
                    _fxDeleteBtn.Content = new TextBlock
                    {
                        Text = _fxDeleteConfirm ? "确认删?" : "删除",
                        FontFamily = UiFont,
                        FontSize = 11,
                        FontWeight = FontWeights.Normal
                    };
                    _fxDeleteBtn.Background = _fxDeleteConfirm
                        ? (Brush)new SolidColorBrush(Color.FromArgb(208, 190, 34, 56))
                        : new SolidColorBrush(Color.FromArgb(95, 168, 42, 64));
                    _fxDeleteBtn.Foreground = Brushes.White;
                }
                if (_fxNameOkBtn != null) StyleAccentChip(_fxNameOkBtn, true, accBg, darkTxt, normalBg, normalFg);
                if (_fxNameCancelBtn != null) StyleAccentChip(_fxNameCancelBtn, false, accBg, darkTxt, normalBg, normalFg);
            }

            if (_gameCfgToggleBtn != null)
            {
                StyleAccentChip(_gameCfgToggleBtn, _gameCfgOpen, accBg, darkTxt, normalBg, normalFg);
            }
            if (_gameCfgOpen) RefreshGameCfgPanel();

            _autoValBtn.Content = new TextBlock { Text = _cfg.AutoValorant ? "自动:开" : "自动:关", FontFamily = UiFont, FontSize = 11, FontWeight = FontWeights.Normal };
            _autoValBtn.Background = _cfg.AutoValorant
                ? (Brush)new SolidColorBrush(Color.FromArgb(182, 162, 38, 60))
                : normalBg;
            _autoValBtn.Foreground = _cfg.AutoValorant ? Brushes.White : normalFg;

            // 高亮匹配的质感预设（允许 ±0.03 容差）
            bool isCrystal = Math.Abs(_cfg.BgOpacity - 0.00) <= 0.03 && Math.Abs(_cfg.BgBlur - 0.10) <= 0.04;
            bool isLiquid = Math.Abs(_cfg.BgOpacity - 0.16) <= 0.03 && Math.Abs(_cfg.BgBlur - 0.68) <= 0.04;
            bool isMist = Math.Abs(_cfg.BgOpacity - 0.54) <= 0.03 && Math.Abs(_cfg.BgBlur - 0.84) <= 0.04;
            StyleAccentChip(_preCrystalBtn, isCrystal, accBg, darkTxt, normalBg, normalFg);
            StyleAccentChip(_preLiquidBtn, isLiquid, accBg, darkTxt, normalBg, normalFg);
            StyleAccentChip(_preMistBtn, isMist, accBg, darkTxt, normalBg, normalFg);

            StyleAccentChip(_baseDarkBtn, _cfg.BaseTheme == "dark", accBg, darkTxt, normalBg, normalFg);
            StyleAccentChip(_baseLightBtn, _cfg.BaseTheme == "light", accBg, darkTxt, normalBg, normalFg);
            StyleAccentChip(_accWpBtn, _cfg.AccentMode == "wallpaper", accBg, darkTxt, normalBg, normalFg);
            StyleAccentChip(_accDefBtn, _cfg.AccentMode == "default", accBg, darkTxt, normalBg, normalFg);

            var defDev = FindDefaultDevice();
            if (_defDeviceLabel != null)
            {
                _defDeviceLabel.Text = (defDev != null) ? defDev.ShortName : "跟随系统";
            }
            if (_setCurrentAsDefaultBtn != null)
            {
                bool curIsDef = IsDefaultDevice(FindDeviceById(_activeDeviceId));
                StyleAccentChip(_setCurrentAsDefaultBtn, curIsDef, accBg, darkTxt, normalBg, normalFg);
            }

            _topMostBtn.Content = new TextBlock { Text = _cfg.TopMost ? "置顶:开" : "贴桌面", FontFamily = UiFont, FontSize = 11, FontWeight = FontWeights.Normal };
            _topMostBtn.Background = _cfg.TopMost ? accBg : normalBg;
            _topMostBtn.Foreground = _cfg.TopMost ? darkTxt : normalFg;
        }

        private void StyleTab(Button btn, bool active)
        {
            bool isLight = IsLightBase();
            if (isLight)
            {
                btn.Background = active ? Brushes.White : Brushes.Transparent;
                btn.Foreground = active ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : new SolidColorBrush(Color.FromRgb(51, 65, 85));
                btn.Opacity = active ? 1.0 : 0.85;
            }
            else
            {
                btn.Background = active ? new SolidColorBrush(Color.FromArgb(68, 255, 255, 255)) : Brushes.Transparent;
                btn.Foreground = Brushes.White;
                btn.Opacity = active ? 1.0 : 0.80;
            }
        }

        private void StyleAccentChip(Button btn, bool active, Brush accBg, Brush darkTxt, Brush normalBg, Brush normalFg)
        {
            btn.Background = active ? accBg : normalBg;
            btn.Foreground = active ? darkTxt : normalFg;
            btn.BorderBrush = active ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb(42, 255, 255, 255));
        }

        // ============================================================
        // 后台残留猎手：3 秒轻量巡检 + 方案 1/2 入口同步 + 抽屉详单
        // ============================================================
        private static readonly Color[] BgBadgePalette = new Color[]
        {
            Color.FromRgb(2, 132, 199),
            Color.FromRgb(225, 29, 72),
            Color.FromRgb(71, 85, 105),
            Color.FromRgb(124, 58, 237),
            Color.FromRgb(5, 150, 105),
            Color.FromRgb(217, 119, 6)
        };

        private static Color PickBadgeColor(string key)
        {
            if (string.IsNullOrEmpty(key)) return BgBadgePalette[0];
            int h = 0;
            for (int i = 0; i < key.Length; i++) h = (h * 31) + key[i];
            return BgBadgePalette[Math.Abs(h) % BgBadgePalette.Length];
        }

        private HashSet<string> CollectActiveAudioProcNames()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DateTime now = DateTime.UtcNow;
            foreach (var kv in _latestPeakByProc)
            {
                if (kv.Value > 0.0015f) set.Add(kv.Key);
            }
            foreach (var kv in _lastSoundByProc)
            {
                if ((now - kv.Value).TotalSeconds < 8.0) set.Add(kv.Key);
            }
            return set;
        }

        private void OnBgTimerTick(object sender, EventArgs e)
        {
            if (_fullscreenSleeping || _bgBusy) return;
            RunBgScan();
        }

        private void RunBgScan()
        {
            if (_bgBusy) return;
            _bgBusy = true;
            try
            {
                var res = _bgHunter.ScanBackgroundResidues(_cfg, CollectActiveAudioProcNames());
                _lastBgScan = res;
                UpdateBgIndicators();

                if (_drawerOpen && _activeTab == "bg" && Mouse.LeftButton != MouseButtonState.Pressed)
                {
                    RefreshBgDrawerUi();
                }
            }
            catch { }
            finally
            {
                _bgBusy = false;
            }
        }

        private void UpdateBgIndicators()
        {
            int cnt = (_lastBgScan != null && _lastBgScan.Groups != null) ? _lastBgScan.Groups.Count : 0;
            int mb = (_lastBgScan != null) ? _lastBgScan.TotalMemoryMb : 0;
            bool isBar = (_cfg.BgEntryStyle == "bar");

            if (_bgHeaderWrap != null)
            {
                _bgHeaderWrap.Visibility = isBar ? Visibility.Collapsed : Visibility.Visible;
                if (_bgHeaderBadge != null)
                {
                    _bgHeaderBadge.Visibility = (cnt > 0) ? Visibility.Visible : Visibility.Collapsed;
                    if (_bgHeaderBadgeText != null) _bgHeaderBadgeText.Text = (cnt > 99) ? "99" : cnt.ToString();
                }
                if (_bgHeaderBtn != null)
                {
                    _bgHeaderBtn.Opacity = (cnt > 0) ? 1.0 : 0.62;
                    _bgHeaderBtn.ToolTip = (cnt > 0)
                        ? ("发现 " + cnt + " 组后台残留（共 " + mb + " MB）\n左键一键清杀 · 右键打开后台详单")
                        : "当前无后台残留 · 右键打开后台清理页";
                }
            }

            if (_bgDynamicBar != null)
            {
                bool showBar = isBar && cnt > 0;
                bool changed = (_bgDynamicBar.Visibility == Visibility.Visible) != showBar;
                _bgDynamicBar.Visibility = showBar ? Visibility.Visible : Visibility.Collapsed;
                if (showBar)
                {
                    if (_bgDynamicText != null) _bgDynamicText.Text = cnt + " 组后台残留";
                    if (_bgDynamicMbText != null) _bgDynamicMbText.Text = mb + " MB";
                }
                if (changed)
                {
                    var op = Dispatcher.BeginInvoke(new Action(delegate
                    {
                        ClampIntoWorkingArea();
                        UpdateWallpaperGlassViewbox();
                    }), DispatcherPriority.Loaded);
                    if (op == null) return;
                }
            }

            if (_tabBgBtn != null)
            {
                _tabBgBtn.Content = new TextBlock
                {
                    Text = (cnt > 0) ? ("后台·" + cnt) : "后台",
                    FontFamily = UiFont,
                    FontSize = 11.5,
                    FontWeight = FontWeights.Normal
                };
            }
        }

        private void RunManualCleanAll()
        {
            if (_bgBusy) return;
            var scan = _bgHunter.ScanBackgroundResidues(_cfg, CollectActiveAudioProcNames());
            if (scan.Groups.Count == 0)
            {
                _lastBgScan = scan;
                UpdateBgIndicators();
                if (_drawerOpen && _activeTab == "bg") RefreshBgDrawerUi();
                ShowToast("后台已经很干净，没有可清理的残留进程");
                return;
            }

            var kr = _bgHunter.KillAllGroups(scan.Groups);
            _lastBgScan = _bgHunter.ScanBackgroundResidues(_cfg, CollectActiveAudioProcNames());
            UpdateBgIndicators();
            if (_drawerOpen && _activeTab == "bg") RefreshBgDrawerUi();
            RefreshDrawerControls();

            if (kr.KilledGroups > 0)
            {
                string skipNote = (kr.SkippedAdmin > 0) ? ("（跳过 " + kr.SkippedAdmin + " 组提权进程）") : "";
                ShowToast("已清杀 " + kr.KilledGroups + " 组后台（" + kr.KilledProcesses + " 进程，释放 " + kr.FreedMb + " MB）" + skipNote);
            }
            else if (kr.SkippedAdmin > 0)
            {
                ShowToast("剩余 " + kr.SkippedAdmin + " 组为管理员提权服务，已安全跳过");
            }
            else
            {
                ShowToast("未能结束目标进程，可能已自行退出");
            }
        }

        private void AddBgWhitelist(string key, string displayName)
        {
            if (string.IsNullOrEmpty(key)) return;
            if (_cfg.BgWhitelist == null) _cfg.BgWhitelist = new List<string>();
            if (!_cfg.BgWhitelist.Any(x => string.Equals(x, key, StringComparison.OrdinalIgnoreCase)))
            {
                _cfg.BgWhitelist.Add(key);
            }
            ConfigStore.Save(_cfg);
            RunBgScan();
            RefreshBgDrawerUi();
            ShowToast("已永久保护「" + displayName + "」（加入白名单）");
        }

        private void RefreshBgDrawerUi()
        {
            if (_bgListHost == null) return;
            bool isLight = IsLightBase();
            Brush fg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;
            Brush subFg = isLight ? new SolidColorBrush(Color.FromArgb(175, 15, 23, 42)) : new SolidColorBrush(Color.FromArgb(190, 255, 255, 255));
            Brush rowBg = new SolidColorBrush(isLight ? Color.FromArgb(128, 255, 255, 255) : Color.FromArgb(26, 255, 255, 255));
            Brush rowRim = new SolidColorBrush(isLight ? Color.FromArgb(175, 255, 255, 255) : Color.FromArgb(46, 255, 255, 255));

            var groups = (_lastBgScan != null && _lastBgScan.Groups != null) ? _lastBgScan.Groups : new List<BgProcessGroup>();
            if (_bgStatMain != null)
            {
                _bgStatMain.Foreground = fg;
                _bgStatMain.Text = (groups.Count > 0) ? ("发现 " + groups.Count + " 组残留") : "后台很干净";
            }
            if (_bgStatSub != null)
            {
                _bgStatSub.Foreground = subFg;
                _bgStatSub.Text = (groups.Count > 0)
                    ? ("共占 " + _lastBgScan.TotalMemoryMb + " MB · " + _lastBgScan.TotalProcessCount + " 进程")
                    : "仅手动清理 · 绝不自动杀后台";
            }

            _bgListHost.Children.Clear();
            if (groups.Count == 0)
            {
                _bgListHost.Children.Add(new TextBlock
                {
                    Text = "当前没有无窗偷跑的第三方后台进程",
                    FontFamily = UiFont,
                    FontSize = 11,
                    Opacity = 0.72,
                    Foreground = fg,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 10, 0, 10)
                });
            }
            else
            {
                foreach (var grp in groups.Take(12))
                {
                    var cap = grp;
                    var rowBorder = new Border
                    {
                        CornerRadius = new CornerRadius(12),
                        Padding = new Thickness(7, 6, 7, 6),
                        Margin = new Thickness(0, 0, 0, 6),
                        Background = rowBg,
                        BorderBrush = rowRim,
                        BorderThickness = new Thickness(1)
                    };
                    if (!string.IsNullOrEmpty(cap.ExePath))
                    {
                        rowBorder.ToolTip = cap.DisplayName + "\n路径: " + cap.ExePath;
                    }

                    var rowGrid = new Grid();
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    // 24x24 极简矢量首字徽章（零 .ico Bitmap 内存开销）
                    Color bc = PickBadgeColor(cap.Key);
                    var badge = new Border
                    {
                        Width = 24,
                        Height = 24,
                        CornerRadius = new CornerRadius(8),
                        Margin = new Thickness(0, 0, 7, 0),
                        Background = new SolidColorBrush(Color.FromArgb(228, bc.R, bc.G, bc.B)),
                        Child = new TextBlock
                        {
                            Text = cap.BadgeText,
                            Foreground = Brushes.White,
                            FontFamily = UiFontBold,
                            FontSize = 11,
                            FontWeight = FontWeights.Bold,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    };
                    Grid.SetColumn(badge, 0);
                    rowGrid.Children.Add(badge);

                    // 中间名称 + 内存/倒计时状态
                    var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
                    var titleLine = new StackPanel { Orientation = Orientation.Horizontal };
                    titleLine.Children.Add(new TextBlock
                    {
                        Text = cap.DisplayName,
                        Foreground = fg,
                        FontFamily = UiFontBold,
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        MaxWidth = 104,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    if (cap.Pids.Count > 1)
                    {
                        titleLine.Children.Add(new Border
                        {
                            CornerRadius = new CornerRadius(5),
                            Padding = new Thickness(4, 0.5, 4, 0.5),
                            Margin = new Thickness(4, 0, 0, 0),
                            Background = new SolidColorBrush(isLight ? Color.FromArgb(26, 15, 23, 42) : Color.FromArgb(42, 255, 255, 255)),
                            VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock
                            {
                                Text = "×" + cap.Pids.Count,
                                Foreground = fg,
                                FontFamily = MonoFont,
                                FontSize = 8.8
                            }
                        });
                    }
                    infoStack.Children.Add(titleLine);

                    string statusStr;
                    Brush statusBrush = subFg;
                    if (cap.RequiresAdmin)
                    {
                        statusStr = cap.MemoryMb + " MB · 提权";
                    }
                    else if (cap.EverHadWindow)
                    {
                        statusStr = cap.MemoryMb + " MB · 关窗残留";
                        statusBrush = isLight ? new SolidColorBrush(Color.FromRgb(180, 83, 9)) : new SolidColorBrush(Color.FromRgb(253, 230, 138));
                    }
                    else
                    {
                        statusStr = cap.MemoryMb + " MB · 后台缓存";
                    }

                    infoStack.Children.Add(new TextBlock
                    {
                        Text = statusStr,
                        Foreground = statusBrush,
                        FontFamily = UiFont,
                        FontSize = 9.5,
                        Margin = new Thickness(0, 1.5, 0, 0),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    Grid.SetColumn(infoStack, 1);
                    rowGrid.Children.Add(infoStack);

                    // 右侧两颗极简单色矢量按钮（永久白名单 / 手动秒杀）
                    var ops = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                    var btnSafe = MakeBgRowIconButton(
                        IconLibrary.Shield,
                        fg,
                        new SolidColorBrush(isLight ? Color.FromArgb(24, 15, 23, 42) : Color.FromArgb(30, 255, 255, 255)),
                        "加入永久白名单（不再显示、永不清理）");
                    btnSafe.Click += delegate { AddBgWhitelist(cap.Key, cap.DisplayName); };
                    ops.Children.Add(btnSafe);

                    var btnKill = MakeBgRowIconButton(
                        IconLibrary.CloseX,
                        cap.RequiresAdmin ? subFg : (isLight ? new SolidColorBrush(Color.FromRgb(190, 18, 60)) : new SolidColorBrush(Color.FromRgb(255, 228, 230))),
                        cap.RequiresAdmin
                            ? new SolidColorBrush(Color.FromArgb(18, 128, 128, 128))
                            : new SolidColorBrush(Color.FromArgb(isLight ? (byte)36 : (byte)76, 225, 29, 72)),
                        cap.RequiresAdmin ? "该服务为管理员提权进程，普通权限已安全跳过" : ("立刻结束「" + cap.DisplayName + "」全部后台进程"));
                    btnKill.Margin = new Thickness(5, 0, 0, 0);
                    btnKill.Click += delegate
                    {
                        if (cap.RequiresAdmin)
                        {
                            ShowToast("「" + cap.DisplayName + "」为提权服务，当前零 UAC 模式已安全跳过");
                            return;
                        }
                        var kr = _bgHunter.KillGroup(cap);
                        RunBgScan();
                        RefreshBgDrawerUi();
                        RefreshDrawerControls();
                        if (kr.KilledProcesses > 0)
                        {
                            ShowToast("已清杀 " + cap.DisplayName + "（" + kr.KilledProcesses + " 进程，释放 " + kr.FreedMb + " MB）");
                        }
                    };
                    ops.Children.Add(btnKill);

                    Grid.SetColumn(ops, 2);
                    rowGrid.Children.Add(ops);
                    rowBorder.Child = rowGrid;
                    _bgListHost.Children.Add(rowBorder);
                }
            }

            RefreshBgRulesPanel();
        }

        private Button MakeBgRowIconButton(string pathData, Brush iconFill, Brush bg, string tip)
        {
            var btn = MakeRoundedButton(IconLibrary.CreateIcon(pathData, 10.5, iconFill), 7, new Thickness(0));
            btn.Width = 21;
            btn.Height = 21;
            btn.Background = bg;
            btn.BorderBrush = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255));
            btn.BorderThickness = new Thickness(0.8);
            btn.ToolTip = tip;
            return btn;
        }

        private void RefreshBgRulesPanel()
        {
            if (_bgRulesToggleBtn == null || _bgRulesCabin == null) return;
            bool isLight = IsLightBase();
            Brush normalBg = new SolidColorBrush(isLight ? Color.FromArgb(26, 15, 23, 42) : Color.FromArgb(34, 255, 255, 255));
            Brush normalFg = isLight ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : Brushes.White;

            int wCnt = (_cfg.BgWhitelist != null) ? _cfg.BgWhitelist.Count : 0;

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock
            {
                Text = "永久白名单 (" + wCnt + ")",
                FontFamily = UiFont,
                FontSize = 10,
                Opacity = 0.84,
                VerticalAlignment = VerticalAlignment.Center
            });
            var arrow = new TextBlock
            {
                Text = _bgRulesOpen ? "收起 ▴" : "管理 ▾",
                FontFamily = UiFont,
                FontSize = 10,
                Opacity = 0.78,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(arrow, 1);
            row.Children.Add(arrow);
            _bgRulesToggleBtn.Content = row;

            _bgRulesCabin.Visibility = _bgRulesOpen ? Visibility.Visible : Visibility.Collapsed;
            if (!_bgRulesOpen) return;

            _bgWhitelistWrap.Children.Clear();
            if (wCnt == 0)
            {
                _bgWhitelistWrap.Children.Add(new TextBlock { Text = "暂无（系统核心/输入法/发声应用/游戏伴侣已内置保护）", FontFamily = UiFont, FontSize = 9.8, Opacity = 0.62 });
            }
            else
            {
                foreach (string w in _cfg.BgWhitelist.ToList())
                {
                    string capW = w;
                    string disp = BackgroundHunter.GetFriendlyName(capW);
                    var chip = CreatePillChip(disp + " ×", delegate
                    {
                        _cfg.BgWhitelist.RemoveAll(x => string.Equals(x, capW, StringComparison.OrdinalIgnoreCase));
                        ConfigStore.Save(_cfg);
                        RunBgScan();
                        RefreshBgDrawerUi();
                        ShowToast("已移出白名单：" + disp);
                    });
                    chip.Margin = new Thickness(0, 0, 5, 4);
                    chip.Background = normalBg;
                    chip.Foreground = normalFg;
                    _bgWhitelistWrap.Children.Add(chip);
                }
            }
        }

        private void SetBaseTheme(string baseTheme)
        {
            _cfg.BaseTheme = baseTheme;
            _cfg.Skin = baseTheme;
            ConfigStore.Save(_cfg);
            ApplyTheme();
        }

        private void SetAccentMode(string mode)
        {
            _cfg.AccentMode = mode;
            if (mode == "wallpaper")
            {
                ReloadWallpaperAssets();
            }
            ConfigStore.Save(_cfg);
            ApplyTheme();
        }

        private void ReloadWallpaperAssets()
        {
            _lastWallpaperSig = Win11Native.GetWallpaperSignature();
            _wpPalette = Win11Native.ExtractWallpaperPalette();
            _wpBitmap = Win11Native.LoadEnhancedWallpaperBitmap(640);
            if (_wpBackdropBrush != null)
            {
                _wpBackdropBrush.ImageSource = _wpBitmap;
            }
        }

        private void SetDefaultDevice(AudioDeviceInfo dev)
        {
            if (dev == null) return;
            _cfg.DefaultDeviceId = dev.Id;
            if (!string.IsNullOrEmpty(dev.LegacyKey)) _cfg.DefaultMode = dev.LegacyKey;
            ConfigStore.Save(_cfg);
            UpdateTilesVisual();
            RefreshDrawerControls();
            ShowToast("开机默认输出已设为：" + dev.ShortName);
        }

        // ============================================================
        // 定时轮询、逐进程真实音频电平判定与 20 柱声波频谱
        // ============================================================
        private void SetupTimers()
        {
            // 与原版 FxController 100ms STA 定时器一致，驱动内置 AudioPassthru 状态机
            _fxEngineTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _fxEngineTimer.Tick += delegate { _fx.Tick(); };
            _fxEngineTimer.Start();

            // 动态变频频谱引擎：播放中 42ms (~24fps) 丝滑跳动，暂停/静默自动降频至 400ms 零重绘
            _spectrumTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(42) };
            _spectrumTimer.Tick += OnSpectrumTick;
            _spectrumTimer.Start();

            _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
            _syncTimer.Tick += async delegate { await PeriodicSyncAsync(); };
            _syncTimer.Start();

            // 后台残留只读巡检（10 秒轻量扫描一次，绝不自动杀进程，全屏游戏自动休眠）
            _bgTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10000) };
            _bgTimer.Tick += OnBgTimerTick;
            _bgTimer.Start();

            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
            _toastTimer.Tick += delegate
            {
                _toastTimer.Stop();
                _toastBanner.Visibility = Visibility.Collapsed;
            };
        }

        private void SetSpectrumTimerMode(bool slow)
        {
            if (_spectrumTimer == null || _specTimerSlow == slow) return;
            _specTimerSlow = slow;
            _spectrumTimer.Interval = TimeSpan.FromMilliseconds(slow ? 400 : 42);
        }

        private SolidColorBrush GetCachedSpecBrush(Color color)
        {
            if (_cachedSpecBrush != null && _cachedSpecColor == color) return _cachedSpecBrush;
            var b = new SolidColorBrush(color);
            b.Freeze();
            _cachedSpecBrush = b;
            _cachedSpecColor = color;
            return b;
        }

        private void RefreshPerProcessPeaksIfDue(bool force)
        {
            if (_fullscreenSleeping && !force) return;
            DateTime now = DateTime.UtcNow;
            double minGap = _specTimerSlow ? 550.0 : 280.0;
            if (!force && (now - _lastPeakPollUtc).TotalMilliseconds < minGap) return;
            _lastPeakPollUtc = now;

            var map = _audio.GetAllProcessAudioPeaks();
            _latestPeakByProc.Clear();
            foreach (var kv in map)
            {
                _latestPeakByProc[kv.Key] = kv.Value;
                if (kv.Value > 0.0025f)
                {
                    _lastSoundByProc[kv.Key] = now;
                }
            }
        }

        private bool IsProcessActuallyPlaying(string procName, float instantPeak, bool isMuted)
        {
            if (isMuted || string.IsNullOrEmpty(procName)) return false;
            DateTime now = DateTime.UtcNow;
            if (instantPeak > 0.0025f)
            {
                _lastSoundByProc[procName] = now;
                return true;
            }
            float cachedPeak;
            if (_latestPeakByProc.TryGetValue(procName, out cachedPeak) && cachedPeak > 0.0025f)
            {
                _lastSoundByProc[procName] = now;
                return true;
            }
            DateTime lastTick;
            if (_lastSoundByProc.TryGetValue(procName, out lastTick) && (now - lastTick).TotalMilliseconds < 1800.0)
            {
                return true;
            }
            return false;
        }

        private string ResolveProcessKeyForMedia(MediaInfo m)
        {
            if (m == null) return "";
            if (!string.IsNullOrEmpty(m.FallbackProcessName)) return m.FallbackProcessName;
            string s = ((m.SessionId ?? "") + " " + (m.SourceApp ?? "")).ToLowerInvariant();
            if (s.Contains("cloudmusic") || s.Contains("网易云")) return "cloudmusic";
            if (s.Contains("douyin") || s.Contains("抖音")) return "douyin";
            if (s.Contains("qqmusic") || s.Contains("qq音乐")) return "qqmusic";
            if (s.Contains("bilibili") || s.Contains("哔哩")) return "bilibili";
            if (s.Contains("msedge") || s.Contains("edge")) return "msedge";
            if (s.Contains("chrome")) return "chrome";
            if (s.Contains("spotify")) return "spotify";
            if (s.Contains("potplayer")) return "potplayermini64";
            return "";
        }

        private float GetCurrentMediaPeak(MediaInfo cur)
        {
            if (cur == null || cur.IsMuted) return 0f;
            string pKey = ResolveProcessKeyForMedia(cur);
            if (!string.IsNullOrEmpty(pKey))
            {
                float pk;
                if (_latestPeakByProc.TryGetValue(pKey, out pk)) return pk;
                // 若有同名变体进程，做包含匹配兜底
                foreach (var kv in _latestPeakByProc)
                {
                    if (kv.Key.IndexOf(pKey, StringComparison.OrdinalIgnoreCase) >= 0) return kv.Value;
                }
                if (cur.IsFallbackAudio) return 0f;
            }
            return _audio.GetLivePeakLevels()[0];
        }

        private void OnSpectrumTick(object sender, EventArgs e)
        {
            if (Visibility != Visibility.Visible || !_cfg.EnableSpectrum || _mediaBox.Visibility != Visibility.Visible)
            {
                SetSpectrumTimerMode(true);
                return;
            }

            DateTime nowUtc = DateTime.UtcNow;
            if ((nowUtc - _lastFullscreenCheckUtc).TotalMilliseconds >= 1200.0)
            {
                _lastFullscreenCheckUtc = nowUtc;
                _cachedFullscreenState = Win11Native.IsFullscreenGameRunning();
            }
            bool fullScreen = _cachedFullscreenState;
            if (fullScreen && !_wasFullscreenPrev && !_cfg.TopMost)
            {
                Win11Native.SendToDesktopBottom(_hwnd);
            }
            _wasFullscreenPrev = fullScreen;
            _fullscreenSleeping = fullScreen;

            RefreshPerProcessPeaksIfDue(false);

            var curMedia = GetCurrentMedia();

            bool curLivePlaying = false;
            if (!fullScreen && curMedia != null && !curMedia.IsMuted)
            {
                string pKey = ResolveProcessKeyForMedia(curMedia);
                if (curMedia.IsFallbackAudio)
                {
                    curLivePlaying = IsProcessActuallyPlaying(pKey, 0f, curMedia.IsMuted);
                }
                else
                {
                    curLivePlaying = curMedia.IsPlaying;
                }
            }

            string wantTag = fullScreen ? "SLEEP 0%" : ((curMedia != null && curMedia.IsMuted) ? "MUTED" : (curLivePlaying ? "LIVE" : "PAUSED"));
            if (_specTag.Text != wantTag) _specTag.Text = wantTag;

            // 秒级自动跟播：当前展示的源没在响，而列表里另一个源此刻已出声 -> 立刻自动切过去，不用手动翻！
            if (!fullScreen && !_mediaDragging && !_fastAutoSwitchPending && !curLivePlaying && _mediaSessions.Count > 1 && nowUtc > _manualLockExpireUtc)
            {
                for (int si = 0; si < _mediaSessions.Count; si++)
                {
                    if (si == _mediaIndex) continue;
                    var cand = _mediaSessions[si];
                    if (cand.IsMuted) continue;
                    string ck = ResolveProcessKeyForMedia(cand);
                    if (IsProcessActuallyPlaying(ck, 0f, cand.IsMuted))
                    {
                        _fastAutoSwitchPending = true;
                        var opSw = Dispatcher.BeginInvoke(new Action(async delegate
                        {
                            try { await RefreshSmtcAsync(); }
                            finally { _fastAutoSwitchPending = false; }
                        }));
                        if (opSw == null) _fastAutoSwitchPending = false;
                        break;
                    }
                }
            }

            Color acc = GetAccentColor();
            bool isLight = IsLightBase();
            bool isClear = IsClearWhiteAccent();
            Color specColor = (isLight && isClear) ? Color.FromArgb(205, 15, 23, 42) : (isClear ? Color.FromArgb(224, 255, 255, 255) : acc);

            if (fullScreen || !curLivePlaying)
            {
                Color idleColor = isLight ? Color.FromArgb(72, 15, 23, 42) : Color.FromArgb(88, 255, 255, 255);
                var idleBrush = GetCachedSpecBrush(idleColor);
                if (_specIdleSettled && _specBars[0].Fill == idleBrush)
                {
                    SetSpectrumTimerMode(true);
                    return;
                }
                bool allSettled = true;
                for (int i = 0; i < BarCount; i++)
                {
                    double nextH = _barHeights[i] + (2.0 - _barHeights[i]) * 0.45;
                    if (nextH < 2.15) nextH = 2.0;
                    else allSettled = false;
                    if (Math.Abs(_barHeights[i] - nextH) > 0.05 || Math.Abs(_specBars[i].Height - nextH) > 0.05)
                    {
                        _barHeights[i] = nextH;
                        _specBars[i].Height = nextH;
                    }
                    if (_specBars[i].Fill != idleBrush) _specBars[i].Fill = idleBrush;
                }
                _specIdleSettled = allSettled;
                if (allSettled) SetSpectrumTimerMode(true);
                return;
            }

            // 处于播放态：切回满血流畅帧率
            _specIdleSettled = false;
            SetSpectrumTimerMode(false);

            // 结合该进程自身真实电平 + 主总线立体声 L/R 脉动，只跳当前所选源的真声音！
            float srcPeak = GetCurrentMediaPeak(curMedia);
            float[] masterPeaks = null;
            float effectiveOverall = 0f;
            if (srcPeak > 0.002f)
            {
                effectiveOverall = Math.Min(1.0f, srcPeak * 1.15f);
            }
            else if (curMedia != null && !curMedia.IsFallbackAudio)
            {
                masterPeaks = _audio.GetLivePeakLevels();
                effectiveOverall = masterPeaks[0];
            }
            bool hasSound = effectiveOverall > 0.010f;
            if (hasSound) _specPhase += 0.28;

            // 优先使用内置 DfxDsp 的真实 10 段 FFT 频谱，并平滑插值到 20 根液态声波柱
            bool useRealFft = false;
            if (hasSound && _fx.IsNativeReady && _fxPower && _fx.GetSpectrum10(_fxSpec10))
            {
                float maxFft = 0f;
                for (int b = 0; b < 10; b++)
                {
                    if (_fxSpec10[b] < 0f || _fxSpec10[b] > 1f || float.IsNaN(_fxSpec10[b])) _fxSpec10[b] = 0f;
                    if (_fxSpec10[b] > maxFft) maxFft = _fxSpec10[b];
                }
                if (maxFft > 0.002f) useRealFft = true;
            }
            if (hasSound && !useRealFft && masterPeaks == null)
            {
                masterPeaks = _audio.GetLivePeakLevels();
            }

            Color activeColor = hasSound
                ? specColor
                : (isLight ? Color.FromArgb(72, 15, 23, 42) : Color.FromArgb(88, specColor.R, specColor.G, specColor.B));
            var activeBrush = GetCachedSpecBrush(activeColor);
            for (int i = 0; i < BarCount; i++)
            {
                double target = 2.0;
                if (hasSound)
                {
                    if (useRealFft)
                    {
                        double bPos = (double)i * 9.0 / (BarCount - 1);
                        int b0 = (int)Math.Floor(bPos);
                        int b1 = Math.Min(9, b0 + 1);
                        double frac = bPos - b0;
                        double bandVal = _fxSpec10[b0] * (1.0 - frac) + _fxSpec10[b1] * frac;
                        target = Math.Min(16.0, 2.4 + Math.Sqrt(Math.Max(0.0, bandVal)) * 13.6);
                    }
                    else
                    {
                        double normPos = (double)i / (BarCount - 1);
                        double lrRatio = (masterPeaks != null && masterPeaks[0] > 0.01f) ? ((normPos < 0.5 ? masterPeaks[1] : masterPeaks[2]) / masterPeaks[0]) : 1.0;
                        lrRatio = Math.Max(0.65, Math.Min(1.35, lrRatio));
                        double envelope = Math.Sin(normPos * Math.PI) * 0.65 + 0.35;
                        double wave = 0.55 + 0.45 * Math.Abs(Math.Sin(_specPhase + i * 0.52) * Math.Cos(_specPhase * 0.63 + i * 0.28));
                        target = Math.Min(16.0, 2.5 + Math.Sqrt(effectiveOverall) * 14.5 * lrRatio * envelope * wave);
                    }
                }

                double nextH = _barHeights[i] + (target - _barHeights[i]) * 0.40;
                double clampedH = Math.Max(2.0, nextH);
                _barHeights[i] = clampedH;
                if (Math.Abs(_specBars[i].Height - clampedH) > 0.14)
                {
                    _specBars[i].Height = clampedH;
                }
                if (_specBars[i].Fill != activeBrush)
                {
                    _specBars[i].Fill = activeBrush;
                }
            }
        }

        private async Task PeriodicSyncAsync()
        {
            try
            {
                _syncTickCount++;

                if (!_draggingVol)
                {
                    int v = _audio.GetMasterVolumePercent();
                    bool m = _audio.GetMasterMuted();
                    if (v != _masterVol || m != _masterMuted)
                    {
                        _masterVol = v;
                        _masterMuted = m;
                        UpdateVolumeVisual();
                    }
                }

                bool mic = _audio.GetMicMuted();
                if (mic != _micMuted)
                {
                    _micMuted = mic;
                    UpdateMicVisual();
                }

                // 音频链路看门狗：自动检测并自愈 HDMI/DP 音响掉线漂移
                CheckAudioLinkHealth();

                // 壁纸与游戏检测每 2 个周期（4s）查一次，大幅减少注册表与进程快照开销
                if ((_syncTickCount % 2) == 0)
                {
                    string sig = Win11Native.GetWallpaperSignature();
                    if (!string.IsNullOrEmpty(sig) && sig != _lastWallpaperSig)
                    {
                        ReloadWallpaperAssets();
                        if (_cfg.AccentMode == "wallpaper") _cfg.WallpaperSwatchIndex = 0;
                        ApplyTheme();
                        ShowToast("检测到壁纸已更换，已自动更新玻璃底图与主题色");
                    }

                    bool valNow = Win11Native.IsValorantRunning();
                    if (valNow != _valRunning)
                    {
                        _valRunning = valNow;
                        _valBadge.Visibility = valNow ? Visibility.Visible : Visibility.Collapsed;
                        if (_cfg.AutoValorant)
                        {
                            if (valNow)
                            {
                                Logger.Write("检测到 FPS 游戏启动 -> 自动游戏模式联动");
                                TriggerValorantMode(true);
                            }
                            else
                            {
                                var defDev = FindDefaultDevice();
                                if (defDev != null)
                                {
                                    Logger.Write("检测到 FPS 游戏退出 -> 自动恢复默认输出: " + defDev.FriendlyName);
                                    SwitchToDevice(defDev, false, false);
                                }
                                if (_cfg.GameModeCloseCompanionsOnExit && _cfg.GameModeCompanions != null && _cfg.GameModeCompanions.Count > 0)
                                {
                                    BackgroundHunter.CloseCompanions(_cfg.GameModeCompanions);
                                }
                            }
                        }
                    }
                }

                if (Visibility == Visibility.Visible)
                {
                    await RefreshSmtcAsync();
                }

                if (_drawerOpen && _activeTab == "mixer" && Mouse.LeftButton != MouseButtonState.Pressed)
                {
                    RefreshAppMixerUi();
                }
            }
            catch { }
        }

        private async Task RefreshSmtcAsync()
        {
            if (_mediaDragging) return;

            RefreshPerProcessPeaksIfDue(true);

            var merged = new List<MediaInfo>();
            var smtcList = await _smtc.GetAllMediaSessionsAsync();
            if (smtcList != null && smtcList.Count > 0)
            {
                merged.AddRange(smtcList);
            }

            var audioSessions = _audio.GetAppAudioSessions();
            var seenFallbackApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var app in audioSessions)
            {
                if (!IsMediaFallbackCandidate(app)) continue;
                string appKey = (app.ProcessName ?? "").ToLowerInvariant();
                if (!seenFallbackApps.Add(appKey)) continue;

                // 若 SMTC 里已经有该应用，则补充关联进程名以便逐进程频谱采样
                MediaInfo matchedSmtc = FindMatchingSmtcEntry(merged, app);
                if (matchedSmtc != null)
                {
                    matchedSmtc.FallbackProcessName = app.ProcessName;
                    matchedSmtc.FallbackProcessId = app.ProcessId;
                    matchedSmtc.IsMuted = app.IsMuted;
                    continue;
                }

                // 严格按真实进程电平判定（绝不误信假活跃状态）
                bool realPlaying = IsProcessActuallyPlaying(app.ProcessName, app.PeakLevel, app.IsMuted);
                string cleanTitle = CleanMediaWindowTitle(app.WindowTitle, app.DisplayName);

                merged.Add(new MediaInfo
                {
                    SessionId = "audio_app_" + appKey,
                    HasSession = true,
                    IsPlaying = realPlaying,
                    IsMuted = app.IsMuted,
                    Title = cleanTitle,
                    Artist = "",
                    SourceApp = app.DisplayName,
                    IsFallbackAudio = true,
                    FallbackProcessId = app.ProcessId,
                    FallbackProcessName = app.ProcessName
                });
            }

            // 真正正在出声的源永远排第 1 位
            merged.Sort(delegate(MediaInfo a, MediaInfo b)
            {
                if (a.IsPlaying != b.IsPlaying) return a.IsPlaying ? -1 : 1;
                if (a.IsFallbackAudio != b.IsFallbackAudio) return a.IsFallbackAudio ? 1 : -1;
                return string.Compare(a.SessionId, b.SessionId, StringComparison.OrdinalIgnoreCase);
            });

            string logSig = string.Join(",", merged.Select(x => x.SourceApp + (x.IsFallbackAudio ? "(CA)" : "(SMTC)") + (x.IsPlaying ? "[LIVE]" : "[PAUSED]")).ToArray());
            if (logSig != _lastLoggedMediaSig)
            {
                _lastLoggedMediaSig = logSig;
                Logger.Write("顶部多声音源更新 (" + merged.Count + "): " + (string.IsNullOrEmpty(logSig) ? "无活跃源" : logSig));
            }

            if (merged.Count == 0)
            {
                _mediaSessions.Clear();
                _lockedSessionId = null;
                UpdateMiniVisuals();
                if (_mediaBox.Visibility != Visibility.Collapsed)
                {
                    _mediaBox.Visibility = Visibility.Collapsed;
                    var opHide = Dispatcher.BeginInvoke(new Action(UpdateWallpaperGlassViewbox), DispatcherPriority.Loaded);
                    if (opHide == null) return;
                }
                return;
            }

            // 检查是否有源刚刚从「暂停 -> 开始播放」
            string justStartedId = null;
            foreach (var m in merged)
            {
                bool prevPlaying = false;
                _prevPlayingBySession.TryGetValue(m.SessionId, out prevPlaying);
                if (m.IsPlaying && !m.IsMuted && !prevPlaying)
                {
                    justStartedId = m.SessionId;
                }
            }
            _prevPlayingBySession.Clear();
            foreach (var m in merged)
            {
                _prevPlayingBySession[m.SessionId] = (m.IsPlaying && !m.IsMuted);
            }

            _mediaSessions = merged;
            int prevIdx = _mediaIndex;

            int firstPlayingIdx = _mediaSessions.FindIndex(s => s.IsPlaying && !s.IsMuted);
            if (!string.IsNullOrEmpty(justStartedId))
            {
                // 任何源新开播 -> 无条件自动切到当前正在播的源（彻底不用手动翻！）
                int jsIdx = _mediaSessions.FindIndex(s => string.Equals(s.SessionId, justStartedId, StringComparison.OrdinalIgnoreCase));
                _mediaIndex = jsIdx >= 0 ? jsIdx : 0;
                _lockedSessionId = null;
            }
            else if (!string.IsNullOrEmpty(_lockedSessionId))
            {
                int found = _mediaSessions.FindIndex(s => string.Equals(s.SessionId, _lockedSessionId, StringComparison.OrdinalIgnoreCase));
                if (found >= 0)
                {
                    var lockedObj = _mediaSessions[found];
                    // 如果用户手动停在暂停源超过 12s，且此刻有别的源在真播放 -> 自动切回正在播的源
                    if (!lockedObj.IsPlaying && firstPlayingIdx >= 0 && DateTime.UtcNow > _manualLockExpireUtc)
                    {
                        _mediaIndex = firstPlayingIdx;
                        _lockedSessionId = null;
                    }
                    else
                    {
                        _mediaIndex = found;
                    }
                }
                else
                {
                    _lockedSessionId = null;
                    _mediaIndex = firstPlayingIdx >= 0 ? firstPlayingIdx : 0;
                }
            }
            else
            {
                // 默认永远自动显示当前正在播的源（排在首位）
                _mediaIndex = firstPlayingIdx >= 0 ? firstPlayingIdx : 0;
            }

            bool wasHidden = (_mediaBox.Visibility != Visibility.Visible);
            _mediaBox.Visibility = Visibility.Visible;
            RebuildMediaTrackSlides(false);
            if (!wasHidden && prevIdx != _mediaIndex)
            {
                AnimateMediaTrackToCurrent();
            }
            if (wasHidden)
            {
                var op = Dispatcher.BeginInvoke(new Action(delegate
                {
                    ClampIntoWorkingArea();
                    UpdateWallpaperGlassViewbox();
                }), DispatcherPriority.Loaded);
                if (op == null) return;
            }
        }

        private bool IsMediaFallbackCandidate(AppSessionInfo app)
        {
            if (app == null || string.IsNullOrEmpty(app.ProcessName)) return false;
            string p = app.ProcessName.ToLowerInvariant();

            if (p.Contains("fxsound") || p.Contains("audiowidget") || p == "explorer" || p == "shellexperiencehost")
                return false;

            if (p.Contains("cloudmusic") || p.Contains("qqmusic") || p.Contains("douyin") ||
                p.Contains("bilibili") || p.Contains("potplayer") || p.Contains("spotify") ||
                p.Contains("kugou") || p.Contains("kwmusic") || p.Contains("vlc") ||
                p.Contains("foobar") || p.Contains("musicbee") || p.Contains("mpv") ||
                p.Contains("iqiyi") || p.Contains("youku") || p.Contains("qqlive"))
            {
                return true;
            }

            if (p == "msedge" || p == "chrome" || p == "firefox" || p == "brave" || p == "arc")
            {
                return IsProcessActuallyPlaying(app.ProcessName, app.PeakLevel, app.IsMuted);
            }

            if (p.Contains("antigravity") || p.Contains("code") || p.Contains("cursor"))
            {
                return app.PeakLevel > 0.015f && !app.IsMuted;
            }
            return app.PeakLevel > 0.008f && !app.IsMuted;
        }

        private static MediaInfo FindMatchingSmtcEntry(List<MediaInfo> smtcList, AppSessionInfo app)
        {
            string p = (app.ProcessName ?? "").ToLowerInvariant();
            string d = (app.DisplayName ?? "").ToLowerInvariant();
            foreach (var m in smtcList)
            {
                if (m.IsFallbackAudio) continue;
                string sid = (m.SessionId ?? "").ToLowerInvariant();
                string src = (m.SourceApp ?? "").ToLowerInvariant();
                if (!string.IsNullOrEmpty(p) && sid.Contains(p)) return m;
                if (p.Contains("cloudmusic") && (sid.Contains("cloudmusic") || src.Contains("网易云"))) return m;
                if (p.Contains("douyin") && (sid.Contains("douyin") || src.Contains("抖音"))) return m;
                if (p.Contains("qqmusic") && (sid.Contains("qqmusic") || src.Contains("qq音乐"))) return m;
                if (p.Contains("bilibili") && (sid.Contains("bilibili") || src.Contains("哔哩"))) return m;
                if (p == "msedge" && (sid.Contains("msedge") || src.Contains("edge"))) return m;
                if (p == "chrome" && (sid.Contains("chrome") || src.Contains("chrome"))) return m;
                if (!string.IsNullOrEmpty(d) && src == d) return m;
            }
            return null;
        }

        private static string CleanMediaWindowTitle(string winTitle, string fallbackDisplay)
        {
            string t = (winTitle ?? "").Trim();
            if (string.IsNullOrEmpty(t)) return fallbackDisplay;
            string[] suffixes = new string[]
            {
                " - Microsoft\u200B Edge", " - Microsoft Edge", " - Google Chrome",
                "_哔哩哔哩_bilibili", " - 哔哩哔哩", " - 网易云音乐"
            };
            foreach (var suf in suffixes)
            {
                int idx = t.IndexOf(suf, StringComparison.OrdinalIgnoreCase);
                if (idx > 2) t = t.Substring(0, idx).Trim();
            }
            return string.IsNullOrEmpty(t) ? fallbackDisplay : t;
        }

        private void OnCoreAudioChanged()
        {
            var op = Dispatcher.BeginInvoke(new Action(delegate
            {
                var prevIds = new HashSet<string>(_realDevices.Select(d => d.Id), StringComparer.OrdinalIgnoreCase);
                RefreshDeviceMapFast();
                _fx.NotifyDeviceChanged();

                // 1) 若之前因显示器熄屏/拔线被迫临时切走的音响重新上线 -> 延迟 850ms 稳态后自动无缝切回！
                if (!string.IsNullOrEmpty(_autoFallbackFromDeviceId))
                {
                    var returned = FindDeviceById(_autoFallbackFromDeviceId);
                    if (returned != null)
                    {
                        string retId = returned.Id;
                        string retName = returned.ShortName;
                        Logger.Write("原设备重新上线，准备自动回归 -> " + returned.FriendlyName);
                        if (_returnOnlineTimer != null) _returnOnlineTimer.Stop();
                        _returnOnlineTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(850) };
                        _returnOnlineTimer.Tick += delegate
                        {
                            _returnOnlineTimer.Stop();
                            _returnOnlineTimer = null;
                            RefreshDeviceMapFast();
                            var devNow = FindDeviceById(retId);
                            if (devNow != null && string.Equals(_autoFallbackFromDeviceId, retId, StringComparison.OrdinalIgnoreCase))
                            {
                                _autoFallbackFromDeviceId = "";
                                SwitchToDevice(devNow, true, false, true);
                                if (!_isMiniMode) ShowToast(retName + " 已重新连入并自动切回");
                            }
                        };
                        _returnOnlineTimer.Start();
                        UpdateTilesVisual();
                        RefreshDrawerControls();
                        return;
                    }
                }

                foreach (var d in _realDevices)
                {
                    if (!prevIds.Contains(d.Id))
                    {
                        if (!_isMiniMode) ShowToast("新音频设备已连入：" + d.ShortName);
                        break;
                    }
                }

                // 2) 若当前正在用的设备突然离线 -> 记下原设备以便回归，并临时切到备用设备
                if (!string.IsNullOrEmpty(_activeDeviceId) && FindDeviceById(_activeDeviceId) == null)
                {
                    string lostId = _activeDeviceId;
                    var fallback = FindDefaultDevice();
                    if (fallback == null && _realDevices.Count > 0) fallback = _realDevices[0];
                    if (fallback != null)
                    {
                        if (string.IsNullOrEmpty(_autoFallbackFromDeviceId))
                        {
                            _autoFallbackFromDeviceId = lostId;
                        }
                        if (!_isMiniMode) ShowToast("当前设备暂时断开，先切至 " + fallback.ShortName);
                        SwitchToDevice(fallback, true, false, true);
                    }
                }
                else if (!string.IsNullOrEmpty(_activeDeviceId))
                {
                    // 3) 即使设备仍在列表中（如 HDMI 热重握），也顺手检查一次引擎是否脱节
                    CheckAudioLinkHealth();
                }

                UpdateTilesVisual();
                RefreshDrawerControls();
            }));
            if (op == null) return;
        }

        private void RefreshDeviceMapFast()
        {
            _realDevices = _audio.ListRealRenderDevices();
            var presetNames = _fx.GetPresetNames();
            if (presetNames.Count > 0) _fxPresets = presetNames;
        }

        private async void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            _masterVol = _audio.GetMasterVolumePercent();
            _masterMuted = _audio.GetMasterMuted();
            _micMuted = _audio.GetMicMuted();

            // 启动内置原生调音引擎 FxEngine.dll（无虚拟声卡的新电脑自动降级为纯净直通模式）
            bool nativeOk = _fx.Initialize();
            _fxPower = nativeOk;
            _fxPresets = _fx.GetPresetNames();

            RefreshDeviceMapFast();
            ApplyTheme();

            if (!TryApplyBootDefault())
            {
                Logger.Write("开机默认输出尚未枚举就绪，启动 5 轮重试");
                _bootTries = 0;
                _bootTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                _bootTimer.Tick += delegate
                {
                    _bootTries++;
                    _fx.NotifyDeviceChanged();
                    if (TryApplyBootDefault())
                    {
                        _bootTimer.Stop();
                        return;
                    }
                    if (_bootTries >= 5)
                    {
                        _bootTimer.Stop();
                        if (_realDevices.Count > 0)
                        {
                            Logger.Write("默认设备重试 5 次仍未在线，安全降级到首个在线设备: " + _realDevices[0].FriendlyName);
                            SwitchToDevice(_realDevices[0], true, false);
                        }
                    }
                };
                _bootTimer.Start();
            }

            await RefreshSmtcAsync();
            ClampIntoWorkingArea();
            UpdateWallpaperGlassViewbox();

            // 启动完成 6 秒后（待首轮后台巡检与壁纸解码落稳）做一次轻量内存整理
            var trimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(6000) };
            trimTimer.Tick += delegate
            {
                trimTimer.Stop();
                Win11Native.TrimWorkingSet();
            };
            trimTimer.Start();
        }

        private bool TryApplyBootDefault()
        {
            RefreshDeviceMapFast();
            var def = FindDefaultDevice();
            if (def != null)
            {
                // 首次迁移旧配置：把 DefaultDeviceId 固化下来
                if (string.IsNullOrEmpty(_cfg.DefaultDeviceId))
                {
                    _cfg.DefaultDeviceId = def.Id;
                    ConfigStore.Save(_cfg);
                }
                Logger.Write("启动应用默认输出 -> " + def.ShortName + "（" + def.FriendlyName + "）");
                SwitchToDevice(def, true, false);
                return true;
            }
            return false;
        }

        private void ShowToast(string msg)
        {
            _toastText.Text = msg;
            _toastBanner.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        // ============================================================
        // 位置记忆、边缘吸附与系统托盘
        // ============================================================
        private void ApplyPosition()
        {
            var wa = SystemParameters.WorkArea;
            if (_cfg.HasPosition)
            {
                Left = _cfg.X;
                Top = _cfg.Y;
            }
            else
            {
                Left = wa.Right - CardWidth - ShadowPad - 10;
                Top = wa.Top + (wa.Height - 400) / 2.0;
            }
            ClampIntoWorkingArea();
        }

        private void DockToRightCenter()
        {
            var wa = SystemParameters.WorkArea;
            double curW = _isMiniMode ? MiniWidth : CardWidth;
            double visH = _rootBorder.ActualHeight > 30 ? _rootBorder.ActualHeight : (_isMiniMode ? 44 : 360);
            Left = wa.Right - curW - ShadowPad - 10;
            Top = Math.Max(wa.Top - ShadowPad + 10, wa.Top + (wa.Height - visH) / 2.0 - ShadowPad);
            _cfg.HasPosition = true;
            _cfg.X = Left;
            _cfg.Y = Top;
            ConfigStore.Save(_cfg);
            UpdateWallpaperGlassViewbox();
            ShowToast("已贴回屏幕右侧居中");
        }

        private void OnWindowLocationChanged(object sender, EventArgs e)
        {
            UpdateWallpaperGlassViewbox();
            if (_snapping || !IsLoaded) return;
            if (_snapTimer == null)
            {
                _snapTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
                _snapTimer.Tick += delegate
                {
                    _snapTimer.Stop();
                    SnapToEdge();
                };
            }
            _snapTimer.Stop();
            _snapTimer.Start();
        }

        private void SnapToEdge()
        {
            if (_snapping) return;
            _snapping = true;
            try
            {
                var wa = SystemParameters.WorkArea;
                double visW = _rootBorder.ActualWidth > 50 ? _rootBorder.ActualWidth : (_isMiniMode ? MiniWidth : CardWidth);
                double visH = _rootBorder.ActualHeight > 30 ? _rootBorder.ActualHeight : (_isMiniMode ? 44 : 360);

                double vx = Left + ShadowPad;
                double vy = Top + ShadowPad;
                const double thresh = 24;

                if (Math.Abs(vx - wa.Left) <= thresh) vx = wa.Left + 8;
                else if (Math.Abs((vx + visW) - wa.Right) <= thresh) vx = wa.Right - visW - 8;

                if (Math.Abs(vy - wa.Top) <= thresh) vy = wa.Top + 8;
                else if (Math.Abs((vy + visH) - wa.Bottom) <= thresh) vy = wa.Bottom - visH - 8;

                vx = Math.Max(wa.Left + 4, Math.Min(wa.Right - visW - 4, vx));
                vy = Math.Max(wa.Top + 4, Math.Min(wa.Bottom - visH - 4, vy));

                Left = vx - ShadowPad;
                Top = vy - ShadowPad;
                _cfg.HasPosition = true;
                _cfg.X = Left;
                _cfg.Y = Top;
                ConfigStore.Save(_cfg);
                UpdateWallpaperGlassViewbox();
            }
            finally
            {
                _snapping = false;
            }
        }

        private void ClampIntoWorkingArea()
        {
            var wa = SystemParameters.WorkArea;
            double visW = _rootBorder.ActualWidth > 50 ? _rootBorder.ActualWidth : (_isMiniMode ? MiniWidth : CardWidth);
            double visH = _rootBorder.ActualHeight > 30 ? _rootBorder.ActualHeight : (_isMiniMode ? 44 : 360);
            double vx = Left + ShadowPad;
            double vy = Top + ShadowPad;

            if (vx + visW > wa.Right - 4) vx = wa.Right - visW - 8;
            if (vx < wa.Left + 4) vx = wa.Left + 4;
            if (vy + visH > wa.Bottom - 6) vy = Math.Max(wa.Top + 6, wa.Bottom - visH - 8);
            if (vy < wa.Top + 4) vy = wa.Top + 4;

            Left = vx - ShadowPad;
            Top = vy - ShadowPad;
        }

        private void SetupTrayIcon()
        {
            _trayIcon = new WinForms.NotifyIcon();
            _trayIcon.Text = "AudioWidget Pro v3.3 · 通用液态玻璃音频中控";
            _trayIcon.Icon = CreateTrayGlyphIcon();
            _trayIcon.Visible = true;

            var menu = new WinForms.ContextMenuStrip();
            menu.Opening += delegate
            {
                menu.Items.Clear();
                menu.Items.Add("显示 / 刷新桌面位置", null, delegate
                {
                    Dispatcher.Invoke(new Action(delegate
                    {
                        Show();
                        if (_cfg.TopMost) Activate();
                        else Win11Native.SendToDesktopBottom(_hwnd);
                    }));
                });
                menu.Items.Add(_isMiniMode ? "展开完整音频卡片" : "折叠为袖珍悬浮岛", null, delegate
                {
                    Dispatcher.Invoke(new Action(delegate { SetMiniMode(!_isMiniMode, true); }));
                });
                menu.Items.Add("-");
                foreach (var d in _realDevices)
                {
                    var captured = d;
                    bool isCur = string.Equals(captured.Id, _activeDeviceId, StringComparison.OrdinalIgnoreCase);
                    menu.Items.Add((isCur ? "✓ " : "   ") + captured.ShortName + "  (" + captured.FriendlyName + ")", null, delegate
                    {
                        Dispatcher.Invoke(new Action(delegate { SwitchToDevice(captured, false, false); }));
                    });
                }
                menu.Items.Add("一键游戏模式（耳机 + " + GetEffectiveGamePreset() + "）", null, delegate { Dispatcher.Invoke(new Action(delegate { TriggerValorantMode(false); })); });
                menu.Items.Add("-");
                menu.Items.Add("重新提取壁纸底图与主题色", null, delegate
                {
                    Dispatcher.Invoke(new Action(delegate
                    {
                        ReloadWallpaperAssets();
                        ApplyTheme();
                        ShowToast("已重新加载壁纸玻璃底图与主题色");
                    }));
                });
                menu.Items.Add("刷新音频设备与预设", null, delegate
                {
                    Dispatcher.Invoke(new Action(delegate
                    {
                        _fx.ScanPresets();
                        _fx.NotifyDeviceChanged();
                        RefreshDeviceMapFast();
                        RefreshPresetChips();
                        UpdateTilesVisual();
                        ShowToast("已刷新音频设备与预设");
                    }));
                });
                menu.Items.Add("贴回屏幕右侧", null, delegate { Dispatcher.Invoke(new Action(DockToRightCenter)); });
                menu.Items.Add("打开运行日志", null, delegate
                {
                    try { if (File.Exists(AppPaths.LogFile)) Process.Start("notepad.exe", AppPaths.LogFile); } catch { }
                });
                menu.Items.Add("-");
                menu.Items.Add("退出 AudioWidget Pro", null, delegate
                {
                    _reallyExiting = true;
                    Dispatcher.Invoke(new Action(Close));
                });
            };

            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.DoubleClick += delegate
            {
                Dispatcher.Invoke(new Action(delegate
                {
                    Show();
                    if (_cfg.TopMost) Activate();
                    else Win11Native.SendToDesktopBottom(_hwnd);
                }));
            };
        }

        private Drawing.Icon CreateTrayGlyphIcon()
        {
            using (var bmp = new Drawing.Bitmap(32, 32))
            using (var g = Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Drawing.Color.Transparent);
                Color acc = GetAccentColor();
                using (var bg = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, acc.R, acc.G, acc.B)))
                    g.FillEllipse(bg, 2, 2, 28, 28);
                using (var pen = new Drawing.Pen(Drawing.Color.FromArgb(255, 15, 23, 42), 2.8f))
                {
                    pen.StartCap = Drawing.Drawing2D.LineCap.Round;
                    pen.EndCap = Drawing.Drawing2D.LineCap.Round;
                    g.DrawLine(pen, 10, 14, 10, 20);
                    g.DrawLine(pen, 16, 9, 16, 23);
                    g.DrawLine(pen, 22, 13, 22, 20);
                }
                IntPtr hIcon = bmp.GetHicon();
                return Drawing.Icon.FromHandle(hIcon);
            }
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_reallyExiting) { }
            try { _spectrumTimer.Stop(); } catch { }
            try { _fxEngineTimer.Stop(); } catch { }
            try { _syncTimer.Stop(); } catch { }
            try { if (_bgTimer != null) _bgTimer.Stop(); } catch { }
            try { if (_bootTimer != null) _bootTimer.Stop(); } catch { }
            try { if (_wakeHealTimer != null) _wakeHealTimer.Stop(); } catch { }
            try { if (_returnOnlineTimer != null) _returnOnlineTimer.Stop(); } catch { }
            try { if (_powerBounceTimer != null) _powerBounceTimer.Stop(); } catch { }
            try { if (_postSwitchTimer != null) _postSwitchTimer.Stop(); } catch { }
            try { Microsoft.Win32.SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged; } catch { }
            try { Microsoft.Win32.SystemEvents.SessionSwitch -= OnSystemSessionSwitch; } catch { }
            try { Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnSystemDisplaySettingsChanged; } catch { }
            try { if (_hwndSource != null) _hwndSource.RemoveHook(WndProc); } catch { }
            try { _fx.Shutdown(); } catch { }
            try { _audio.Dispose(); } catch { }
            try
            {
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                }
            }
            catch { }
            Logger.Write("===== AudioWidget Pro v3.3.0 退出 PID=" + Process.GetCurrentProcess().Id + " =====");
        }
    }
}
