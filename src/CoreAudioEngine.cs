using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AudioWidgetPro
{
    public class CoreAudioEngine : IDisposable
    {
        // ============================================================
        // CoreAudio COM 接口定义（纯原生 P/Invoke，零外部依赖）
        // ============================================================
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject { }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        private class CPolicyConfigClient { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
        }

        [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMNotificationClient
        {
            [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, uint newState);
            [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);
            [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
            [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string defaultDeviceId);
            [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, PROPERTYKEY key);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore props);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct PROPVARIANT
        {
            [FieldOffset(0)] public short vt;
            [FieldOffset(8)] public IntPtr p;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
            [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
            [PreserveSig] int Commit();
        }

        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr fmt);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int b, out IntPtr fmt);
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr a, IntPtr b);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int a, out long b, out long c);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, ref long p);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr m);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr m);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr k, out IntPtr v);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr k, IntPtr v);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint channelCount);
            [PreserveSig] int SetMasterVolumeLevel(float levelDB, ref Guid eventContext);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
            [PreserveSig] int GetMasterVolumeLevel(out float levelDB);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channelNumber, float levelDB, ref Guid eventContext);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channelNumber, float level, ref Guid eventContext);
            [PreserveSig] int GetChannelVolumeLevel(uint channelNumber, out float levelDB);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channelNumber, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool isMuted, ref Guid eventContext);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool isMuted);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float peak);
            [PreserveSig] int GetMeteringChannelCount(out uint channelCount);
            [PreserveSig] int GetChannelsPeakValues(uint channelCount, [Out, MarshalAs(UnmanagedType.LPArray)] float[] peakValues);
            [PreserveSig] int QueryHardwareSupport(out uint hardwareSupportMask);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr audioSessionGuid, uint streamFlags, out IntPtr sessionControl);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr audioSessionGuid, uint streamFlags, out IntPtr audioVolume);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int sessionCount);
            [PreserveSig] int GetSession(int sessionIndex, out IAudioSessionControl session);
        }

        [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl
        {
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string displayName);
            [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
            [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
            [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
            [PreserveSig] int GetGroupingParam(out Guid groupingParam);
            [PreserveSig] int SetGroupingParam(ref Guid @override, ref Guid eventContext);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr newNotifications);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr newNotifications);
        }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string displayName);
            [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
            [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
            [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
            [PreserveSig] int GetGroupingParam(out Guid groupingParam);
            [PreserveSig] int SetGroupingParam(ref Guid @override, ref Guid eventContext);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr newNotifications);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr newNotifications);
            [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string retVal);
            [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string retVal);
            [PreserveSig] int GetProcessId(out uint processId);
            [PreserveSig] int IsSystemSoundsSession();
            [PreserveSig] int SetDuckingPreference(bool optOut);
        }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISimpleAudioVolume
        {
            [PreserveSig] int SetMasterVolume(float level, ref Guid eventContext);
            [PreserveSig] int GetMasterVolume(out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool isMuted, ref Guid eventContext);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool isMuted);
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        private class NotificationSink : IMMNotificationClient
        {
            private readonly Action _callback;
            public NotificationSink(Action cb) { _callback = cb; }
            public int OnDeviceStateChanged(string deviceId, uint newState) { Fire(); return 0; }
            public int OnDeviceAdded(string pwstrDeviceId) { Fire(); return 0; }
            public int OnDeviceRemoved(string deviceId) { Fire(); return 0; }
            public int OnDefaultDeviceChanged(int flow, int role, string defaultDeviceId) { if (role == 0) Fire(); return 0; }
            public int OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key) { return 0; }
            private void Fire() { if (_callback != null) { try { _callback(); } catch { } } }
        }

        private static Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        private static Guid IID_IAudioMeterInformation = new Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064");
        private static Guid IID_IAudioSessionManager2 = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
        private static PROPERTYKEY PKEY_FriendlyName = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };

        private static readonly int SelfPid = Process.GetCurrentProcess().Id;

        private IMMDeviceEnumerator _enumerator;
        private NotificationSink _sink;
        private readonly object _meterLock = new object();
        private IMMDevice _cachedMeterDevice;
        private IAudioMeterInformation _cachedMeter;
        private volatile bool _meterDirty = true;
        private readonly Dictionary<uint, string> _pidNameCache = new Dictionary<uint, string>();
        private readonly Dictionary<string, Tuple<string, DateTime>> _procTitleCache = new Dictionary<string, Tuple<string, DateTime>>(StringComparer.OrdinalIgnoreCase);
        public event Action DevicesChanged;

        public CoreAudioEngine()
        {
            try
            {
                _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                _sink = new NotificationSink(delegate
                {
                    // 严禁在系统音频 MTA 回调线程里加锁或 ReleaseComObject（会与 UI STA 线程互等死锁）
                    // 仅原子置脏标志，由 UI 线程下次读取时在原 STA 线程安全重建
                    _meterDirty = true;
                    var h = DevicesChanged;
                    if (h != null) h();
                });
                _enumerator.RegisterEndpointNotificationCallback(_sink);
            }
            catch (Exception ex)
            {
                Logger.Write("CoreAudio 初始化异常: " + ex.Message);
            }
        }

        private void ReleaseCachedMeterLocked()
        {
            if (_cachedMeter != null) { try { Marshal.ReleaseComObject(_cachedMeter); } catch { } _cachedMeter = null; }
            if (_cachedMeterDevice != null) { try { Marshal.ReleaseComObject(_cachedMeterDevice); } catch { } _cachedMeterDevice = null; }
        }

        private string ResolveProcNameCached(uint pid)
        {
            if (pid == 0) return "";
            string cached;
            if (_pidNameCache.TryGetValue(pid, out cached)) return cached;
            try
            {
                using (var p = Process.GetProcessById((int)pid))
                {
                    string name = p.ProcessName ?? "";
                    if (_pidNameCache.Count > 64) _pidNameCache.Clear();
                    _pidNameCache[pid] = name;
                    return name;
                }
            }
            catch
            {
                return "";
            }
        }

        private string ResolveSiblingTitleCached(string procName)
        {
            if (string.IsNullOrEmpty(procName)) return "";
            DateTime now = DateTime.UtcNow;
            Tuple<string, DateTime> entry;
            if (_procTitleCache.TryGetValue(procName, out entry) && (now - entry.Item2).TotalSeconds < 8.0)
            {
                return entry.Item1;
            }
            string title = "";
            try
            {
                var siblings = Process.GetProcessesByName(procName);
                foreach (var sp in siblings)
                {
                    try
                    {
                        if (string.IsNullOrEmpty(title) && !string.IsNullOrEmpty(sp.MainWindowTitle))
                        {
                            title = sp.MainWindowTitle;
                        }
                    }
                    catch { }
                    finally { try { sp.Dispose(); } catch { } }
                }
            }
            catch { }
            if (_procTitleCache.Count > 48) _procTitleCache.Clear();
            _procTitleCache[procName] = new Tuple<string, DateTime>(title, now);
            return title;
        }

        public void Dispose()
        {
            _meterDirty = true;
            lock (_meterLock) { ReleaseCachedMeterLocked(); }
            try
            {
                if (_enumerator != null && _sink != null)
                {
                    _enumerator.UnregisterEndpointNotificationCallback(_sink);
                }
            }
            catch { }
        }

        // ---------- 枚举在线播放设备 ----------
        public List<AudioDeviceInfo> ListActiveRenderDevices()
        {
            var list = new List<AudioDeviceInfo>();
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                IMMDeviceCollection col;
                if (en.EnumAudioEndpoints(0, 1, out col) != 0 || col == null) return list;
                uint count;
                col.GetCount(out count);
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev;
                    if (col.Item(i, out dev) != 0 || dev == null) continue;
                    try
                    {
                        string id;
                        dev.GetId(out id);
                        string name = ReadFriendlyName(dev);
                        if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(name))
                        {
                            list.Add(new AudioDeviceInfo { Id = id, FriendlyName = name });
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(dev);
                    }
                }
                Marshal.ReleaseComObject(col);
                Marshal.ReleaseComObject(en);
            }
            catch (Exception ex)
            {
                Logger.Write("枚举音频设备失败: " + ex.Message);
            }
            return list;
        }

        private string ReadFriendlyName(IMMDevice dev)
        {
            IPropertyStore store = null;
            try
            {
                if (dev.OpenPropertyStore(0, out store) != 0 || store == null) return "";
                PROPVARIANT val;
                var key = PKEY_FriendlyName;
                if (store.GetValue(ref key, out val) == 0)
                {
                    string name = val.p != IntPtr.Zero ? Marshal.PtrToStringUni(val.p) : "";
                    PropVariantClear(ref val);
                    return name ?? "";
                }
            }
            catch { }
            finally
            {
                if (store != null) Marshal.ReleaseComObject(store);
            }
            return "";
        }

        // ---------- 动态定位 FxSound 虚拟端点（彻底告别死 GUID！） ----------
        public string FindFxSoundVirtualDeviceId()
        {
            var devices = ListActiveRenderDevices();
            foreach (var d in devices)
            {
                if (d.FriendlyName.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return d.Id;
                }
            }
            return null;
        }

        public string GetDefaultRenderDeviceId()
        {
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(0, 0, out dev) == 0 && dev != null)
                {
                    string id;
                    dev.GetId(out id);
                    Marshal.ReleaseComObject(dev);
                    Marshal.ReleaseComObject(en);
                    return id ?? "";
                }
                Marshal.ReleaseComObject(en);
            }
            catch { }
            return "";
        }

        public bool SetDefaultRenderAllRoles(string devId)
        {
            if (string.IsNullOrEmpty(devId)) return false;
            bool ok = true;
            try
            {
                var pc = (IPolicyConfig)new CPolicyConfigClient();
                for (int role = 0; role <= 2; role++)
                {
                    if (pc.SetDefaultEndpoint(devId, role) != 0) ok = false;
                }
                Marshal.ReleaseComObject(pc);
            }
            catch (Exception ex)
            {
                Logger.Write("设置系统默认设备失败: " + ex.Message);
                ok = false;
            }
            return ok;
        }

        public void SetDeviceUnmutedAndMinVolume(string devId, int minPercent)
        {
            if (string.IsNullOrEmpty(devId)) return;
            IMMDevice dev = null;
            IAudioEndpointVolume vol = null;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                int hr = en.GetDevice(devId, out dev);
                Marshal.ReleaseComObject(en);
                if (hr != 0 || dev == null) return;
                object obj;
                Guid iid = IID_IAudioEndpointVolume;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) == 0 && obj != null)
                {
                    vol = (IAudioEndpointVolume)obj;
                    Guid ctx = Guid.Empty;
                    vol.SetMute(false, ref ctx);
                    if (minPercent > 0)
                    {
                        float cur;
                        if (vol.GetMasterVolumeLevelScalar(out cur) == 0 && cur * 100f < minPercent)
                        {
                            vol.SetMasterVolumeLevelScalar(minPercent / 100f, ref ctx);
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (vol != null) Marshal.ReleaseComObject(vol);
                if (dev != null) Marshal.ReleaseComObject(dev);
            }
        }

        // ---------- 通用真实输出设备自动发现与智能分类（支持任意设备与任意电脑） ----------
        public List<AudioDeviceInfo> ListRealRenderDevices()
        {
            var raw = ListActiveRenderDevices();
            var filtered = new List<AudioDeviceInfo>();
            var a2dpBluetoothNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var d in raw)
            {
                string fn = d.FriendlyName ?? "";
                // 过滤 FxSound / DFX 虚拟声卡本身
                if (fn.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fn.IndexOf("DFX Audio Enhancer", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }
                if (fn.IndexOf("Hands-Free", StringComparison.OrdinalIgnoreCase) < 0 &&
                    IsBluetoothDeviceName(fn))
                {
                    a2dpBluetoothNames.Add(ExtractCoreModelName(fn));
                }
                filtered.Add(d);
            }

            var result = new List<AudioDeviceInfo>();
            foreach (var d in filtered)
            {
                string fn = d.FriendlyName ?? "";
                // 同一蓝牙耳机同时存在立体声与 Hands-Free 时，自动隐藏低音质通话通道
                if (fn.IndexOf("Hands-Free", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string baseName = ExtractCoreModelName(fn);
                    if (a2dpBluetoothNames.Contains(baseName)) continue;
                }

                ClassifyDevice(d);
                result.Add(d);
            }

            // 同类别出现多个设备时，自动用型号名去重（如插两副耳机或两台显示器）
            var titleCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in result)
            {
                int c;
                titleCounts[d.ShortName] = titleCounts.TryGetValue(d.ShortName, out c) ? (c + 1) : 1;
            }
            foreach (var d in result)
            {
                if (titleCounts[d.ShortName] > 1)
                {
                    string model = ExtractCoreModelName(d.FriendlyName);
                    if (!string.IsNullOrEmpty(model))
                    {
                        d.ShortName = ShortenLabel(model, 10);
                    }
                }
            }

            // 稳定排序：耳机 -> 音响/显示器 -> 外放/扬声器 -> 蓝牙 -> 其他（新电脑也能整齐排列）
            result.Sort(delegate(AudioDeviceInfo a, AudioDeviceInfo b)
            {
                int pa = CategoryOrder(a.Category);
                int pb = CategoryOrder(b.Category);
                if (pa != pb) return pa.CompareTo(pb);
                return string.Compare(a.FriendlyName, b.FriendlyName, StringComparison.OrdinalIgnoreCase);
            });
            return result;
        }

        private static int CategoryOrder(string cat)
        {
            if (cat == "headphone") return 0;
            if (cat == "speaker") return 1;
            if (cat == "laptop") return 2;
            if (cat == "bluetooth") return 3;
            return 4;
        }

        private static bool IsBluetoothDeviceName(string fn)
        {
            string s = fn ?? "";
            return s.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   s.IndexOf("蓝牙", StringComparison.Ordinal) >= 0 ||
                   s.IndexOf("AirPods", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   s.IndexOf("Enco", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   s.IndexOf("OPPO", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   s.IndexOf("FreeBuds", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   s.IndexOf("Galaxy Buds", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   s.IndexOf("WH-1000", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   s.IndexOf("WF-1000", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   s.IndexOf("Bose", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   s.IndexOf("Beats", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   s.IndexOf("Hands-Free", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string ExtractCoreModelName(string fn)
        {
            if (string.IsNullOrEmpty(fn)) return "音频设备";
            string s = fn.Trim();
            // 形如 "扬声器 (2- XIBERIA K03S)" -> 取括号内并去掉 "2- " 端口前缀
            int lp = s.IndexOf('(');
            int rp = s.LastIndexOf(')');
            string inner = (lp >= 0 && rp > lp) ? s.Substring(lp + 1, rp - lp - 1).Trim() : "";
            string prefix = (lp > 0) ? s.Substring(0, lp).Trim() : s;

            // 去掉 Windows 自动加的 "2- " / "3- " 等 USB 端口序号
            inner = StripUsbPortPrefix(inner);
            prefix = StripUsbPortPrefix(prefix);

            // 如果前缀是泛称（扬声器/耳机/Speakers/Headphones），优先用括号里的真型号
            bool genericPrefix =
                prefix.Equals("扬声器", StringComparison.Ordinal) ||
                prefix.Equals("耳机", StringComparison.Ordinal) ||
                prefix.Equals("耳麦", StringComparison.Ordinal) ||
                prefix.Equals("Speakers", StringComparison.OrdinalIgnoreCase) ||
                prefix.Equals("Headphones", StringComparison.OrdinalIgnoreCase) ||
                prefix.Equals("Headset Earphone", StringComparison.OrdinalIgnoreCase) ||
                prefix.IndexOf("High Definition Audio", StringComparison.OrdinalIgnoreCase) >= 0;

            string chosen = (genericPrefix && !string.IsNullOrEmpty(inner)) ? inner : prefix;
            chosen = chosen.Replace("NVIDIA High Definition Audio", "HDMI 音响")
                           .Replace("AMD High Definition Audio Device", "HDMI 音响")
                           .Replace("Realtek(R) Audio", "Realtek")
                           .Replace("Realtek High Definition Audio", "Realtek")
                           .Replace("Stereo", "")
                           .Replace("Hands-Free AG Audio", "")
                           .Replace("Hands-Free", "")
                           .Trim();
            return string.IsNullOrEmpty(chosen) ? s : chosen;
        }

        private static string StripUsbPortPrefix(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length >= 3 && char.IsDigit(s[0]) && s[1] == '-' && s[2] == ' ')
                return s.Substring(3).Trim();
            if (s.Length >= 4 && char.IsDigit(s[0]) && char.IsDigit(s[1]) && s[2] == '-' && s[3] == ' ')
                return s.Substring(4).Trim();
            return s;
        }

        private static string ShortenLabel(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return "输出";
            s = s.Trim();
            if (s.Length <= maxLen) return s;
            return s.Substring(0, maxLen - 1) + "…";
        }

        private static void ClassifyDevice(AudioDeviceInfo d)
        {
            string fn = d.FriendlyName ?? "";
            string model = ExtractCoreModelName(fn);
            d.LegacyKey = IdentifyModeFromDeviceName(fn);

            // 1. 蓝牙耳机/音箱
            if (IsBluetoothDeviceName(fn))
            {
                d.Category = "bluetooth";
                if (fn.IndexOf("OPPO", StringComparison.OrdinalIgnoreCase) >= 0 || fn.IndexOf("Enco", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    d.ShortName = "OPPO 蓝牙";
                    d.SubLabel = "Enco Free4";
                }
                else
                {
                    d.ShortName = ShortenLabel(model, 9);
                    d.SubLabel = "蓝牙音频";
                }
                return;
            }

            // 2. 有线/USB 耳机
            if (fn.IndexOf("XIBERIA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("耳机", StringComparison.Ordinal) >= 0 ||
                fn.IndexOf("Headphone", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("Headset", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("Earphone", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("HyperX", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("Logitech", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("Razer", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("SteelSeries", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("Sennheiser", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("USB Audio", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                d.Category = "headphone";
                d.ShortName = "耳机";
                d.SubLabel = ShortenLabel(model, 13);
                return;
            }

            // 3. 显示器 / HDMI / DP / 外接音响
            if (fn.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("AMD High Definition", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("Display Audio", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("HDMI", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("DisplayPort", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("G24", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("Edifier", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("漫步者", StringComparison.Ordinal) >= 0 ||
                fn.IndexOf("Marshall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("Soundbar", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                d.Category = "speaker";
                d.ShortName = "音响";
                d.SubLabel = ShortenLabel(model, 13);
                return;
            }

            // 4. 笔记本/主板自带外放扬声器
            if (fn.IndexOf("Realtek", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("Conexant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("Smart Sound", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("Synaptics", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fn.IndexOf("扬声器", StringComparison.Ordinal) >= 0 ||
                fn.IndexOf("Speakers", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                d.Category = "laptop";
                d.ShortName = "外放";
                d.SubLabel = "内置扬声器";
                return;
            }

            // 5. 其他任意外置声卡 / DAC / 音频设备
            d.Category = "other";
            d.ShortName = ShortenLabel(model, 9);
            d.SubLabel = "音频输出";
        }

        public static string IdentifyModeFromDeviceName(string deviceName)
        {
            if (string.IsNullOrEmpty(deviceName)) return null;
            if (deviceName.IndexOf("XIBERIA", StringComparison.OrdinalIgnoreCase) >= 0) return "headphone";
            if (deviceName.IndexOf("G24", StringComparison.OrdinalIgnoreCase) >= 0) return "speaker";
            if (deviceName.IndexOf("OPPO", StringComparison.OrdinalIgnoreCase) >= 0 ||
                deviceName.IndexOf("Enco", StringComparison.OrdinalIgnoreCase) >= 0) return "oppo";
            if (deviceName.IndexOf("Realtek", StringComparison.OrdinalIgnoreCase) >= 0 &&
                deviceName.IndexOf("耳机", StringComparison.Ordinal) < 0) return "laptop";
            return null;
        }

        // ---------- 主音量 & 静音（渲染端点） ----------
        public int GetMasterVolumePercent()
        {
            IMMDevice dev = null;
            IAudioEndpointVolume vol = null;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                int hr = en.GetDefaultAudioEndpoint(0, 0, out dev);
                Marshal.ReleaseComObject(en);
                if (hr != 0 || dev == null) return 60;
                object obj;
                Guid iid = IID_IAudioEndpointVolume;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) == 0 && obj != null)
                {
                    vol = (IAudioEndpointVolume)obj;
                    float scalar;
                    if (vol.GetMasterVolumeLevelScalar(out scalar) == 0)
                        return (int)Math.Round(Math.Max(0f, Math.Min(1f, scalar)) * 100f);
                }
            }
            catch { }
            finally
            {
                if (vol != null) Marshal.ReleaseComObject(vol);
                if (dev != null) Marshal.ReleaseComObject(dev);
            }
            return 60;
        }

        public void SetMasterVolumePercent(int percent)
        {
            percent = Math.Max(0, Math.Min(100, percent));
            IMMDevice dev = null;
            IAudioEndpointVolume vol = null;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                int hr = en.GetDefaultAudioEndpoint(0, 0, out dev);
                Marshal.ReleaseComObject(en);
                if (hr != 0 || dev == null) return;
                object obj;
                Guid iid = IID_IAudioEndpointVolume;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) == 0 && obj != null)
                {
                    vol = (IAudioEndpointVolume)obj;
                    Guid ctx = Guid.Empty;
                    vol.SetMasterVolumeLevelScalar(percent / 100f, ref ctx);
                    if (percent > 0) vol.SetMute(false, ref ctx);
                }
            }
            catch { }
            finally
            {
                if (vol != null) Marshal.ReleaseComObject(vol);
                if (dev != null) Marshal.ReleaseComObject(dev);
            }
        }

        public bool GetMasterMuted()
        {
            IMMDevice dev = null;
            IAudioEndpointVolume vol = null;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                int hr = en.GetDefaultAudioEndpoint(0, 0, out dev);
                Marshal.ReleaseComObject(en);
                if (hr != 0 || dev == null) return false;
                object obj;
                Guid iid = IID_IAudioEndpointVolume;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) == 0 && obj != null)
                {
                    vol = (IAudioEndpointVolume)obj;
                    bool muted;
                    if (vol.GetMute(out muted) == 0) return muted;
                }
            }
            catch { }
            finally
            {
                if (vol != null) Marshal.ReleaseComObject(vol);
                if (dev != null) Marshal.ReleaseComObject(dev);
            }
            return false;
        }

        public void SetMasterMuted(bool muted)
        {
            IMMDevice dev = null;
            IAudioEndpointVolume vol = null;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                int hr = en.GetDefaultAudioEndpoint(0, 0, out dev);
                Marshal.ReleaseComObject(en);
                if (hr != 0 || dev == null) return;
                object obj;
                Guid iid = IID_IAudioEndpointVolume;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) == 0 && obj != null)
                {
                    vol = (IAudioEndpointVolume)obj;
                    Guid ctx = Guid.Empty;
                    vol.SetMute(muted, ref ctx);
                }
            }
            catch { }
            finally
            {
                if (vol != null) Marshal.ReleaseComObject(vol);
                if (dev != null) Marshal.ReleaseComObject(dev);
            }
        }

        // ---------- 麦克风全局静音（采集端点 eCapture = 1） ----------
        public bool GetMicMuted()
        {
            IMMDevice dev = null;
            IAudioEndpointVolume vol = null;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                int hr = en.GetDefaultAudioEndpoint(1, 0, out dev);
                Marshal.ReleaseComObject(en);
                if (hr != 0 || dev == null) return false;
                object obj;
                Guid iid = IID_IAudioEndpointVolume;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) == 0 && obj != null)
                {
                    vol = (IAudioEndpointVolume)obj;
                    bool muted;
                    if (vol.GetMute(out muted) == 0) return muted;
                }
            }
            catch { }
            finally
            {
                if (vol != null) Marshal.ReleaseComObject(vol);
                if (dev != null) Marshal.ReleaseComObject(dev);
            }
            return false;
        }

        public bool SetMicMuted(bool muted)
        {
            IMMDevice dev = null;
            IAudioEndpointVolume vol = null;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                int hr = en.GetDefaultAudioEndpoint(1, 0, out dev);
                Marshal.ReleaseComObject(en);
                if (hr != 0 || dev == null) return false;
                object obj;
                Guid iid = IID_IAudioEndpointVolume;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) == 0 && obj != null)
                {
                    vol = (IAudioEndpointVolume)obj;
                    Guid ctx = Guid.Empty;
                    return vol.SetMute(muted, ref ctx) == 0;
                }
            }
            catch { }
            finally
            {
                if (vol != null) Marshal.ReleaseComObject(vol);
                if (dev != null) Marshal.ReleaseComObject(dev);
            }
            return false;
        }

        // ---------- 实时音频输出峰值电平（复用缓存 IAudioMeterInformation，同线程安全重建，零死锁） ----------
        private IAudioMeterInformation EnsureCachedMeterLocked()
        {
            if (_meterDirty)
            {
                _meterDirty = false;
                ReleaseCachedMeterLocked();
            }
            if (_cachedMeter != null) return _cachedMeter;
            IMMDeviceEnumerator en = _enumerator;
            bool tempEn = false;
            if (en == null)
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                tempEn = true;
            }
            try
            {
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(0, 0, out dev) == 0 && dev != null)
                {
                    object obj;
                    Guid iid = IID_IAudioMeterInformation;
                    if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) == 0 && obj != null)
                    {
                        _cachedMeterDevice = dev;
                        _cachedMeter = (IAudioMeterInformation)obj;
                        return _cachedMeter;
                    }
                    Marshal.ReleaseComObject(dev);
                }
            }
            catch { }
            finally
            {
                if (tempEn && en != null) { try { Marshal.ReleaseComObject(en); } catch { } }
            }
            return null;
        }

        public float GetMasterPeakFast()
        {
            lock (_meterLock)
            {
                try
                {
                    var meter = EnsureCachedMeterLocked();
                    if (meter != null)
                    {
                        float peak;
                        if (meter.GetPeakValue(out peak) == 0) return peak;
                        ReleaseCachedMeterLocked();
                        _meterDirty = true;
                    }
                }
                catch
                {
                    ReleaseCachedMeterLocked();
                    _meterDirty = true;
                }
            }
            return 0f;
        }

        public float[] GetLivePeakLevels()
        {
            var result = new float[] { 0f, 0f, 0f }; // [overall, L, R]
            lock (_meterLock)
            {
                try
                {
                    var meter = EnsureCachedMeterLocked();
                    if (meter == null) return result;
                    float peak;
                    if (meter.GetPeakValue(out peak) == 0)
                    {
                        result[0] = peak;
                    }
                    else
                    {
                        ReleaseCachedMeterLocked();
                        _meterDirty = true;
                        return result;
                    }
                    uint ch;
                    if (meter.GetMeteringChannelCount(out ch) == 0 && ch >= 2)
                    {
                        var arr = new float[ch];
                        if (meter.GetChannelsPeakValues(ch, arr) == 0)
                        {
                            result[1] = arr[0];
                            result[2] = arr[1];
                        }
                    }
                    else
                    {
                        result[1] = result[0];
                        result[2] = result[0];
                    }
                }
                catch
                {
                    ReleaseCachedMeterLocked();
                    _meterDirty = true;
                }
            }
            return result;
        }

        // ---------- 分应用独立音量混音器（迷你 EarTrumpet） ----------
        public List<AppSessionInfo> GetAppAudioSessions()
        {
            var byPid = new Dictionary<int, AppSessionInfo>();
            IMMDevice dev = null;
            IAudioSessionManager2 mgr = null;
            IAudioSessionEnumerator senum = null;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                int hr = en.GetDefaultAudioEndpoint(0, 0, out dev);
                Marshal.ReleaseComObject(en);
                if (hr != 0 || dev == null) return new List<AppSessionInfo>();

                object obj;
                Guid iid = IID_IAudioSessionManager2;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0 || obj == null)
                    return new List<AppSessionInfo>();
                mgr = (IAudioSessionManager2)obj;

                if (mgr.GetSessionEnumerator(out senum) != 0 || senum == null)
                    return new List<AppSessionInfo>();

                int count;
                senum.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl ctrl = null;
                    try
                    {
                        if (senum.GetSession(i, out ctrl) != 0 || ctrl == null) continue;
                        int state;
                        ctrl.GetState(out state); // 0=Inactive, 1=Active, 2=Expired
                        if (state == 2) continue;

                        var ctrl2 = ctrl as IAudioSessionControl2;
                        var svol = ctrl as ISimpleAudioVolume;
                        if (ctrl2 == null || svol == null) continue;
                        if (ctrl2.IsSystemSoundsSession() == 0) continue; // 跳过系统提示音

                        uint pid;
                        ctrl2.GetProcessId(out pid);
                        if (pid == 0 || (int)pid == SelfPid) continue;

                        float level;
                        bool muted;
                        svol.GetMasterVolume(out level);
                        svol.GetMute(out muted);

                        float sessionPeak = 0f;
                        try
                        {
                            var meter = ctrl as IAudioMeterInformation;
                            if (meter != null) meter.GetPeakValue(out sessionPeak);
                        }
                        catch { }

                        string procName = ResolveProcNameCached(pid);
                        string title = "";
                        if (!string.IsNullOrEmpty(procName))
                        {
                            try
                            {
                                using (var p = Process.GetProcessById((int)pid))
                                {
                                    title = p.MainWindowTitle ?? "";
                                }
                            }
                            catch
                            {
                                _pidNameCache.Remove(pid);
                                continue;
                            }
                            // Chromium / Electron / 网易云 / 抖音 等多进程应用：8s 缓存同名主窗口标题，避免高频扫全系统进程
                            if (string.IsNullOrEmpty(title))
                            {
                                title = ResolveSiblingTitleCached(procName);
                            }
                        }
                        else
                        {
                            continue;
                        }

                        if (string.IsNullOrEmpty(procName)) continue;
                        // 过滤 FxSound / AudioWidgetPro 自身虚拟路由进程，防止误调导致整机静音
                        if (procName.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            procName.IndexOf("AudioWidgetPro", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                        int keyPid = (int)pid;
                        AppSessionInfo existing;
                        if (byPid.TryGetValue(keyPid, out existing))
                        {
                            if (state == 1) existing.IsActive = true;
                            if (sessionPeak > existing.PeakLevel) existing.PeakLevel = sessionPeak;
                            if (string.IsNullOrEmpty(existing.WindowTitle) && !string.IsNullOrEmpty(title)) existing.WindowTitle = title;
                            continue;
                        }

                        byPid[keyPid] = new AppSessionInfo
                        {
                            ProcessId = keyPid,
                            ProcessName = procName,
                            DisplayName = FriendlyAppName(procName, title),
                            WindowTitle = title,
                            VolumePercent = (int)Math.Round(level * 100f),
                            IsMuted = muted,
                            IsActive = (state == 1),
                            PeakLevel = sessionPeak
                        };
                    }
                    catch { }
                    finally
                    {
                        if (ctrl != null) Marshal.ReleaseComObject(ctrl);
                    }
                }
            }
            catch { }
            finally
            {
                if (senum != null) Marshal.ReleaseComObject(senum);
                if (mgr != null) Marshal.ReleaseComObject(mgr);
                if (dev != null) Marshal.ReleaseComObject(dev);
            }

            var list = new List<AppSessionInfo>(byPid.Values);
            list.Sort(delegate(AppSessionInfo a, AppSessionInfo b)
            {
                if (a.IsActive != b.IsActive) return a.IsActive ? -1 : 1;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        /// <summary>
        /// 轻量级批量采集各应用进程名的实时最高音频电平（总输出静音时直接短路，0 COM 枚举开销）
        /// </summary>
        public Dictionary<string, float> GetAllProcessAudioPeaks()
        {
            var peaks = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            // 整机静音快速短路：主总线完全无声时不可能有应用出声，直接跳过整套 Session 枚举！
            if (GetMasterPeakFast() <= 0.0005f) return peaks;

            IMMDevice dev = null;
            IAudioSessionManager2 mgr = null;
            IAudioSessionEnumerator senum = null;
            try
            {
                IMMDeviceEnumerator en = _enumerator;
                bool tempEn = false;
                if (en == null)
                {
                    en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                    tempEn = true;
                }
                int hr = en.GetDefaultAudioEndpoint(0, 0, out dev);
                if (tempEn) Marshal.ReleaseComObject(en);
                if (hr != 0 || dev == null) return peaks;

                object obj;
                Guid iid = IID_IAudioSessionManager2;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0 || obj == null) return peaks;
                mgr = (IAudioSessionManager2)obj;
                if (mgr.GetSessionEnumerator(out senum) != 0 || senum == null) return peaks;

                int count;
                senum.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl ctrl = null;
                    try
                    {
                        if (senum.GetSession(i, out ctrl) != 0 || ctrl == null) continue;
                        var ctrl2 = ctrl as IAudioSessionControl2;
                        var meter = ctrl as IAudioMeterInformation;
                        if (ctrl2 == null || meter == null) continue;
                        if (ctrl2.IsSystemSoundsSession() == 0) continue;

                        float pk = 0f;
                        meter.GetPeakValue(out pk);
                        if (pk <= 0.0005f) continue;

                        uint pid;
                        ctrl2.GetProcessId(out pid);
                        if (pid == 0 || (int)pid == SelfPid) continue;

                        // 检查单应用是否已静音（静音按 0 电平处理）
                        var svol = ctrl as ISimpleAudioVolume;
                        if (svol != null)
                        {
                            bool muted;
                            if (svol.GetMute(out muted) == 0 && muted) continue;
                        }

                        string procName = ResolveProcNameCached(pid);
                        if (string.IsNullOrEmpty(procName)) continue;
                        if (procName.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                        float oldPk;
                        if (!peaks.TryGetValue(procName, out oldPk) || pk > oldPk)
                        {
                            peaks[procName] = pk;
                        }
                    }
                    catch { }
                    finally
                    {
                        if (ctrl != null) Marshal.ReleaseComObject(ctrl);
                    }
                }
            }
            catch { }
            finally
            {
                if (senum != null) Marshal.ReleaseComObject(senum);
                if (mgr != null) Marshal.ReleaseComObject(mgr);
                if (dev != null) Marshal.ReleaseComObject(dev);
            }
            return peaks;
        }

        public void SetAppVolume(int processId, int percent, bool? setMute)
        {
            percent = Math.Max(0, Math.Min(100, percent));
            IMMDevice dev = null;
            IAudioSessionManager2 mgr = null;
            IAudioSessionEnumerator senum = null;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                int hr = en.GetDefaultAudioEndpoint(0, 0, out dev);
                Marshal.ReleaseComObject(en);
                if (hr != 0 || dev == null) return;

                object obj;
                Guid iid = IID_IAudioSessionManager2;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0 || obj == null) return;
                mgr = (IAudioSessionManager2)obj;
                if (mgr.GetSessionEnumerator(out senum) != 0 || senum == null) return;

                int count;
                senum.GetCount(out count);
                Guid ctx = Guid.Empty;
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl ctrl = null;
                    try
                    {
                        if (senum.GetSession(i, out ctrl) != 0 || ctrl == null) continue;
                        var ctrl2 = ctrl as IAudioSessionControl2;
                        var svol = ctrl as ISimpleAudioVolume;
                        if (ctrl2 == null || svol == null) continue;
                        uint pid;
                        ctrl2.GetProcessId(out pid);
                        if ((int)pid != processId) continue;

                        if (setMute.HasValue)
                        {
                            svol.SetMute(setMute.Value, ref ctx);
                        }
                        else
                        {
                            svol.SetMasterVolume(percent / 100f, ref ctx);
                            if (percent > 0) svol.SetMute(false, ref ctx);
                        }
                    }
                    catch { }
                    finally
                    {
                        if (ctrl != null) Marshal.ReleaseComObject(ctrl);
                    }
                }
            }
            catch { }
            finally
            {
                if (senum != null) Marshal.ReleaseComObject(senum);
                if (mgr != null) Marshal.ReleaseComObject(mgr);
                if (dev != null) Marshal.ReleaseComObject(dev);
            }
        }

        public static string FriendlyAppName(string procName, string windowTitle)
        {
            string p = (procName ?? "").ToLowerInvariant();
            if (p.Contains("valorant")) return "无畏契约";
            if (p == "cloudmusic") return "网易云音乐";
            if (p == "qqmusic") return "QQ音乐";
            if (p == "msedge")
            {
                if (!string.IsNullOrEmpty(windowTitle) && windowTitle.IndexOf("哔哩哔哩", StringComparison.Ordinal) >= 0)
                    return "Edge · B站";
                return "Edge 浏览器";
            }
            if (p == "chrome") return "Chrome 浏览器";
            if (p == "wechat" || p == "weixin") return "微信";
            if (p == "qq") return "QQ";
            if (p == "kook" || p == "kaiheila") return "KOOK 语音";
            if (p == "discord") return "Discord";
            if (p == "potplayermini64" || p == "potplayermini") return "PotPlayer";
            if (p == "douyin") return "抖音";
            if (p == "bilibili") return "哔哩哔哩";
            return procName;
        }
    }
}
