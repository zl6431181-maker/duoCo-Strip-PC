# duoCo Strip PC (Source Code)

Windows 10/11 原生桌面蓝牙灯带控制台（基于 C# WPF + WinRT BLE + WASAPI Loopback，无需安装额外运行库）。

## 目录结构
- `src/` — 全部 C# 源代码：
  - `Program.cs` — 程序入口与 `--startup` / `--self-test` 支持
  - `MainWindow.cs` — 主界面、Antigravity 风格深色自定义标题栏、10 个记忆色块、2 步线序校准、设置分块卡片、开机自启动与壁纸管理
  - `ColorWheelControl.cs` — 彩光 / 冷暖光 / 冷光白三色环控件（支持水平镜像）
  - `AudioEngine.cs` — WASAPI Loopback 系统音频内录捕获、12 段频谱分析、11 种声音跳动模式与硬件模式自动切换
  - `BleManager.cs` — Windows WinRT BLE 扫描、最多 8 台设备并发连接与分组广播
  - `Protocol.cs` — ELK-BLEDOM / MELK `7E ... EF` 9 字节协议封包与线序映射
  - `Models.cs` — 本地 `settings.json` 持久化模型
  - `SchedulerAndTray.cs` — 后台定时任务、系统托盘与图标生成
  - `SplashIntroOverlay.cs` — 静音 4s–6s 全屏开屏视频播放器
  - `UiHelpers.cs` — 主题配色、自定义文字/强调色覆盖与通用 UI 工厂
- `assets/` — 内嵌资源（默认壁纸 `default_wallpaper.jpg`、开屏视频 `intro.mp4`、9 首内置 MP3）
- `build.ps1` — 一键编译脚本（使用系统自带 `.NET Framework 4.x csc.exe`）

## 一键重新编译
在 PowerShell 中执行：
```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -OutName "duoCo Strip PC.exe"
```
编译产物将输出到 `dist\duoCo Strip PC.exe`。
