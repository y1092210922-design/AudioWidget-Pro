# AudioWidget Pro

轻量、通透的 Windows 液态玻璃桌面音频控制台——集**多设备一键切换、分应用混音、多音源轮播控制、内置原生 FxSound 音效引擎与独家「瓦」FPS 听声辨位预设**于一体。

> 实测常驻私有内存约 **24–30 MB**，待机 CPU **< 0.2%**（任务管理器显示 0%），单文件 `.exe` 仅 **246 KB**，不依赖 Electron 或额外运行库，解压即用。

![AudioWidget Pro 多场景预览](./docs/preview-hero.png)

---

## 核心特性

### 1. Apple Liquid Glass 液态玻璃视觉
- 基于桌面壁纸像素级坐标实时折射 + GPU `BitmapCache` 缓存高斯模糊，支持 **水晶 / 液态玻璃 / 深雾** 3 种质感与「底板浓度」「磨砂模糊」独立双滑块；
- 默认 **纯晶无色（Clear Vision）** 视觉，内置 5 套克制色盘（纯晶白 / 鎏金香槟 / 祖母绿 / 勃艮第红宝 / 冰川铂蓝），同时支持自动提取壁纸主色并随换壁纸实时更新；
- 极简同心圆胶囊音量条，支持拖拽与整卡滚轮微调；Per-Monitor V2 高清 DPI 适配。

![跨壁纸自适应液态玻璃与外观实验室](./docs/preview-themes.png)

### 2. 全设备自动识别 & 独立记忆
- 自动枚举所有在线真实输出设备（有线耳机、蓝牙耳机、显示器音响、外接 DAC、笔记本外放），自动过滤虚拟声卡与重复的蓝牙 Hands-Free 通话通道；
- **每个设备独立记忆音量与音效预设**，切换耳机/音响不再互相串音量；
- 支持 1–4+ 设备自适应 2×2 磁贴布局（超过 4 个设备自动收纳进「更多设备」菜单），右键任意磁贴即可设为开机默认输出。

