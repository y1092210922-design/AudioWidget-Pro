using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AudioWidgetPro
{
    public class AppCategoryVisual
    {
        public string GeometryData;
        public Color IconColor;
        public Color BgColor;
    }

    /// <summary>
    /// Apple SF Symbols 风格圆润实心矢量图标库（纯 WPF Path，任意 DPI 像素级锐利）
    /// </summary>
    public static class IconLibrary
    {
        // 饱满头戴耳机
        public const string Headphones =
            "M12 3a9 9 0 0 0-9 9v5.2A3.8 3.8 0 0 0 6.8 21h.7A2.5 2.5 0 0 0 10 18.5v-4A2.5 2.5 0 0 0 7.5 12H5.2A6.8 6.8 0 0 1 12 5.2 6.8 6.8 0 0 1 18.8 12h-2.3A2.5 2.5 0 0 0 14 14.5v4a2.5 2.5 0 0 0 2.5 2.5h.7a3.8 3.8 0 0 0 3.8-3.8V12a9 9 0 0 0-9-9Z";

        // 桌面 Hi-Fi 音箱（带高音头 + 低音振膜环）
        public const string HiFiSpeaker =
            "M6.5 2.5h11A2.5 2.5 0 0 1 20 5v14a2.5 2.5 0 0 1-2.5 2.5h-11A2.5 2.5 0 0 1 4 19V5a2.5 2.5 0 0 1 2.5-2.5Zm5.5 3a1.75 1.75 0 1 0 0 3.5 1.75 1.75 0 0 0 0-3.5Zm0 5.5a4 4 0 1 0 0 8 4 4 0 0 0 0-8Zm0 2.2a1.8 1.8 0 1 1 0 3.6 1.8 1.8 0 0 1 0-3.6Z";

        // MacBook 圆润笔记本
        public const string Laptop =
            "M5 4.5A2.5 2.5 0 0 0 2.5 7v9A2.5 2.5 0 0 0 5 18.5h14a2.5 2.5 0 0 0 2.5-2.5V7A2.5 2.5 0 0 0 19 4.5H5Zm-3.5 15.2c0-.45.36-.8.8-.8h19.4a.8.8 0 0 1 0 1.6H2.3a.8.8 0 0 1-.8-.8Z";

        // 精致蓝牙
        public const string Bluetooth =
            "M12.7 2.2a1 1 0 0 0-1.7.7v6.65L7.4 6.45a1 1 0 1 0-1.3 1.52L10.35 12 6.1 16.03a1 1 0 1 0 1.3 1.52L11 14.45v6.65a1 1 0 0 0 1.7.7l5.2-4.8a1 1 0 0 0 0-1.46L14.2 12l3.7-3.54a1 1 0 0 0 0-1.46L12.7 2.2ZM13 5.2l2.6 2.4L13 10.1V5.2Zm0 8.7 2.6 2.5-2.6 2.4v-4.9Z";

        // 三芒星 Sparkles（FxSound）
        public const string Sparkles =
            "M10.5 2.5c.45 3.9 1.6 5.05 5.5 5.5-3.9.45-5.05 1.6-5.5 5.5-.45-3.9-1.6-5.05-5.5-5.5 3.9-.45 5.05-1.6 5.5-5.5Zm7 9.5c.28 2.4 1 3.12 3.5 3.5-2.5.38-3.22 1.1-3.5 3.5-.28-2.4-1-3.12-3.5-3.5 2.5-.38 3.22-1.1 3.5-3.5Z";

        // 饱满实心声波喇叭
        public const string SpeakerWave =
            "M11.6 4.4c.54-.45 1.4-.07 1.4.64v13.92c0 .71-.86 1.09-1.4.64L7.1 15.8H4.5A2.5 2.5 0 0 1 2 13.3v-2.6a2.5 2.5 0 0 1 2.5-2.5h2.6l4.5-3.8Zm4.65 3.45a1 1 0 0 1 1.41.05 6.2 6.2 0 0 1 0 8.2 1 1 0 1 1-1.46-1.36 4.2 4.2 0 0 0 0-5.48 1 1 0 0 1 .05-1.41Zm2.8-2.6a1 1 0 0 1 1.42.06 9.8 9.8 0 0 1 0 13.38 1 1 0 1 1-1.48-1.35 7.8 7.8 0 0 0 0-10.68 1 1 0 0 1 .06-1.41Z";

        // 实心静音喇叭
        public const string SpeakerMute =
            "M11.6 4.4c.54-.45 1.4-.07 1.4.64v13.92c0 .71-.86 1.09-1.4.64L7.1 15.8H4.5A2.5 2.5 0 0 1 2 13.3v-2.6a2.5 2.5 0 0 1 2.5-2.5h2.6l4.5-3.8Zm4.2 5.4a1 1 0 0 1 1.4 0L19 11.6l1.8-1.8a1 1 0 1 1 1.4 1.4L20.4 13l1.8 1.8a1 1 0 1 1-1.4 1.4L19 14.4l-1.8 1.8a1 1 0 1 1-1.4-1.4l1.8-1.8-1.8-1.8a1 1 0 0 1 0-1.4Z";

        // 电容麦克风（开）
        public const string Mic =
            "M12 2a3.5 3.5 0 0 0-3.5 3.5v6a3.5 3.5 0 1 0 7 0v-6A3.5 3.5 0 0 0 12 2Zm-6.5 9.2a1 1 0 1 0-2 0 8.5 8.5 0 0 0 7.5 8.44V22a1 1 0 1 0 2 0v-2.36a8.5 8.5 0 0 0 7.5-8.44 1 1 0 1 0-2 0 6.5 6.5 0 0 1-13 0Z";

        // 电容麦克风（闭麦红斜杠）
        public const string MicOff =
            "M12 2a3.5 3.5 0 0 0-3.5 3.5v3.2l6.98 6.98c.01-.06.02-.12.02-.18v-10A3.5 3.5 0 0 0 12 2ZM3.7 3.7a1 1 0 0 0 0 1.4l4.8 4.8v1.6a3.5 3.5 0 0 0 5.36 2.96l1.45 1.45A6.5 6.5 0 0 1 5.5 11.2a1 1 0 1 0-2 0 8.5 8.5 0 0 0 7.5 8.44V22a1 1 0 1 0 2 0v-2.36c1.4-.17 2.7-.68 3.8-1.45l2.1 2.1a1 1 0 0 0 1.4-1.42L5.1 3.7a1 1 0 0 0-1.4 0Z";

        // 进瓦实心闪电
        public const string Bolt =
            "M13.6 2.2a.9.9 0 0 0-1.55-.42L4.3 12.1a.9.9 0 0 0 .72 1.44h5.35l-1.35 8.26a.9.9 0 0 0 1.58.72l8.9-10.7a.9.9 0 0 0-.69-1.47h-5.3L13.6 2.2Z";

        // 盾牌（白名单保护）
        public const string Shield =
            "M12 2.2a1 1 0 0 1 .42.09l7 3.1A1 1 0 0 1 20 6.3v5.1c0 5.05-3.2 8.75-7.62 10.48a1 1 0 0 1-.76 0C7.2 20.15 4 16.45 4 11.4V6.3a1 1 0 0 1 .58-.91l7-3.1A1 1 0 0 1 12 2.2Zm0 2.1L6 6.96v4.44c0 3.98 2.4 6.93 6 8.46 3.6-1.53 6-4.48 6-8.46V6.96L12 4.3Z";

        // 圆润关闭叉号
        public const string CloseX =
            "M6.7 5.3a1 1 0 0 0-1.4 1.4L10.6 12l-5.3 5.3a1 1 0 1 0 1.4 1.4L12 13.4l5.3 5.3a1 1 0 0 0 1.4-1.4L13.4 12l5.3-5.3a1 1 0 0 0-1.4-1.4L12 10.6 6.7 5.3Z";

        // 圆润加号
        public const string Plus =
            "M12 4.5a1.1 1.1 0 0 1 1.1 1.1v5.3h5.3a1.1 1.1 0 1 1 0 2.2h-5.3v5.3a1.1 1.1 0 1 1-2.2 0v-5.3H5.6a1.1 1.1 0 1 1 0-2.2h5.3V5.6A1.1 1.1 0 0 1 12 4.5Z";

        // 圆角实心播放
        public const string Play =
            "M7.5 4.8c0-1.15 1.28-1.84 2.24-1.2l9.6 6.4c.85.57.85 1.83 0 2.4l-9.6 6.4c-.96.64-2.24-.05-2.24-1.2V4.8Z";

        // 双胶囊实心暂停
        public const string Pause =
            "M6 5a2 2 0 0 1 2-2h1a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2V5Zm7 0a2 2 0 0 1 2-2h1a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2V5Z";

        // 圆角实心下一曲
        public const string Next =
            "M5.5 6.9c0-1.15 1.28-1.84 2.24-1.2l7.6 5.1c.85.57.85 1.83 0 2.4l-7.6 5.1c-.96.64-2.24-.05-2.24-1.2V6.9ZM17.5 6.3a1.25 1.25 0 0 1 2.5 0v11.4a1.25 1.25 0 0 1-2.5 0V6.3Z";

        // 圆润上/下折角
        public const string ChevronDown =
            "M5.3 8.3a1.2 1.2 0 0 1 1.7 0L12 13.3l5-5a1.2 1.2 0 0 1 1.7 1.7l-5.85 5.85a1.2 1.2 0 0 1-1.7 0L5.3 10a1.2 1.2 0 0 1 0-1.7Z";

        public const string ChevronUp =
            "M5.3 15.7a1.2 1.2 0 0 0 1.7 0L12 10.7l5 5a1.2 1.2 0 0 0 1.7-1.7l-5.85-5.85a1.2 1.2 0 0 0-1.7 0L5.3 14a1.2 1.2 0 0 0 0 1.7Z";

        // --- 分应用 6 类精致实心矢量图标 ---
        public const string CatGame =
            "M6.8 6.5h10.4a4.8 4.8 0 0 1 4.72 5.65l-.72 4A3.2 3.2 0 0 1 18.05 19c-1.1 0-2.06-.62-2.55-1.56l-.65-1.24h-5.7l-.65 1.24A2.86 2.86 0 0 1 5.95 19a3.2 3.2 0 0 1-3.15-2.85l-.72-4A4.8 4.8 0 0 1 6.8 6.5Zm.95 2.75a.85.85 0 0 0-.85.85v1.05H5.85a.85.85 0 1 0 0 1.7H6.9v1.05a.85.85 0 1 0 1.7 0v-1.05h1.05a.85.85 0 1 0 0-1.7H8.6V10.1a.85.85 0 0 0-.85-.85Zm8.9.75a1.1 1.1 0 1 0 0 2.2 1.1 1.1 0 0 0 0-2.2Zm-2.1 2a1.1 1.1 0 1 0 0 2.2 1.1 1.1 0 0 0 0-2.2Z";

        public const string CatMusic =
            "M9 17.5a3 3 0 1 1-2-2.83V6.8a1.5 1.5 0 0 1 1.14-1.46l10-2.5A1.5 1.5 0 0 1 20 4.3v10.2a3 3 0 1 1-2-2.83V6.95l-9 2.25v8.3Z";

        public const string CatVideo =
            "M4.5 4.5h15A2.5 2.5 0 0 1 22 7v10a2.5 2.5 0 0 1-2.5 2.5h-15A2.5 2.5 0 0 1 2 17V7a2.5 2.5 0 0 1 2.5-2.5Zm5.6 4.15c0-.76.84-1.22 1.48-.82l5.2 3.35c.58.38.58 1.26 0 1.64l-5.2 3.35c-.64.4-1.48-.06-1.48-.82V8.65Z";

        public const string CatWeb =
            "M12 2.2A9.8 9.8 0 1 0 21.8 12 9.8 9.8 0 0 0 12 2.2Zm6.9 8.8h-3.1a14.4 14.4 0 0 0-1.4-5.2 7.85 7.85 0 0 1 4.5 5.2ZM12 4.3c.96 1.35 1.64 3.83 1.8 6.7h-3.6c.16-2.87.84-5.35 1.8-6.7ZM4.4 13h3.1c.15 2 .62 3.85 1.4 5.2a7.85 7.85 0 0 1-4.5-5.2Zm3.1-2H4.4a7.85 7.85 0 0 1 4.5-5.2A14.4 14.4 0 0 0 7.5 11Zm4.5 8.7c-.96-1.35-1.64-3.83-1.8-6.7h3.6c-.16 2.87-.84 5.35-1.8 6.7Zm2.4-1.5c.78-1.35 1.25-3.2 1.4-5.2h3.1a7.85 7.85 0 0 1-4.5 5.2Z";

        public const string CatChat =
            "M4.5 4h15A2.5 2.5 0 0 1 22 6.5v9A2.5 2.5 0 0 1 19.5 18H9.2l-4.5 3.2A.9.9 0 0 1 3.3 20.5V18h-.8A2.5 2.5 0 0 1 2 15.5v-9A2.5 2.5 0 0 1 4.5 4Zm3.5 5.5a1.25 1.25 0 1 0 0 2.5 1.25 1.25 0 0 0 0-2.5Zm4 0a1.25 1.25 0 1 0 0 2.5 1.25 1.25 0 0 0 0-2.5Zm4 0a1.25 1.25 0 1 0 0 2.5 1.25 1.25 0 0 0 0-2.5Z";

        public const string CatTool =
            "M8.7 6.3a1 1 0 0 1 0 1.4L4.42 12l4.3 4.3a1 1 0 0 1-1.42 1.4l-5-5a1 1 0 0 1 0-1.4l5-5a1 1 0 0 1 1.4 0Zm6.6 0a1 1 0 0 1 1.4 0l5 5a1 1 0 0 1 0 1.4l-5 5a1 1 0 0 1-1.4-1.4l4.29-4.3-4.3-4.3a1 1 0 0 1 0-1.4Z";

        public static FrameworkElement CreateIcon(string pathData, double size, Brush fill)
        {
            var path = new Path
            {
                Data = Geometry.Parse(pathData),
                Fill = fill,
                Stretch = Stretch.Uniform,
                SnapsToDevicePixels = false
            };
            var canvas = new Viewbox
            {
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                Child = path
            };
            return canvas;
        }

        public static void SetPathIcon(Path target, string pathData, Brush fill)
        {
            if (target == null) return;
            target.Data = Geometry.Parse(pathData);
            if (fill != null) target.Fill = fill;
        }

        public static Path CreateRawPath(string pathData, double size, Brush fill)
        {
            return new Path
            {
                Data = Geometry.Parse(pathData),
                Fill = fill,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                SnapsToDevicePixels = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static AppCategoryVisual ClassifyApp(string procName, string displayName)
        {
            string p = ((procName ?? "") + " " + (displayName ?? "")).ToLowerInvariant();
            if (p.Contains("valorant") || p.Contains("无畏契约") || p.Contains("steam") ||
                p.Contains("cs2") || p.Contains("genshin") || p.Contains("league") ||
                p.Contains("minecraft") || p.Contains("riot") || p.Contains("game"))
            {
                return new AppCategoryVisual
                {
                    GeometryData = CatGame,
                    IconColor = Color.FromRgb(251, 113, 133),
                    BgColor = Color.FromArgb(56, 244, 63, 94)
                };
            }
            if (p.Contains("cloudmusic") || p.Contains("网易云") || p.Contains("qqmusic") ||
                p.Contains("spotify") || p.Contains("kugou") || p.Contains("kuwo") || p.Contains("音乐"))
            {
                return new AppCategoryVisual
                {
                    GeometryData = CatMusic,
                    IconColor = Color.FromRgb(244, 114, 182),
                    BgColor = Color.FromArgb(56, 236, 72, 153)
                };
            }
            if (p.Contains("douyin") || p.Contains("抖音") || p.Contains("bilibili") || p.Contains("b站") ||
                p.Contains("哔哩哔哩") || p.Contains("potplayer") || p.Contains("vlc") || p.Contains("mpv"))
            {
                return new AppCategoryVisual
                {
                    GeometryData = CatVideo,
                    IconColor = Color.FromRgb(56, 189, 248),
                    BgColor = Color.FromArgb(56, 14, 165, 233)
                };
            }
            if (p.Contains("msedge") || p.Contains("chrome") || p.Contains("firefox") ||
                p.Contains("brave") || p.Contains("tabbit") || p.Contains("浏览器"))
            {
                return new AppCategoryVisual
                {
                    GeometryData = CatWeb,
                    IconColor = Color.FromRgb(45, 212, 191),
                    BgColor = Color.FromArgb(56, 20, 184, 166)
                };
            }
            if (p.Contains("wechat") || p.Contains("weixin") || p.Contains("微信") ||
                p.Contains("qq") || p.Contains("kook") || p.Contains("discord") ||
                p.Contains("feishu") || p.Contains("teams"))
            {
                return new AppCategoryVisual
                {
                    GeometryData = CatChat,
                    IconColor = Color.FromRgb(74, 222, 128),
                    BgColor = Color.FromArgb(56, 34, 197, 94)
                };
            }
            return new AppCategoryVisual
            {
                GeometryData = CatTool,
                IconColor = Color.FromRgb(167, 139, 250),
                BgColor = Color.FromArgb(56, 139, 92, 246)
            };
        }
    }
}
