# ScrcpyWinUI

一个基于 **WinUI 3** 的 Windows 桌面 Android 投屏控制台。把 [scrcpy](https://github.com/Genymobile/scrcpy) 的画面嵌入式托管到原生窗口里，在保留 scrcpy 原生键鼠操作的同时，补上中文/长文本注入、文件传输、通知透传、屏幕录制和 USB 反向网享等实用工具。

## 它解决什么问题

原生 scrcpy 的窗口是独立的 SDL 窗口，缺少一体化的设备管理工具。ScrcpyWinUI 把投屏画面作为子窗口嵌入应用，围绕它提供三页工具面板：

- **投屏**：分辨率、码率、帧率上限、旋转、编码格式/编码器选择、显示触摸点、息屏、保持唤醒、音频与麦克风透传、垂直同步（防撕裂）、开始/停止投屏、独立屏幕录制。
- **工具**：按类型自动归档的文件传输、支持中文与超长文本的输入注入、常用快捷按键、USB 反向网络共享（电脑网络 → 手机）。
- **通知**：实时读取手机通知并可同步为 Windows 系统通知。

## 核心特性

| 能力 | 说明 |
| --- | --- |
| 嵌入式投屏 | scrcpy 窗口作为子窗口嵌入 WinUI 宿主，保留原生右键返回、滚轮与键盘映射；F11 全屏仅显示画面 |
| 中文 / 长文本注入 | 通过 ADBKeyboard 的 `ADB_INPUT_B64` 广播注入，文本按 UTF-8 字节分块发送，支持中文、emoji 与数万字符长文本 |
| 音频设备容错 | 检测到 WASAPI 被其他程序独占时自动降级为静音重连，并置灰音频开关，避免投屏中断 |
| 垂直同步开关 | 通过 `SDL_RENDER_VSYNC` 环境变量控制，消除画面撕裂（默认开） |
| 独立屏幕录制 | 单独的 headless scrcpy 进程录制，不打断投屏；优雅退出确保 MP4 写入 `moov` 索引头，音频用 AAC |
| 全屏文字浮窗 | 全屏时弹出置顶小窗，输入中文后发送到手机（`Ctrl+Enter`），不抢焦点 |
| 文件传输 | 走 `adb push`，按扩展名自动分类到 `/sdcard/Documents`、`DCIM`、`Download` |
| 通知透传 | 轮询 `dumpsys notification --noredact`，增量推送新通知到界面或 Windows 通知中心 |
| USB 反向网享 | 集成 gnirehtet，手机通过 USB 借用 PC 网络上网，免 root |
| 自定义设备图标 | 按设备序列号关联自定义图标，持久化到本地应用数据目录 |
| 窗口关闭清理 | 关闭主窗口自动停止投屏、录制、网享三个子进程，不留孤儿进程 |

## 环境要求

- Windows 10 / 11（x64、x86 或 ARM64）
- 成品 Release 包已自包含 .NET / Windows App SDK 运行时与 [scrcpy](https://github.com/Genymobile/scrcpy) 5.1（`adb.exe`、`scrcpy.exe`、`scrcpy-server` 及 DLL 全部内置在 `Runtime\scrcpy\`），**无需另外安装 scrcpy 或 Windows App SDK，也不依赖任何外部安装路径**
- 手机开启 USB 调试；中文/长文本注入需要安装 [ADBKeyboard 2.0](https://github.com/senzhk/ADBKeyBoard)
- USB 反向网享首次使用需要设备允许安装并授权一次 VPN 连接

## 快速开始

1. 从 [Releases](https://github.com/Pig-man15214/ScrcpyWinUI6/releases) 下载对应平台的成品压缩包并解压（解压后可直接运行，无需安装）。
2. 双击 `ScrcpyWinUI.exe`（或 `启动.bat`）。
3. 左侧设备列表会自动刷新，选中在线设备，在「投屏」页点 **开始投屏**。
4. 投屏画面支持 scrcpy 原生操作（右键返回、滚轮、键盘输入）；F11 进入全屏。

## 从源码构建

源码仓库不包含 scrcpy 二进制（体积较大，随成品 Release 分发）。本地构建前需要先准备内置运行时：

```bat
scripts\prepare-scrcpy.bat "D:\path\to\scrcpy-win64-v5.1"
```

然后编译：

```bash
export PATH="/d/dotnet-sdk:$PATH"   # 你的 .NET SDK 所在目录
dotnet build -p:Platform=x64 -c Release
```

支持 `x86` / `x64` / `ARM64` 三个平台；`Tools\` 下的 gnirehtet 与 `Runtime\scrcpy\` 下的 scrcpy 发行包都会随构建自动复制到输出目录。

## 针对 GSI / MTK 设备的建议

部分 MTK 平台在 GSI 上硬件编码器会崩溃（如 `OMX.MTK.VIDEO.ENCODER.AVC` 抛 `IllegalStateException`），本项目默认编码器等字段为 `c2.android.avc.encoder`（软件编码）以规避。若投屏黑屏或秒断：

- 编码格式选 **H.264**，编码器填 `c2.android.avc.encoder`；也可点「读取」列出设备实际支持的编码器。
- 适当降低分辨率和帧率上限（软件编码实时性能有限，限帧后更稳）。
- 若 PC 上有播放器以 WASAPI 独占模式占用音频设备，打开音频会导致 scrcpy 退出；程序会自动关闭音频并重连，关闭独占后重新点「开始投屏」即可恢复。

## 项目结构

```
ScrcpyWinUI/
├── MainWindow.xaml / .cs        主界面与三页工具面板
├── TextOverlayWindow.xaml / .cs 全屏文字浮窗
├── NativeMethods.cs             子窗口嵌入、窗口句柄与控制台隐藏等原生调用
├── Services/
│   ├── AdbService.cs            adb 进程封装与设备发现
│   ├── ScrcpyController.cs      投屏进程参数构造、环境变量注入、音频失败降级
│   ├── RecorderController.cs    独立录制进程（优雅退出写 moov）
│   ├── TextInputService.cs      ADBKeyboard 长文本分块注入
│   ├── FileTransferService.cs   按类型归档的 adb push
│   ├── NotificationService.cs   通知增量读取
│   ├── ReverseTetherService.cs  gnirehtet USB 反向网享
│   └── IconStore.cs             设备自定义图标持久化
├── Tools/                       gnirehtet 可执行程序与 APK
├── Runtime/                     Runtime\scrcpy\ 内置 scrcpy 发行包（不入库，由 prepare-scrcpy 填充）
├── scripts/                     prepare-scrcpy.bat（构建前准备内置运行时）
└── Assets/                      图标资源
```

## 说明

- 源码仓库不含 scrcpy 二进制；成品 Release 包内置 scrcpy 5.1 并自包含运行时，解压即用。
- 更详细的调试记录与版本沿革见 `说明.txt`。
