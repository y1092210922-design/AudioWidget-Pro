// FxEngine.cpp - Native C-API wrapper around official open-source FxSound DfxDsp + AudioPassthru
// Compiled as a standalone 64-bit DLL (/MT static CRT) for direct P/Invoke from AudioWidget Pro.

#define WIN32_LEAN_AND_MEAN
#include <Windows.h>
#include <string>
#include <vector>
#include <mutex>
#include <algorithm>
#include <cwctype>

#include "DfxDsp.h"
#include "AudioPassthru.h"

namespace
{
    std::mutex g_lock;
    DfxDsp* g_dsp = nullptr;
    AudioPassthru* g_passthru = nullptr;
    bool g_initialized = false;
    bool g_powerOn = false;
    std::wstring g_selectedOutputName;

    std::wstring ToLowerW(const std::wstring& s)
    {
        std::wstring out = s;
        for (size_t i = 0; i < out.size(); ++i)
        {
            out[i] = (wchar_t)towlower(out[i]);
        }
        return out;
    }

    int CopyWideString(const std::wstring& src, wchar_t* dst, int maxChars)
    {
        if (!dst || maxChars <= 0) return 0;
        int n = (int)src.size();
        if (n >= maxChars) n = maxChars - 1;
        if (n > 0) wcsncpy_s(dst, maxChars, src.c_str(), n);
        dst[n] = L'\0';
        return n;
    }

    class EngineCallback : public AudioPassthruCallback
    {
    public:
        void onSoundDeviceChange(bool /*processing*/) override
        {
            // Device changes are picked up cleanly by AudioWidget Pro's IMMNotificationClient + Tick
        }
    };

    EngineCallback g_callback;
}

