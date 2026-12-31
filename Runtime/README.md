# Runtime

`Runtime/scrcpy/` 用于存放内置 scrcpy 官方 Windows 发行包（`scrcpy.exe`、`adb.exe`、`scrcpy-server`、`SDL3.dll`、FFmpeg DLL 等）。

- 该目录不纳入源码仓库（见 `.gitignore`），运行时由程序在 `AppContext.BaseDirectory\Runtime\scrcpy` 下直接读取，不依赖任何外部安装路径。
- 打包成品时先执行一次 `scripts\prepare-scrcpy.bat <scrcpy-win64 目录>`，再编译/发布；完整成品通过 GitHub Release 分发。
