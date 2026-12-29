# HyperStudio

![GitHub release (latest by date)](https://img.shields.io/github/v/release/DiscreteTom/HyperStudio?style=flat-square)
![Platform support](https://img.shields.io/badge/platform-windows-blue?style=flat-square)
![Built with Unity3D](https://img.shields.io/badge/Built%20with-Unity3D-lightgrey?style=flat-square)
![license](https://img.shields.io/github/license/DiscreteTom/HyperStudio?style=flat-square)

> **Note**: This is only available on Windows.

Cast your PC screens to AR glasses.

## 使用说明（本仓库定制版本 · 已定型）

> 相对原版的三处定制：姿态输入改为 **opentrack UDP**、画面改为 **以相机为球心的球面投影**、光标改为 **叠加层直接画进桌面像素**（不再使用 `TransformProvider.dll`）。

### 1. 启动

1. 打开 opentrack，输出协议选 **UDP over network**，地址 `127.0.0.1:4242`，点 **Start**（不点 Start 画面不会跟随头部转动）
2. 双击 `launch.bat`（会请求管理员权限），它依次拉起：
   - `shremdup.exe 3030` —— 屏幕采集服务（gRPC 端口 3030）
   - `cursor_overlay.exe --watch HyperStudio.exe --kill shremdup.exe` —— 光标叠加层
   - `HyperStudio.exe -screen-width 3840 -screen-height 2160`
3. 关闭 HyperStudio 时，叠加层与 shremdup 会自动退出，不需要手动清理控制台

### 2. 操作

| 操作 | 功能 |
| --- | --- |
| `Enter` | 在当前输出屏内切换全屏 |
| 按住 `Tab` | 显示操作提示 |
| 左键拖动 | 整体平移所有屏幕（每块屏的经纬增量相同，拼接关系不变） |
| 滚轮 | 相机视场角：向上变长焦（FOV 变小），向下变广角 |
| `PageUp` / `PageDown` | 同上（滚轮事件到不了窗口时的键盘兜底） |
| `Ctrl` + 滚轮 | 整体缩放：所有屏的角尺寸与角位置同步缩放，保持拼接关系（0.2~5 倍） |
| `Ctrl` + `PageUp` / `PageDown` | 同上，键盘兜底 |
| `Ctrl` + `R` | 复位：平移偏移、整体缩放、相机视场角 |
| `Ctrl` + `Shift` + `R` | 重载场景 |
| `Ctrl` + `Alt` + `←` / `→` | 轮询切换输出屏 |
| `Esc` | 退出 |

### 3. 投影模型

- 相机只做旋转、不做平动；每块被采集的屏幕按**系统显示器布局**贴到以相机为球心的球面上
- 整个布局的对角张角 = `ScreenDiagonalFov`（默认 43°），球半径 = `SphereRadius`（默认 1 m），相机视场角 = `CameraFov`（默认 20°）
- 相邻屏幕之间留 `ScreenGap` 间隙（默认 0.5°），由每块屏四边各内缩半个间隙实现
- 纬度裁剪到 ±75°，超出部分直接截断，避免万向锁与画面翻转；滚转固定为 0
- 输出屏（眼镜）默认不参与采集，避免把自身画面递归录进球面
- 布局只用**物理像素**矩形：Windows 的缩放比例（100%/125%）不影响布局，可以混用

### 4. 光标

DXGI Desktop Duplication 抓到的帧**不含 GPU 硬件光标层**，而虚拟屏（GlideX 等）反而把光标合成进画面、且不上报 `PointerShape`。所以最终方案是让光标成为桌面像素的一部分：

- `cursor_overlay.exe` 建一个 click-through 的逐像素透明窗口，把光标位图贴在指针热点处
- 任何抓屏方式都会录到它，且与桌面内容**同一帧、同一坐标系**，球面里不需要再做任何坐标换算
- 物理屏上叠加层与系统光标完全重合（相差 1 帧，快速甩动时有轻微拖影）
- 虚拟屏上会看到双层光标 —— 这是正常现象，也可用来确认叠加层是否在运行
- 任务栏、开始菜单等 shell 界面同样是置顶窗口，叠加层每 50 ms 自检一次 Z 序，被压住时把自己重新插回置顶层最前面，因此这些界面上方也看得到光标

参数：

| 参数 | 说明 |
| --- | --- |
| `--watch <exe>` | 等该进程出现，之后它退出时本程序退出 |
| `--kill <exe>` | 退出时顺便结束该进程（launch.bat 用它关掉 shremdup） |

单独运行：`cursor_overlay.exe`（不带参数就一直绘制，`Ctrl+C` 退出）。修改 `cursor_overlay.py` 后需重新打包（见第 7 节）。

### 5. config.json

所有可调项都在这里，改完直接重启程序生效（不用重新构建）。

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| `Port` | 3030 | shremdup 的 gRPC 端口 |
| `OpenTrackHost` / `OpenTrackPort` | 127.0.0.1 / 4242 | opentrack UDP 地址 |
| `OpenTrackPositionScale` | 0.01 | 位置量纲换算（相机不平动，位置当前不参与） |
| `ForceOutputDisplay` | true | 强制把窗口放到指定输出屏 |
| `OutputDisplayName` | SmartGlasses | 优先按显示器名匹配 |
| `OutputDisplayIndex` | 0 | 名称匹配失败时的兜底索引（0 = 跳过主屏取第一块非主屏） |
| `CaptureOutputDisplay` | false | 是否把输出屏也录进球面（会看到自身递归画面） |
| `SphereRadius` | 1.0 | 球面半径（米），范围 0.1~10 |
| `ScreenDiagonalFov` | 43.0 | 整个布局的对角张角（度） |
| `CameraFov` | 20.0 | 相机视场角（度），`Ctrl+R` 复位到此值 |
| `ScreenGap` | 0.5 | 相邻屏幕间隙（度） |
| `LogToFile` | false | 是否把日志写入 `log.txt`（默认关闭，改完重启生效） |
| `LogTags` | [] | 只记录指定前缀的日志，例如 `["Layout", "Display"]`；空数组 = 不过滤 |
| `ShowOnAllDesktops` | true | 窗口显示在所有虚拟桌面 |
| `AutoLookAtCamera` | true | 画面朝向相机 |
| `TipMessageTimeout` | 5.0 | 屏幕提示停留秒数 |
| `Monitors` | [] | 每屏的 `Show` 仍生效（用于排除某块屏）；球面模式下 `Position/Rotation/Scale` 不再使用 |

### 6. 已知限制

- 半径过小时（约 < 0.3 m）球面自身会缠绕，画面出现混叠，这是几何必然
- 混合分辨率按"保像素不保物理尺寸"等比映射：2400×1080 的屏在球面上比 1920×1080 宽 25%
- 缩放比例（100%/125%）不一致不影响布局，可以混用
- opentrack 必须处于 Start 状态，否则画面停留在上一帧姿态
- 光标叠加层需要与 HyperStudio 在同一桌面会话、同一权限级别下运行

### 7. 构建与调试

```bash
# Unity Player（批处理构建）
"/c/Program Files/Unity/Hub/Editor/2021.3.15f1c1/Editor/Unity.exe" -batchmode -quit \
  -projectPath "<repo>" -buildWindows64Player "<repo>/HyperStudio.exe" -logFile build.log

# 光标叠加层（改完 cursor_overlay.py 后重新打包）
python -m pip install pyinstaller
python -m PyInstaller --onefile --console --name cursor_overlay \
  --distpath . --workpath build/pyi --specpath build/pyi cursor_overlay.py
```

日志默认**不落盘**。需要排查时把 `config.json` 里的 `LogToFile` 改成 `true` 再启动，日志会写到 exe 同目录的 `log.txt`（`LogTags` 可只保留 `[Display]`、`[Layout]`、`[OpenTrack]` 这类前缀的行）；不写盘时 `Logger.Log` 仍然输出到 `Player.log`。

主要代码：

| 文件 | 职责 |
| --- | --- |
| `Assets/Scripts/OpenTrackReceiver.cs` | 后台线程接收 opentrack UDP 姿态 |
| `Assets/Scripts/XRCamera.cs` | 只写相机旋转、读取 `CameraFov` |
| `Assets/Scripts/SphereScreen.cs` | 球面网格、经纬→方向映射、±75° 裁剪 |
| `Assets/Scripts/MonitorManager.cs` | 按系统布局逐屏计算方位与弧长、整体缩放/平移 |
| `Assets/Scripts/MonitorControl.cs` | 拖动、滚轮、快捷键交互 |
| `Assets/Scripts/DisplaySetup.cs` | 输出屏选择、无边框全屏、屏切换 |
| `Assets/Scripts/Config.cs` | `config.json` 读写 |
| `Assets/HDD/Scripts/HDD_Monitor.cs` | 单屏采集与纹理（自绘光标已移除） |
| `cursor_overlay.py` | 光标叠加层（打包为 `cursor_overlay.exe`） |

## [Download](https://github.com/DiscreteTom/HyperStudio/releases)

## Features

- Auto apply your monitor layout from your system settings.
- Optionally show on all virtual desktops.
- Move or scale your screen.
- You can adapt to any AR glasses by implementing a `TransformProvider` DLL.

## How to Use

### Quick Start

First, connect your AR glasses to your PC, and make sure the project mode is extended.

Then, download the latest release from [here](https://github.com/DiscreteTom/HyperStudio/releases). Run `launch.bat`. It will ask you for administrator privilege.

> **Note**: Press `Enter` to toggle full screen mode. Hold `Tab` to show the help message.

### Advanced

First, select a `TransformProvider`, and replace the `HyperStudio_Data/Plugins/x86_64/TransformProvider.dll`.

> Known `TransformProvider`s:
>
> - [hstp-rayneo-air](https://github.com/DiscreteTom/hstp-rayneo-air)

Then, start a [shremdup](https://github.com/DiscreteTom/shremdup) (v0.1.7+) server **_with administrator privilege_** (to use shared memory across processes). The gRPC port is 3030, so you should run `shremdup.exe 3030`.

> **Note**: You can customize the port in HyperStudio's `config.json`.

Finally, start `HyperStudio.exe` **_with administrator privilege_** to run this app.

## FAQ

- Virtual monitor?
  - https://www.amyuni.com/forum/viewtopic.php?t=3030
  - https://github.com/pavlobu/deskreen/discussions/86

## For Developers

### Write Your Own Transform Provider

You can refer to [hstp-rayneo-air](https://github.com/DiscreteTom/hstp-rayneo-air).

### Related Projects

- [HyperDesktopDuplication](https://github.com/DiscreteTom/HyperDesktopDuplication)
- [shremdup](https://github.com/DiscreteTom/shremdup)
- [rusty-duplication](https://github.com/DiscreteTom/rusty-duplication)

## [CHANGELOG](https://github.com/DiscreteTom/HyperStudio/blob/main/CHANGELOG.md)
