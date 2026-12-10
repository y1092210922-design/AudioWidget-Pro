using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace AudioWidgetPro
{
    public class FxPresetEntry
    {
        public string Name;
        public string FilePath;
        public bool IsUserPreset;
    }

    /// <summary>
    /// AudioWidget Pro v3.0 原生内置调音引擎桥接层
    /// 直接内存 P/Invoke 调用官方开源 DfxDsp + AudioPassthru 编译而成的 FxEngine.dll，
    /// 彻底取代 FxSound.exe 进程与命令行弹窗，零子进程、毫秒级切换、100% 保留原厂听感与 .fac 预设。
    /// </summary>
    public class FxSoundBridge
    {
        private const string EngineDll = "FxEngine.dll";

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern int FxEngine_Init();

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern void FxEngine_Shutdown();

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern int FxEngine_IsInitialized();

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern int FxEngine_IsDfxDriverPresent();

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern int FxEngine_Tick();

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern void FxEngine_CheckDeviceChanges();

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern void FxEngine_SetPower(int on);

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern int FxEngine_IsPowerOn();

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private static extern int FxEngine_LoadPreset(string fullPath);

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private static extern int FxEngine_SavePreset(string presetName, string dirPath);

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private static extern int FxEngine_GetPresetName(string fullPath, StringBuilder outName, int maxChars);

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern float FxEngine_GetEffect(int effectIndex);

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern void FxEngine_SetEffect(int effectIndex, float value0To10);

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern int FxEngine_GetEqBandCount();

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern float FxEngine_GetEqFreq(int band);

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern float FxEngine_GetEqGain(int band);

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern void FxEngine_SetEqGain(int band, float db);

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private static extern int FxEngine_SetOutputById(string deviceId);

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private static extern int FxEngine_SetOutputByName(string friendlyName);

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private static extern int FxEngine_GetSelectedOutputName(StringBuilder outName, int maxChars);

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private static extern int FxEngine_GetSelectedOutputId(StringBuilder outId, int maxChars);

        [DllImport(EngineDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern void FxEngine_GetSpectrum([Out] float[] outBands, int count);

        private readonly Dictionary<string, FxPresetEntry> _presets = new Dictionary<string, FxPresetEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _builtInNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<FxPresetEntry> _presetOrder = new List<FxPresetEntry>();
        private bool _ready = false;
        private bool _shutdownDone = false;
        private string _currentPreset = "General";

        public bool IsNativeReady { get { return _ready; } }
        public string CurrentPreset { get { return _currentPreset; } }

        public static string UserPresetsDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"FxSound\Presets");
            }
        }

        public static string BundledBuiltInDir
        {
            get
            {
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"Presets\BuiltIn");
            }
        }

        public bool Initialize()
        {
            if (_ready) return true;
            try
            {
                string dllPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, EngineDll);
                if (!File.Exists(dllPath))
                {
                    Logger.Write("原生调音引擎缺失: " + dllPath);
                    return false;
                }

                int rc = FxEngine_Init();
                if (rc != 0)
                {
                    Logger.Write("FxEngine_Init 返回错误码: " + rc);
                    return false;
                }

                bool hasDrv = (FxEngine_IsDfxDriverPresent() == 1);
                if (!hasDrv)
                {
                    // 跨电脑优雅降级：当前电脑未安装虚拟声卡驱动，关闭 DSP 并切为纯净 Windows 直通切换模式
                    FxEngine_Shutdown();
                    _ready = false;
                    ScanPresets();
                    Logger.Write("未检测到虚拟声卡驱动（fxvad），已自动切换为纯净 Windows 直通多设备模式");
                    return false;
                }

                _ready = true;
                ScanPresets();
                Logger.Write("原生调音引擎 FxEngine.dll 初始化成功 | 虚拟驱动在线=True | 已加载预设数=" + _presetOrder.Count);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Write("初始化 FxEngine.dll 异常: " + ex.Message);
                _ready = false;
                return false;
            }
        }

        public void Shutdown()
        {
            if (!_ready || _shutdownDone) return;
            _shutdownDone = true;
            _ready = false;
            try
            {
                FxEngine_Shutdown();
                Logger.Write("原生调音引擎 FxEngine.dll 已安全关闭并还原默认输出设备");
            }
            catch (Exception ex)
            {
                Logger.Write("关闭 FxEngine.dll 异常: " + ex.Message);
            }
        }

        public void Tick()
        {
            if (!_ready) return;
            try { FxEngine_Tick(); } catch { }
        }

        public void NotifyDeviceChanged()
        {
            if (!_ready) return;
            try { FxEngine_CheckDeviceChanges(); } catch { }
        }

        public void ScanPresets()
        {
            _presets.Clear();
            _builtInNames.Clear();
            _presetOrder.Clear();

            // 先记录所有内置预设名，保护官方 13 套 + 独家内置「瓦」不被误删
            string builtInDir = Directory.Exists(BundledBuiltInDir)
                ? BundledBuiltInDir
                : @"C:\Program Files\FxSound LLC\FxSound\Factsoft";
            if (Directory.Exists(builtInDir))
            {
                try
                {
                    foreach (string f in Directory.GetFiles(builtInDir, "*.fac"))
                    {
                        string bn = ReadPresetDisplayName(f);
                        if (!string.IsNullOrEmpty(bn)) _builtInNames.Add(bn);
                    }
                }
                catch { }
            }

            // 1. 优先扫描用户自定义预设（保证自建预设优先加载与覆盖）
            ScanDir(UserPresetsDir, true);

            // 2. 扫描随程序自带的内置预设（官方 13 套 + 独家内置「瓦」FPS 听声辨位预设）
            if (Directory.Exists(builtInDir))
            {
                ScanDir(builtInDir, false);
            }

            // 确保特色「瓦」FPS 听声辨位预设优先排在最前，方便新用户一眼找到
            int valIdx = _presetOrder.FindIndex(p => string.Equals(p.Name, "\u74e6", StringComparison.OrdinalIgnoreCase));
            if (valIdx > 0)
            {
                var valEntry = _presetOrder[valIdx];
                _presetOrder.RemoveAt(valIdx);
                _presetOrder.Insert(0, valEntry);
            }
        }

        private void ScanDir(string dir, bool isUser)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            try
            {
                string[] files = Directory.GetFiles(dir, "*.fac");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (string file in files)
                {
                    string name = ReadPresetDisplayName(file);
                    if (string.IsNullOrEmpty(name)) continue;
                    if (_presets.ContainsKey(name)) continue;

                    var entry = new FxPresetEntry
                    {
                        Name = name,
                        FilePath = file,
                        IsUserPreset = isUser
                    };
                    _presets[name] = entry;
                    _presetOrder.Add(entry);
                }
            }
            catch (Exception ex)
            {
                Logger.Write("扫描预设目录异常(" + dir + "): " + ex.Message);
            }
        }

        private string ReadPresetDisplayName(string facPath)
        {
            try
            {
                if (_ready)
                {
                    var sb = new StringBuilder(128);
                    int len = FxEngine_GetPresetName(facPath, sb, sb.Capacity);
                    if (len > 0)
                    {
                        string n = sb.ToString().Trim();
                        if (!string.IsNullOrEmpty(n)) return n;
                    }
                }
                // 快速兜底：.fac 第 3 行就是预设显示名
                string[] lines = File.ReadAllLines(facPath, Encoding.UTF8);
                if (lines.Length >= 3 && !string.IsNullOrWhiteSpace(lines[2]))
                {
                    return lines[2].Trim();
                }
            }
            catch { }
            return Path.GetFileNameWithoutExtension(facPath);
        }

        public List<string> GetPresetNames()
        {
            var list = new List<string>();
            for (int i = 0; i < _presetOrder.Count; i++)
            {
                list.Add(_presetOrder[i].Name);
            }
            if (list.Count == 0)
            {
                list.Add("\u74e6");
                list.Add("General");
                list.Add("Music");
                list.Add("Movies");
                list.Add("Gaming");
            }
            return list;
        }

        public bool IsUserPreset(string presetName)
        {
            if (string.IsNullOrEmpty(presetName)) return false;
            FxPresetEntry entry;
            if (_presets.TryGetValue(presetName, out entry)) return entry.IsUserPreset;
            return false;
        }

        public bool CanDeletePreset(string presetName)
        {
            if (string.IsNullOrEmpty(presetName)) return false;
            if (_builtInNames.Contains(presetName)) return false;
            FxPresetEntry entry;
            if (!_presets.TryGetValue(presetName, out entry)) return false;
            return entry.IsUserPreset && !string.IsNullOrEmpty(entry.FilePath) && File.Exists(entry.FilePath);
        }

        public bool DeleteUserPreset(string presetName)
        {
            if (!CanDeletePreset(presetName)) return false;
            try
            {
                FxPresetEntry entry = _presets[presetName];
                File.Delete(entry.FilePath);
                Logger.Write("已删除自定义预设 -> " + entry.Name + " (" + entry.FilePath + ")");
                ScanPresets();
                return true;
            }
            catch (Exception ex)
            {
                Logger.Write("删除预设异常(" + presetName + "): " + ex.Message);
                return false;
            }
        }

        public bool IsPowerOn()
        {
            if (!_ready) return false;
            try { return FxEngine_IsPowerOn() == 1; } catch { return false; }
        }

        public void SetPower(bool on)
        {
            if (!_ready) return;
            try
            {
                FxEngine_SetPower(on ? 1 : 0);
                Logger.Write("内置音效电源 -> " + (on ? "开" : "直通关"));
            }
            catch (Exception ex)
            {
                Logger.Write("设置内置音效电源异常: " + ex.Message);
            }
        }

        public bool LoadPreset(string presetName)
        {
            if (!_ready || string.IsNullOrEmpty(presetName)) return false;
            FxPresetEntry entry;
            if (!_presets.TryGetValue(presetName, out entry))
            {
                ScanPresets();
                if (!_presets.TryGetValue(presetName, out entry))
                {
                    Logger.Write("未找到预设文件: " + presetName);
                    return false;
                }
            }

            try
            {
                int rc = FxEngine_LoadPreset(entry.FilePath);
                if (rc == 0)
                {
                    _currentPreset = entry.Name;
                    Logger.Write("内置音效瞬切预设 -> " + entry.Name);
                    return true;
                }
                Logger.Write("加载预设失败(" + entry.Name + ") rc=" + rc);
            }
            catch (Exception ex)
            {
                Logger.Write("加载预设异常: " + ex.Message);
            }
            return false;
        }

        public bool SwitchOutputAndPreset(string deviceId, string friendlyName, string presetName, bool ensurePowerOn)
        {
            if (!_ready) return false;
            try
            {
                if (ensurePowerOn && !IsPowerOn())
                {
                    FxEngine_SetPower(1);
                }

                int rcOut = -1;
                if (!string.IsNullOrEmpty(deviceId))
                {
                    rcOut = FxEngine_SetOutputById(deviceId);
                }
                if (rcOut != 0 && !string.IsNullOrEmpty(friendlyName))
                {
                    rcOut = FxEngine_SetOutputByName(friendlyName);
                }

                if (!string.IsNullOrEmpty(presetName))
                {
                    LoadPreset(presetName);
                }

                Logger.Write("内置引擎直切输出 -> " + (friendlyName ?? deviceId) + " (rc=" + rcOut + ") | 预设=" + _currentPreset);
                return (rcOut == 0);
            }
            catch (Exception ex)
            {
                Logger.Write("内置引擎切换输出异常: " + ex.Message);
                return false;
            }
        }

        public string GetSelectedOutputName()
        {
            if (!_ready) return "";
            try
            {
                var sb = new StringBuilder(256);
                if (FxEngine_GetSelectedOutputName(sb, sb.Capacity) > 0)
                    return sb.ToString();
            }
            catch { }
            return "";
        }

        public string GetSelectedOutputId()
        {
            if (!_ready) return "";
            try
            {
                var sb = new StringBuilder(256);
                if (FxEngine_GetSelectedOutputId(sb, sb.Capacity) > 0)
                    return sb.ToString();
            }
            catch { }
            return "";
        }

        // 0=清晰度(Fidelity), 1=环境感(Ambience), 2=环绕声(Surround), 3=动态(DynamicBoost), 4=低音(Bass)
        public float[] GetEffects()
        {
            var arr = new float[5];
            if (!_ready) return arr;
            try
            {
                for (int i = 0; i < 5; i++)
                {
                    arr[i] = FxEngine_GetEffect(i);
                }
            }
            catch { }
            return arr;
        }

        public void SetEffect(int effectIndex, float val0To10)
        {
            if (!_ready) return;
            try { FxEngine_SetEffect(effectIndex, val0To10); } catch { }
        }

        public void GetEqBands(out float[] freqs, out float[] gains)
        {
            int n = 10;
            if (_ready)
            {
                try { n = FxEngine_GetEqBandCount(); } catch { n = 10; }
            }
            if (n <= 0 || n > 16) n = 10;
            freqs = new float[n];
            gains = new float[n];
            if (!_ready) return;
            try
            {
                for (int i = 0; i < n; i++)
                {
                    freqs[i] = FxEngine_GetEqFreq(i);
                    gains[i] = FxEngine_GetEqGain(i);
                }
            }
            catch { }
        }

        public void SetEqGain(int band, float db)
        {
            if (!_ready) return;
            try { FxEngine_SetEqGain(band, db); } catch { }
        }

        public void ResetEqFlat()
        {
            if (!_ready) return;
            try
            {
                int n = FxEngine_GetEqBandCount();
                for (int i = 0; i < n; i++) FxEngine_SetEqGain(i, 0.0f);
            }
            catch { }
        }

        public void ResetAllFlat()
        {
            if (!_ready) return;
            try
            {
                for (int i = 0; i < 5; i++) FxEngine_SetEffect(i, 0.0f);
                ResetEqFlat();
            }
            catch { }
        }

        public static string SanitizePresetName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim();
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                s = s.Replace(c.ToString(), "");
            }
            if (s.Length > 20) s = s.Substring(0, 20).Trim();
            return s;
        }

        public bool SaveCurrentPreset(string presetName)
        {
            string clean = SanitizePresetName(presetName);
            if (!_ready || string.IsNullOrWhiteSpace(clean)) return false;
            try
            {
                Directory.CreateDirectory(UserPresetsDir);
                int rc = FxEngine_SavePreset(clean, UserPresetsDir);
                if (rc == 0)
                {
                    ScanPresets();
                    _currentPreset = clean;
                    Logger.Write("已保存调音预设 -> " + Path.Combine(UserPresetsDir, _currentPreset + ".fac"));
                    return true;
                }
                Logger.Write("保存预设失败 rc=" + rc);
            }
            catch (Exception ex)
            {
                Logger.Write("保存预设异常: " + ex.Message);
            }
            return false;
        }

        public bool GetSpectrum10(float[] buf10)
        {
            if (!_ready || buf10 == null || buf10.Length != 10) return false;
            try
            {
                FxEngine_GetSpectrum(buf10, 10);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