extern "C"
{
    __declspec(dllexport) int __cdecl FxEngine_Init()
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (g_initialized) return 0;

        g_dsp = new DfxDsp();
        g_passthru = new AudioPassthru();

        int rc = g_passthru->init();
        if (rc != 0)
        {
            delete g_passthru;
            g_passthru = nullptr;
            delete g_dsp;
            g_dsp = nullptr;
            return rc;
        }

        g_passthru->setDspProcessingModule(g_dsp);
        g_passthru->registerCallback(&g_callback);
        g_dsp->powerOn(true);
        g_dsp->eqOn(true);
        g_powerOn = true;
        g_initialized = true;

        // Prime first passthrough check
        g_passthru->processTimer();
        return 0;
    }

    __declspec(dllexport) void __cdecl FxEngine_Shutdown()
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized) return;

        g_powerOn = false;
        g_initialized = false;

        if (g_dsp)
        {
            g_dsp->powerOn(false);
        }
        if (g_passthru)
        {
            // Destructor safely terminates processing thread and restores real default playback device
            delete g_passthru;
            g_passthru = nullptr;
        }
        if (g_dsp)
        {
            delete g_dsp;
            g_dsp = nullptr;
        }
        g_selectedOutputName.clear();
    }

    __declspec(dllexport) int __cdecl FxEngine_IsInitialized()
    {
        std::lock_guard<std::mutex> lk(g_lock);
        return g_initialized ? 1 : 0;
    }

    __declspec(dllexport) int __cdecl FxEngine_IsDfxDriverPresent()
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_passthru) return 0;
        auto devs = g_passthru->getSoundDevices(false);
        for (size_t i = 0; i < devs.size(); ++i)
        {
            if (devs[i].isDFXDevice && devs[i].isActive)
                return 1;
        }
        return 0;
    }

    __declspec(dllexport) int __cdecl FxEngine_Tick()
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_passthru || !g_powerOn) return 0;
        return g_passthru->processTimer();
    }

    __declspec(dllexport) void __cdecl FxEngine_CheckDeviceChanges()
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_passthru) return;
        g_passthru->checkDeviceChanges();
    }

    __declspec(dllexport) void __cdecl FxEngine_SetPower(int on)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_dsp || !g_passthru) return;
        bool wantOn = (on != 0);
        g_powerOn = wantOn;
        if (wantOn)
        {
            g_dsp->powerOn(true);
            g_passthru->mute(false);
            g_passthru->processTimer();
        }
        else
        {
            g_dsp->powerOn(false);
            g_passthru->restoreDefaultPlaybackDevice();
        }
    }

    __declspec(dllexport) int __cdecl FxEngine_IsPowerOn()
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_dsp) return 0;
        return (g_powerOn && g_dsp->isPowerOn()) ? 1 : 0;
    }

    __declspec(dllexport) int __cdecl FxEngine_LoadPreset(const wchar_t* fullPath)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_dsp || !fullPath || !fullPath[0]) return -1;

        int rc = g_dsp->loadPreset(std::wstring(fullPath));
        if (rc != 0) return rc;

        // Match official FxController::setPreset commit sequence (getEffectValue returns 0..1, setEffectValue takes 0..10)
        for (int e = 0; e < (int)DfxDsp::NumEffects; ++e)
        {
            float v = g_dsp->getEffectValue((DfxDsp::Effect)e);
            if (v >= 0.0f)
            {
                g_dsp->setEffectValue((DfxDsp::Effect)e, v * 10.0f);
            }
        }
        int bands = g_dsp->getNumEqBands();
        for (int b = 0; b < bands; ++b)
        {
            g_dsp->setEqBandFrequency(b, g_dsp->getEqBandFrequency(b));
            g_dsp->setEqBandBoostCut(b, g_dsp->getEqBandBoostCut(b));
        }
        g_dsp->eqOn(true);
        return 0;
    }

    __declspec(dllexport) int __cdecl FxEngine_SavePreset(const wchar_t* presetName, const wchar_t* dirPath)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_dsp || !presetName || !dirPath) return -1;
        return g_dsp->savePreset(std::wstring(presetName), std::wstring(dirPath));
    }

    __declspec(dllexport) int __cdecl FxEngine_GetPresetName(const wchar_t* fullPath, wchar_t* outName, int maxChars)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_dsp || !fullPath) return 0;
        DfxPreset info = g_dsp->getPresetInfo(std::wstring(fullPath));
        return CopyWideString(info.name, outName, maxChars);
    }

    // Effect index: 0=Fidelity(Clarity), 1=Ambience, 2=Surround, 3=DynamicBoost, 4=Bass
    // Returned & accepted scale: 0.0 .. 10.0
    __declspec(dllexport) float __cdecl FxEngine_GetEffect(int effectIndex)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_dsp) return 0.0f;
        if (effectIndex < 0 || effectIndex >= (int)DfxDsp::NumEffects) return 0.0f;
        float v = g_dsp->getEffectValue((DfxDsp::Effect)effectIndex);
        if (v < 0.0f) return 0.0f;
        return v * 10.0f;
    }

    __declspec(dllexport) void __cdecl FxEngine_SetEffect(int effectIndex, float value0To10)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_dsp) return;
        if (effectIndex < 0 || effectIndex >= (int)DfxDsp::NumEffects) return;
        if (value0To10 < 0.0f) value0To10 = 0.0f;
        if (value0To10 > 10.0f) value0To10 = 10.0f;
        g_dsp->setEffectValue((DfxDsp::Effect)effectIndex, value0To10);
    }

    __declspec(dllexport) int __cdecl FxEngine_GetEqBandCount()
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_dsp) return 10;
        return g_dsp->getNumEqBands();
    }

    __declspec(dllexport) float __cdecl FxEngine_GetEqFreq(int band)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_dsp) return 0.0f;
        return g_dsp->getEqBandFrequency(band);
    }

    __declspec(dllexport) void __cdecl FxEngine_SetEqFreq(int band, float freq)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_dsp) return;
        g_dsp->setEqBandFrequency(band, freq);
    }

    __declspec(dllexport) float __cdecl FxEngine_GetEqGain(int band)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_dsp) return 0.0f;
        return g_dsp->getEqBandBoostCut(band);
    }

    __declspec(dllexport) void __cdecl FxEngine_SetEqGain(int band, float db)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_dsp) return;
        if (db < -12.0f) db = -12.0f;
        if (db > 12.0f) db = 12.0f;
        g_dsp->setEqBandBoostCut(band, db);
    }

    __declspec(dllexport) int __cdecl FxEngine_SetOutputById(const wchar_t* deviceId)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_passthru || !deviceId || !deviceId[0]) return -1;

        std::wstring target = ToLowerW(deviceId);
        auto devs = g_passthru->getSoundDevices(true);
        for (size_t i = 0; i < devs.size(); ++i)
        {
            if (!devs[i].isRealDevice) continue;
            if (ToLowerW(devs[i].pwszID) == target)
            {
                g_selectedOutputName = devs[i].deviceFriendlyName;
                if (!devs[i].isTargetedRealPlaybackDevice || !g_powerOn)
                {
                    g_passthru->setAsPlaybackDevice(devs[i]);
                }
                if (g_powerOn)
                {
                    g_passthru->mute(false);
                }
                return 0;
            }
        }
        return -2;
    }

    __declspec(dllexport) int __cdecl FxEngine_SetOutputByName(const wchar_t* friendlyName)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_passthru || !friendlyName || !friendlyName[0]) return -1;

        std::wstring target = ToLowerW(friendlyName);
        auto devs = g_passthru->getSoundDevices(true);

        // First try exact match, then substring match
        int matchIdx = -1;
        for (size_t i = 0; i < devs.size(); ++i)
        {
            if (!devs[i].isRealDevice) continue;
            std::wstring nm = ToLowerW(devs[i].deviceFriendlyName);
            if (nm == target) { matchIdx = (int)i; break; }
        }
        if (matchIdx < 0)
        {
            for (size_t i = 0; i < devs.size(); ++i)
            {
                if (!devs[i].isRealDevice) continue;
                std::wstring nm = ToLowerW(devs[i].deviceFriendlyName);
                if (nm.find(target) != std::wstring::npos || target.find(nm) != std::wstring::npos)
                {
                    matchIdx = (int)i;
                    break;
                }
            }
        }

        if (matchIdx < 0) return -2;

        const SoundDevice& dev = devs[(size_t)matchIdx];
        g_selectedOutputName = dev.deviceFriendlyName;
        if (!dev.isTargetedRealPlaybackDevice || !g_powerOn)
        {
            g_passthru->setAsPlaybackDevice(dev);
        }
        if (g_powerOn)
        {
            g_passthru->mute(false);
        }
        return 0;
    }

    __declspec(dllexport) int __cdecl FxEngine_GetSelectedOutputId(wchar_t* outId, int maxChars)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_passthru) return 0;

        auto devs = g_passthru->getSoundDevices(true);
        for (size_t i = 0; i < devs.size(); ++i)
        {
            if (devs[i].isRealDevice && devs[i].isTargetedRealPlaybackDevice)
            {
                return CopyWideString(devs[i].pwszID, outId, maxChars);
            }
        }
        return 0;
    }

    __declspec(dllexport) int __cdecl FxEngine_GetSelectedOutputName(wchar_t* outName, int maxChars)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!g_initialized || !g_passthru) return 0;

        auto devs = g_passthru->getSoundDevices(true);
        for (size_t i = 0; i < devs.size(); ++i)
        {
            if (devs[i].isRealDevice && devs[i].isTargetedRealPlaybackDevice)
            {
                g_selectedOutputName = devs[i].deviceFriendlyName;
                return CopyWideString(g_selectedOutputName, outName, maxChars);
            }
        }
        return CopyWideString(g_selectedOutputName, outName, maxChars);
    }

    __declspec(dllexport) void __cdecl FxEngine_GetSpectrum(float* outBands, int count)
    {
        std::lock_guard<std::mutex> lk(g_lock);
        if (!outBands || count <= 0) return;
        for (int i = 0; i < count; ++i) outBands[i] = 0.0f;
        if (!g_initialized || !g_dsp || !g_powerOn) return;
        g_dsp->getSpectrumBandValues(outBands, count);
    }
}