### 3. 内置原生调音引擎 + 独家「瓦」FPS 听声辨位预设 🎯
- 将开源 [FxSound](https://github.com/fxsound2/fxsound-app) 核心 DSP（`DfxDsp` + `AudioPassthru`）原生封装进 `FxEngine.dll`（静态链接 `/MT`，零 VC++ 运行库依赖），**无需单独安装和常驻 FxSound 客户端**；
- 内置折叠式专业精调舱：支持 **5 项声学参数**（清晰度 / 环境感 / 环绕声 / 动态 / 低音）与 **10 段拖拽/滚轮 EQ（±12dB）**；支持点击 **`+ 自定义`** 从零平直起调、原地自由命名保存 `.fac` 预设，点击 **`管理`** 即可通过右上角小 `×` 一键删除自建预设（14 套内置预设只读保护）；
- **亮点内置「瓦」FPS 听声辨位预设**（随包内置，与 13 套官方预设共 14 套）：
  - **清晰度 3.5 + 动态增益 6.4**，放大微弱环境音与细节层次；
  - **10 段 FPS 脚步特调曲线**：削减 `129 Hz (-2 dB)` / `238 Hz (-1 dB)` 减少爆炸与技能轰头，精准抬升 `444 Hz (+1 dB)` / `805 Hz (+1 dB)` / **`1.36 kHz (+3 dB)`** / **`2.52 kHz (+2 dB)`** / `4.4 kHz (+1 dB)` 突出脚步、静步切换与换弹方位，同时压低 `7.9 kHz (-1 dB)` / `12.6 kHz (-1 dB)` 柔化刺耳高音枪声；
- **完全自定义「游戏模式」& 伴侣联动启动**：点击底部 **`游戏模式 → ⚡ 瓦 ▾`** 展开液态玻璃面板，可自由定制绑定的游戏预设（含任意自建预设）、目标输出设备（自动选耳机或指定设备）、**进游自动开麦**、**进游顺手清理后台残留**，以及**联动启动任意游戏伴侣程序**（支持多选 `.exe` / 桌面快捷方式，如加速器、语音、录屏或性能工具，且伴侣程序自动豁免后台清理，退游可选保持运行或自动关闭）；开启自动联动后，检测到无畏契约 / CS2 / Apex / PUBG / 守望先锋启动即自动切入，退出自动切回默认设备。
- **跨电脑零报错降级**：在未安装虚拟声卡驱动的电脑上自动切换为纯净 Windows CoreAudio 直通模式，设备切换、分应用混音与媒体控制全部照常工作。

![内置原生 DSP 调音、独家瓦预设与游戏模式面板](./docs/preview-eq-game.png)

### 4. 多音源跟手轮播 + 实时 FFT 频谱 + 分应用混音
- **SMTC + CoreAudio 双引擎识别**：网易云音乐、抖音、B站、浏览器、播放器等多个声音源同框展示，左右拖拽切换卡片；谁出声就自动切过去，绝不在暂停时乱跳；
- **真实 10 段 FFT 声波频谱**：音频停止或全屏游戏时自动休眠降频，零空转负担；
- **迷你 EarTrumpet 分应用混音**：抽屉内直接独立调节每个软件的音量与静音状态。

### 5. 精准后台残留清理（v3.2.0 新增）⚡
- **专治“窗口关了、托盘也没了、只能在任务管理器看到的残留缓存”**：基于纯原生 Win32 API（`CreateToolhelp32Snapshot` + `EnumWindows` + `IsIconic` + `DwmGetWindowAttribute`），零 WMI / 零 UIA 依赖、普通权限零 UAC 弹窗；
- **父子进程树 + 同安装目录连坐保护**：自动识别前台可见窗口、任务栏最小化窗口及 UWP 子窗口，并将其整棵进程家族树与同目录辅助进程标记为前台活跃；同时内置系统核心、显卡/声卡驱动、输入法、代理内核与正在出声应用的免杀护栏，只揪出真正的第三方无窗残留并按软件自动合并；
- **纯手动可控，绝不背着用户乱杀**：软件只做 10 秒轻量只读巡检，点击单行 `×` 或「全清」才会结束进程，点 `🛡` 可永久加入白名单；
- **双主卡入口随心切换**：默认采用**顶栏极简圆形闪电角标**（高度 0 跳动，左键秒清、右键看详单），也可在「后台」页一键切为**按需浮现灵动条**（无残留时完全隐身，有残留才弹出提示条）。

---

## 更新日志（Changelog）

### v3.2.0（2026-12-11）
- **新增「后台」抽屉与精准后台残留清理**：纯 Win32 轻量扫描无窗第三方残留缓存，合并多进程组，支持单行强杀、一键全清与永久白名单，零 UAC 弹窗、绝不后台自动乱杀；
- **新增主卡双入口样式**：默认顶栏极简闪电数字角标，支持在「后台」页一键切换为按需浮现液态玻璃灵动条；
- **升级「游戏模式」通用联动**：新增「进游顺手清后台」开关与通用「联动启动伴侣程序」（支持选择任意 `.exe` 或 `.lnk` 快捷方式自动解引用，支持多伴侣、自动免清理、退游可选保持运行或自动关闭）；
- **交互与视觉瘦身**：游戏模式 3 组开关合并为 1 行三颗点按反转胶囊，预设区与后台列表统一换装 **macOS 3px 极细悬浮药丸滚动条**，并拦截列表滚轮冒泡防止误调主音量；
- **持续极致轻量**：新增全套能力后实测私有工作集仅 **24.5 MB**，稳态 CPU **0.1%**。

### v3.1.0（2026-12-10）
- 首次开源发布：Apple Liquid Glass 液态玻璃主卡、内置原生 `FxEngine.dll` 调音引擎（14 套内置预设含独家「瓦」FPS 听声辨位曲线）、完全自定义 `.fac` 预设与 iOS 风格管理模式、可自定义游戏模式面板与全设备自动识别。

---

## 快速使用（推荐）

前往右侧 **[Releases](../../releases)** 下载最新 `AudioWidgetPro-v3.2.0-win64-portable.zip`：

1. 解压到任意文件夹，直接双击 **`AudioWidgetPro.exe`** 即可使用（Windows 10 / 11 64 位免安装）；
2. **（可选）解锁内置音效 & 「瓦」FPS 预设**：进入 `Driver\` 文件夹，右键以管理员身份运行 `安装虚拟声卡驱动_管理员运行.bat`，完成后重启卡片即可；
3. **（可选）开机自启**：双击目录里的 `设为开机自启.bat`（无需管理员权限，再次双击即可取消）。

---

## 从源码构建

### 1. 编译 C# 主程序（Windows 自带环境，无需安装 Visual Studio）
Windows 10 / 11 自带 `.NET Framework 4.8` 编译器（`csc.exe`），克隆仓库后直接执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

产物输出至 `dist\AudioWidgetPro.exe`。

### 2. 编译原生音频引擎 `FxEngine.dll`（可选）
如需重新编译 `native\FxEngine.cpp`，准备 Visual Studio 2022 Build Tools（C++ 桌面工具集）并拉取上游源码：

```powershell
git clone --depth 1 https://github.com/fxsound2/fxsound-app.git vendor\fxsound-app
powershell -NoProfile -ExecutionPolicy Bypass -File .\native\build_fxengine.ps1
```

产物输出至 `dist\FxEngine.dll`（静态链接 `/MT`）。

---

## 目录结构

```text
AudioWidget-Pro/
├── src/                        # WPF + Win32 CoreAudio + SMTC 主程序源码 (C#)
│   ├── Program.cs              # 入口与单实例管理
│   ├── MainWindow.cs           # 液态玻璃主界面、动态设备磁贴、频谱与折叠精调舱
│   ├── CoreAudioEngine.cs      # Windows CoreAudio 设备枚举/切换/分应用混音/电平缓存
│   ├── FxSoundBridge.cs        # FxEngine.dll P/Invoke 桥接与 .fac 预设管理
│   ├── SystemIntegrations.cs   # 壁纸折射取色、SMTC 多源控制、游戏进程检测
│   ├── BackgroundHunter.cs     # 纯 Win32 后台残留精准识别、进程树保护与伴侣联动
│   ├── IconLibrary.cs          # 矢量图标库
│   ├── Models.cs               # 配置与数据模型
│   └── app.manifest            # Per-Monitor V2 DPI 清单
├── native/                     # 原生 C++ 音频引擎封装层
│   ├── FxEngine.cpp            # 封装 fxsound2/fxsound-app (DfxDsp + AudioPassthru)
│   └── build_fxengine.ps1      # MSVC 静态编译脚本
├── presets/BuiltIn/            # 13 套官方预设 + 独家「瓦」FPS 听声辨位预设 (.fac)
├── build.ps1                   # 零外部依赖一键编译脚本
├── LICENSE                     # GNU AGPL-3.0
└── THIRD_PARTY_NOTICES.md      # 第三方开源致谢声明
```

---

## 开源协议与致谢

- 本项目遵循 **[GNU AGPL-3.0](./LICENSE)** 开源协议。
- 内置 DSP 音频处理引擎（`FxEngine.dll`）与 13 套基础预设基于开源项目 **[fxsound2/fxsound-app](https://github.com/fxsound2/fxsound-app)**，详见 [THIRD_PARTY_NOTICES.md](./THIRD_PARTY_NOTICES.md)。
