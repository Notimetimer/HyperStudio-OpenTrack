# HyperStudio 投影方案交接文档

| 项 | 值 |
| --- | --- |
| 文档版本 | 1.0 |
| 生成日期 | 2026-12-29 |
| 来源工程 | `d:\3_Machine_Learning_in_Python\HyperStudio-main`（以下称"本项目"） |
| 来源工程状态 | 显示方案已冻结，不再改动；可运行、可打包 |
| 读者 | 下一个项目（新建 Unity 工程）的开发者 / AI Agent |
| 目的 | 让下一个项目不必重新摸索：直接拿到计算逻辑、接口约定、踩坑结论，以及新方案（二维矩形盒 → 整体投影球面）的完整规格 |

---

## 0. 这份文档怎么用

1. 先读第 1 节拿到结论，再读第 5 节（新方案规格），这两节决定"要做什么"。
2. 第 3、4 节是"能直接抄"的部分：公式、字段、协议、坐标约定，逐条对应本项目源码位置。
3. 第 7 节是踩坑清单，**每一条都是本项目付出过调试代价换来的结论**，建议在动手前看完，能省掉大量返工。
4. 第 8 节是如何把工程打包成可分发目录（已有一套验证过的做法）。
5. 第 10 节是文件索引，第 11 节是建议的开工顺序。

术语约定：

- **输出屏**：运行 HyperStudio 窗口的那块屏（本项目里是 AR 眼镜 `SmartGlasses`，1920×1080）。它不参与录制，否则会递归录到自己。
- **被录屏 / 虚拟屏**：除输出屏以外的所有显示器，它们的桌面被录下来贴到投影球面上。
- **布局包围盒**：所有被录屏在 Windows 虚拟桌面坐标系里的并集矩形。
- **球面片**：以相机为球心、把一块矩形区域贴上去的曲面网格。

---

## 1. 结论速览

- 本项目用**逐屏独立的球面片**：每块被录屏各自生成一个 mesh，各自算经纬度和弧长，相邻屏之间按 `ScreenGap`（默认 0.5°）内缩，因此屏间必然留有缝隙，且每块屏的边缘曲率中心不同，拼起来不连续。这是方案层面的限制，不是参数没调好。
- 新项目改用**先二维、后投影**：先把所有被录屏按真实像素矩形摆进一张二维画布（"矩形盒"），画布底色纯黑、材质完全不受光；再把这张画布整体映射到**一个**球面片上。所有屏共用一个映射函数，因此相邻屏天然像素级连续，缝隙由纯黑画布填充而不是由几何留白。
- 计算逻辑（布局比例、经纬度公式、纹理坐标、姿态融合、交互）几乎全部可复用，真正要重写的只有"几何与材质"这一层。
- 采集、光标、录屏服务（`shremdup.exe`）完全可以原样沿用，接口见第 4 节。

---

## 2. 本项目的显示方案（已冻结，仅供理解）

### 2.1 架构

```mermaid
flowchart LR
  subgraph 外部进程
    OT[opentrack<br/>UDP 4242]
    SR[shremdup.exe<br/>gRPC 3030]
    CO[cursor_overlay.exe<br/>click-through 叠加光标]
  end
  subgraph Unity 主程序
    APP[App<br/>日志/热键/窗口属性]
    DS[DisplaySetup<br/>选输出屏 + Win32 无边框全屏]
    HM[HDD_Manager<br/>信道 + 显示器列表]
    MM[MonitorManager<br/>布局计算]
    MON[HDD_Monitor<br/>每屏采集 + 纹理]
    SS[SphereScreen<br/>球面片网格]
    XC[XRCamera<br/>读取姿态并只旋转]
    MC[MonitorControl<br/>拖拽/滚轮/复位]
  end
  OT -->|6×double UDP| XC
  SR -->|gRPC 请求/响应| HM
  SR -->|共享内存 BGRA32| MON
  CO -->|画进桌面像素| SR
  DS -->|输出屏矩形| MM
  APP --> DS
  HM -->|Monitors 列表| MM
  MM -->|yaw/pitch/arc| MON
  MON --> SS
  XC -->|相机朝向| SS
  MC -->|偏移/缩放| SS
```

### 2.2 模块职责

| 模块 | 文件 | 职责 |
| --- | --- | --- |
| `App` | `Assets/Scripts/App.cs` | 入口；可选落盘日志；`ShowOnAllDesktops`；全局热键 |
| `DisplaySetup` | `Assets/Scripts/DisplaySetup.cs` | 枚举显示器、选出输出屏、用 Win32 做无边框全屏、输出屏变化事件 |
| `Win32` | `Assets/Scripts/DLL/Win32.cs` | P/Invoke 封装：显示器枚举、窗口样式、光标、窗口矩形 |
| `HDD_Manager` | `Assets/HDD/Scripts/HDD_Manager.cs` | gRPC 信道、`Restart`/`ListDisplays`、按 id 创建 monitor |
| `HDD_Monitor` | `Assets/HDD/Scripts/HDD_Monitor.cs` | 每屏：共享内存映射、常驻采集循环、纹理上传 |
| `DesktopRenderer` | `Assets/HDD/Scripts/DesktopRenderer.cs` | 仅维护 `visible`（`OnBecameVisible/Invisible`），用于可见性调度 |
| `MonitorManager` | `Assets/Scripts/MonitorManager.cs` | 逐屏计算经纬度与弧长，创建 monitor；整体缩放/平移/复位 |
| `SphereScreen` | `Assets/Scripts/SphereScreen.cs` | 球面片 mesh 生成、方向换算、命中测试、缩放与拖拽偏移 |
| `XRCamera` | `Assets/Scripts/XRCamera.cs` | 把 opentrack 姿态写到相机（**只用旋转**） |
| `OpenTrackReceiver` | `Assets/Scripts/OpenTrackReceiver.cs` | UDP 收包、解析、线程安全暴露最新姿态 |
| `MonitorControl` | `Assets/Scripts/MonitorControl.cs` | 全局光标拖拽、滚轮调 FOV、`Ctrl+滚轮` 整体缩放、`Ctrl+R` 复位、悬停高亮 |
| `Config` | `Assets/Scripts/Config.cs` | `config.json` 读写与缺字段兼容 |
| 着色器/材质 | `Assets/HDD/Shaders/DesktopUnlit.shader`、`Assets/HDD/Materials/DesktopUnlit.mat` | 无光照、无反射、无阴影，颜色与源像素 1:1 |

### 2.3 运行时启动顺序

```mermaid
sequenceDiagram
  participant B as launch.bat
  participant S as shremdup.exe
  participant C as cursor_overlay.exe
  participant H as HyperStudio.exe
  B->>S: start shremdup.exe 3030
  B->>C: start cursor_overlay.exe --watch HyperStudio.exe --kill shremdup.exe
  B->>H: start HyperStudio.exe -screen-width 3840 -screen-height 2160
  H->>H: App.Awake（读 config、可选日志、窗口属性）
  H->>H: DisplaySetup.Awake（选输出屏、无边框全屏）
  H->>S: HDD_Manager.Refresh（Restart + ListDisplays）
  H->>H: 触发事件 hdd.manager.initialized
  H->>H: MonitorManager.Rebuild（逐屏算布局 + CreateMonitor）
  H->>S: 每屏 CreateCapture（建共享内存）
  loop 每屏常驻循环
    H->>S: TakeCapture（等待新帧）
    S-->>H: DesktopUpdated + 共享内存已更新
    H->>H: LoadRawTextureData + Apply
  end
  H->>H: 退出时 DestroyMonitor → DeleteCapture
  C->>C: 发现 HyperStudio 退出 → 杀 shremdup → 自身退出
```

---

## 3. 现有计算逻辑（可直接复用）

### 3.1 显示器枚举与输出屏选择

枚举用 `EnumDisplayMonitors` + `GetMonitorInfo`(`MONITORINFOEX`)，拿到 `szDevice`（如 `\\.\DISPLAY1`）、`rcMonitor`（物理像素矩形，虚拟桌面坐标，原点在左上角、Y 轴向下）、`primary` 标志。

选输出屏优先级（`DisplaySetup.SelectMonitor`）：

1. `ForceOutputDisplay=false` → 直接用"窗口当前所在屏"；
2. 配置 `OutputDisplayName` 做**不区分大小写的子串匹配**（默认 `SmartGlasses`）；
3. 若系统正好两块屏 → 选**非主屏**（眼镜通常是扩展屏，避免依赖 Windows 的 1/2 编号）；
4. 配置 `OutputDisplayIndex`；
5. 兜底：窗口当前所在屏。

已知事实：本项目机器上虚拟屏驱动会新增很多伪显示器（`GlideX Graphics Adapter`、`OrayIddDriver`、`Parsec`、`Todesk`、`GameViewer`、`LuminonCore` 等），名字匹配比索引可靠。

排除自身：`DisplaySetup.IsOutputDisplay(left,top,right,bottom)` 用**重叠面积 ≥ 一半**判断，而不是精确相等——因为无边框全屏后的窗口矩形与显示器矩形可能差 1px。

### 3.2 采集管线

- `HDD_Manager.Awake` 建 `Grpc.Core.Channel("localhost:3030")`，并生成共享内存名字前缀 `Global\HDD-<DateTime.Now.Ticks>`（**每次启动都不同**，所以进程强杀后不会残留冲突）。
- 每屏 `CreateCapture` 后 `OpenFileMapping` + `MapViewOfFile`，映射大小为 `PixelWidth * PixelHeight * 4`（BGRA32）。
- **常驻采集循环**（本项目最后一处性能改动，勿退回旧写法）：`CaptureLoop` 里 `await TakeCapture()` 一结束立刻发下一次，让 16.6ms 的 gRPC 往返与 Unity 渲染重叠。旧写法是"每帧 `Update` 里发一次"，导致周期 = 往返 + 一帧 = 33ms，实测只有 30fps；改成循环后实测 60fps。
- 桌面静止时 duplication 不产生新帧、请求立即返回，循环里加了 `if (elapsed < 2ms) await Task.Delay(2)` 防止空转。
- 纹理：`new Texture2D(w, h, TextureFormat.BGRA32, false)` + `LoadRawTextureData(address, size)` + `Apply()`。
- 竖屏处理：`rotation` 为 2/4 时宽高互换后再建纹理。

### 3.3 布局计算（本项目核心公式）

`MonitorManager.RebuildRoutine` 两遍扫描：

**第一遍**：筛出被录屏（跳过隐藏屏与输出屏），求布局包围盒

```
W = maxRight - minLeft
H = maxBottom - minTop
aspect = W / H
```

**统一比例**（整个布局的对角张角 = `ScreenDiagonalFov`，默认 43°）：

```
layoutArcWidth  = R * (fovDeg * π/180) / sqrt(1 + 1/aspect²)     // 米
metersPerPixel  = layoutArcWidth / W
layoutCenterX   = (minLeft + maxRight) / 2
layoutCenterY   = (minTop  + maxBottom) / 2
inset           = R * (gapDeg/2) * π/180                          // 米，每边内缩半个间隙
```

**第二遍**：逐屏

```
yaw_i   = (cx_i - layoutCenterX) * metersPerPixel / R * (180/π)
pitch_i = (layoutCenterY - cy_i) * metersPerPixel / R * (180/π)   // 屏幕 Y 向下、球面俯仰向上，故取反
arcW_i  = (Right_i - Left_i)     * metersPerPixel - 2*inset
arcH_i  = (Bottom_i - Top_i)     * metersPerPixel - 2*inset
```

注意：`inset` 用的 `gapDeg` 是**角度**，但它被当作**米**乘进了弧长里（`R * gapDeg * π/180` 是米，没错），所以间隙随半径同比缩放——这个写法是对的，但含义要理解清楚：`ScreenGap` 是"每个方向上的总间隙角"，不是米。

**坐标约定汇总**（跨模块最容易搞错的地方，务必统一）：

| 概念 | 方向 | 说明 |
| --- | --- | --- |
| 桌面矩形 | Y 轴向下 | `rcMonitor` / `DisplayInfo.Top<Bottom` |
| 球面纬度高 | 向上为正 | 所以 `pitch = -(cy - centerY) * k` |
| 纹理 v | 向上为正 | Unity `Texture2D` 的 v=0 在底边，故 `v = 1 - t`（t 为自上而下的归一化行号） |
| yaw | 绕上方向右为正 | `Quaternion.AngleAxis(a, up)` |
| pitch | 抬头为正 | 代码里 `AngleAxis(-bDeg, right)`，负号抵消 Unity 绕 X 正旋转朝下 |

### 3.4 球面片几何

`SphereScreen` 关键点：

- 只有 `yaw`（经度）、`pitch`（纬度）、`radius`、`arcWidth/arcHeight`；**滚转恒为 0**，纬度裁剪到 ±75°（防万向锁）。
- 布局量分三层，便于"整体缩放不破坏拼接关系"：
  - `baseYaw/basePitch/baseArcWidth/baseArcHeight`（由布局算出的基准）
  - `dragYaw/dragPitch`（用户拖拽偏移）
  - `zoom`（整体缩放，同时作用于角度与弧长）
  - 最终：`yaw = baseYaw*zoom + dragYaw`，`pitch = Clamp(basePitch*zoom + dragPitch, ±75)`，`arc = baseArc * zoom`
- 方向函数（`Direction`）：

```
aDeg = (u - 0.5) * (arcWidth / R) * (180/π)     // 水平偏移角
bDeg = (v - 0.5) * (arcHeight / R) * (180/π)    // 垂直偏移角
先按 uvRotation（显示器物理旋转角）把 (aDeg,bDeg) 旋到面板自身坐标
dir = centerRotation * (AngleAxis(a2, up) * (AngleAxis(-b2, right) * forward))
```

- mesh 生成：`SEG_X=48`、`SEG_Y=27` 的规则网格，顶点 = `sphereCenter + dir * R`，法线朝球心（`-dir`），UV 直接用 `(u,v)`；两个三角形一个格子的绕序要保证从球心看是正面（配合 `Cull Off` 就不会因绕序出错而消失）。
- 拾取：`ContainsDirection` 是 `Direction` 的逆运算——把方向转回中心坐标系，求出 `aDeg/bDeg`，撤销 `uvRotation`，再与半张角比较。

### 3.5 头部姿态

`opentrack` 的 "UDP over network" 每包 **6 个小端 double（48 字节）**：

| 偏移 | 含义 | 单位 |
| --- | --- | --- |
| 0 / 8 / 16 | x / y / z | 厘米 |
| 24 / 32 / 40 | yaw / pitch / roll | 度 |

处理要点：

- 位置乘 `OpenTrackPositionScale`（默认 0.01，厘米→米），但 **`XRCamera` 不使用位置**：相机只旋转、不平移（这是本项目的明确设计决定，平移会让球面相对头部滑动，产生"画面跟着头跑"的错觉）。
- Unity 欧拉序为 `(x=pitch, y=yaw, z=roll)`，且 opentrack 的 pitch 正值朝上而 Unity 绕 X 正旋转朝下，故 `Quaternion.Euler(-pitch, yaw, roll)`。
- 后台线程只做数学、不打印日志（`logMessageReceived` 收不到后台线程日志），错误信息交主线程 `Update` 输出。
- `Ctrl+R` 记录当前姿态为新的零点（`rotationOffset`）。
- 若 opentrack 未点 Start（没有数据），相机保持初始朝向——这是"画面不动"的常见原因，排查时先看有没有 `[OpenTrack] receiving pose`。

### 3.6 交互

| 操作 | 行为 | 实现要点 |
| --- | --- | --- |
| 左键拖动 | 所有屏的经纬度同步偏移 | 用 Win32 全局光标 `GetCursorPos` 而不是 Unity 鼠标事件（窗口在眼镜屏、鼠标在电脑屏）；位移像素 × (`半张角 / Screen.width`) |
| 滚轮 | 相机 FOV 变化（10°~120°） | `fieldOfView *= (1 - scroll*0.5)` |
| `Ctrl+滚轮` / `Ctrl+PageUp/PageDown` | 整体缩放（所有屏角尺寸与角位置同比） | `SetLayoutZoom(zoom * (1 + scroll*0.5))`，zoom 限幅 0.2~5 |
| `Ctrl+R` | 复位拖拽/缩放/相机 FOV | `MonitorManager.ResetLayout()` |
| `Ctrl+Shift+R` | 重载场景 | `SceneManager.LoadScene` |
| `Ctrl+Alt+←/→` | 切换输出屏 | `DisplaySetup.CycleOutputDisplay`，切完触发重建 |
| `Ctrl+F` | 切换 `AutoLookAtCamera` | 提示条显示状态 |
| `Ctrl+S` | 保存显示器显示状态到 config | 会重写 `config.json` 的 `Monitors` |
| `Enter` | 全屏/窗口切换（始终在输出屏内） | `DisplaySetup.ToggleFullScreen`，**不要用 `Screen.fullScreen`**（见 7.1） |
| `Esc` | 退出 | |

### 3.7 光标

**本项目最终方案：不在 Unity 里画光标**，而是由 `cursor_overlay.exe` 把系统光标位图直接画进桌面像素。理由与实现见 7.3。

关键结论（下一个项目若沿用，注意这几点）：

- 用 `WS_EX_LAYERED | WS_EX_TRANSPARENT | SWP_NOACTIVATE` 的逐像素 alpha 分层窗口，`UpdateLayeredWindow` 提交；
- **不要**设 `WDA_EXCLUDEFROMCAPTURE`，否则录屏会把它排除掉；
- 光标位图要自己从 `hbmColor`/`hbmMask` 解码（`DrawIconEx` 写 32 位 DIB 时不写 alpha，会导致完全透明看不见）；
- 提交前做**预乘 alpha**（`rgb * a / 255`），否则边缘发白；
- 任务栏/开始菜单也是 topmost，需要周期性检查"上方第一个**可见**窗口"并 `SetWindowPos(HWND_TOPMOST)` 抢回；只判断 `GetWindow(GW_HWNDPREV)` 非零会被一堆隐藏 IME 窗口误触发，变成每 50ms 空抢一次；
- 左键按下瞬间额外抢一次（点任务栏按钮会触发 shell 激活置顶）；
- 虚拟屏（GlideX 等）会把光标自己合成进画面，叠加层会让它变成两层——本项目认为"两层"反而是有用的自检信号，故保留。

---

## 4. 接口清单

### 4.1 gRPC（`shremdup.exe`，默认 `localhost:3030`，明文）

服务名 `Shremdup.Shremdup`，6 个一元方法：

| 方法 | 请求 | 响应 | 说明 |
| --- | --- | --- | --- |
| `Restart` | `RestartRequest {}` | `RestartReply {}` | 重启采集服务、重置内部状态 |
| `ListDisplays` | `ListDisplaysRequest {}` | `ListDisplaysReply { repeated DisplayInfo Infos }` | 枚举显示器 |
| `GetDisplay` | `GetDisplayRequest { uint Id }` | `GetDisplayReply { DisplayInfo Info }` | 取单块屏信息 |
| `CreateCapture` | `CreateCaptureRequest { uint Id, string Name, bool Open }` | `CreateCaptureReply {}` | 建共享内存段，`Name` 即段名 |
| `DeleteCapture` | `DeleteCaptureRequest { uint Id }` | `DeleteCaptureReply {}` | 删除采集（销毁屏时必须调用） |
| `TakeCapture` | `TakeCaptureRequest { uint Id }` | `TakeCaptureReply` | 取下一帧 |

`DisplayInfo`：

| 字段 | 类型 | 含义 |
| --- | --- | --- |
| `Bottom` / `Top` / `Left` / `Right` | int32 | 虚拟桌面坐标矩形（Y 向下） |
| `Name` | string | 设备名，如 `\\.\DISPLAY2` |
| `Rotation` | int32 | 1/3 为横屏，2/4 为竖屏 |
| `PixelWidth` / `PixelHeight` | uint32 | 物理像素尺寸 |
| `IsPrimary` | bool | 是否主显示器 |

`TakeCaptureReply`：

| 字段 | 类型 | 含义 |
| --- | --- | --- |
| `DesktopUpdated` | bool | 本次是否有新桌面帧（无变化时为 false，**不要**据此认为采集卡住） |
| `PointerPosition` | `PointerPosition { bool Visible, int32 X, int32 Y }` | 指针位置（**物理屏才有**） |
| `PointerShape` | `PointerShape { uint32 ShapeType, Width, Height, Pitch, bytes Data }` | 光标形状（**物理屏才有**） |

`ShapeType` 对应 DXGI：1=`MONOCHROME`（高度是 `Height/2`）、2=`COLOR`（ARGB）、4=`MASKED_COLOR`（需与桌面像素异或）。

> **重要经验**：虚拟显示器（GlideX/IDD）不发 `PointerShape` 也不发 `PointerPosition`，因为它把光标直接合成进了桌面帧。所以"靠 gRPC 光标字段在虚拟屏上画光标"是行不通的——这是本项目最终改成像素级叠加层的直接原因。

### 4.2 共享内存

| 项 | 约定 |
| --- | --- |
| 段名 | `Global\HDD-<ticks>-<id>`，`ticks` 为 `DateTime.Now.Ticks`，每次启动新值 |
| 大小 | `PixelWidth * PixelHeight * 4` |
| 像素格式 | BGRA32，行优先，自上而下（与 DXGI 输出一致） |
| 写入方 | `shremdup.exe`（在 `TakeCapture` 返回前写好） |
| 读取方 | Unity：`OpenFileMapping` + `MapViewOfFile` + `LoadRawTextureData` |
| 生命周期 | `CreateCapture` 建立，`DeleteCapture` 释放；Unity 侧还需 `UnmapViewOfFile` + `CloseHandle` |

### 4.3 opentrack UDP

见 3.5：`127.0.0.1:4242`，每包 6 个小端 double（x,y,z,yaw,pitch,roll），48 字节。

### 4.4 `config.json`

代码用相对路径读取（`File.ReadAllText("config.json")`），**必须与 exe 同目录**。缺字段会自动补默认值并回写。

| 字段 | 默认 | 含义 |
| --- | --- | --- |
| `ShowOnAllDesktops` | true | 窗口显示在所有虚拟桌面（`WS_EX_TOOLWINDOW`） |
| `AutoLookAtCamera` | true | 屏是否自动朝向相机 |
| `TipMessageTimeout` | 5.0 | 提示条显示秒数 |
| `Port` | 3030 | shremdup gRPC 端口 |
| `OpenTrackHost` / `OpenTrackPort` | 127.0.0.1 / 4242 | 姿态 UDP 端点 |
| `OpenTrackPositionScale` | 0.01 | 厘米→米 |
| `ForceOutputDisplay` | true | 是否强制选输出屏 |
| `OutputDisplayName` | SmartGlasses | 输出屏名字子串 |
| `OutputDisplayIndex` | 0 | 名字匹配失败时的序号兜底 |
| `CaptureOutputDisplay` | false | 是否把输出屏也录进去（会递归看到自己） |
| `SphereRadius` | 1.0 | 球面半径（米） |
| `ScreenDiagonalFov` | 43.0 | 整个布局的对角张角（度） |
| `CameraFov` | 20.0 | 相机视场角（度） |
| `ScreenGap` | 0.5 | 相邻屏间总间隙（**度**） |
| `LogToFile` | false | 是否写 `log.txt` |
| `LogTags` | `[]` | 非空时只写包含 `[Tag]` 的日志 |
| `Monitors` | `[]` | 每屏的 Show/Position/Rotation/Scale（按 `Ctrl+S` 保存） |

### 4.5 外部进程约定

| 程序 | 参数 | 作用 |
| --- | --- | --- |
| `shremdup.exe` | `3030` | 录屏服务，gRPC 端口；**必须先于主程序启动**，否则 `Refresh` 报 `RpcException: Status(StatusCode="Unavailable")`，且一个屏都建不出来（表现为 Unity 里空白、连壁纸都没有） |
| `cursor_overlay.exe` | `--watch <进程名>`、`--kill <进程名>` | 叠加光标；跟随主程序生命周期，退出时顺带杀掉 `shremdup.exe` |
| `HyperStudio.exe` | `-screen-width 3840 -screen-height 2160` | Unity 自带参数，用于提高窗口分辨率 |

---

## 5. 新方案：二维矩形盒 → 整体投影球面

### 5.1 为什么要改（现方案的三个结构性问题）

1. **逐屏独立球面片必然不连续**：每块屏用自己的 `yaw/pitch` 做曲率中心，两块屏的边界虽然角度上相邻，但曲面法线方向与网格细分不同，放大看边缘会错位；而且要实现"无缝"必须让 `ScreenGap=0`，而 `ScreenGap=0` 时两片球面在边界上会**重叠**（各自按自己的中心弯曲），出现 Z 冲突或亮边。
2. **缝隙是"几何留白"**：现在屏间 0.5° 的缝是**没有东西**的（直接看到背景），一旦背景不是纯黑（例如光照、环境反射、默认材质白），就会看到一条亮缝，甚至整片白。
3. **白块的根因是"缺省即白"**：本项目历史上的白屏/白块，全部来自"对象存在但贴图/材质未就绪"（默认为白色 + 默认 1 米尺寸）。在逐屏几何里，这种缺省状态出现的位置和形状都不可控。

新方案把这三个问题**一次性从结构上消掉**：只有一张画布、一个映射、一套材质。屏间区域永远是被显式清成纯黑的像素，缺省状态也是黑，不再可能是白。

### 5.2 几何定义（核心规格）

#### 第一步：二维布局画布（矩形盒）

```
W = maxRight - minLeft        // 只统计被录屏（排除输出屏）
H = maxBottom - minTop
```

画布像素尺寸 = `W × H`（1:1，不缩放、不取整到 2 的幂，除非显式降采样）。

每块被录屏 `i` 在画布中的位置（像素）：

```
x0_i = Left_i - minLeft,  x1_i = Right_i  - minLeft
y0_i = Top_i  - minTop,   y1_i = Bottom_i - minTop
```

画布初始化：整张清成**纯黑 (0,0,0,1)**。此后每帧把每块屏的最新帧**原样拷贝**到它自己的矩形区域，不写入任何其它内容。

> 关键：这里**不要**再内缩 `ScreenGap`。屏间是否留缝由"是否保留 `ScreenGap` > 0"决定；如果保留，就按像素在画布里留出黑边（`gapPx = R * (gapDeg/2) * π/180 / metersPerPixel`），这块黑边就是"矩形盒的边框"。因为它是纯黑且不受光，看上去是"屏之间有一条黑边"，而不是"漏光"。

#### 第二步：画布整体映射到一个球面片

归一化画布坐标（`s` 向右、`t` 向下，`s,t ∈ [0,1]`）：

```
s = x / W
t = y / H
```

统一比例（与 3.3 完全相同，保证"整个布局对角张角 = ScreenDiagonalFov"）：

```
aspect          = W / H
layoutArcWidth  = R * (fovDeg * π/180) / sqrt(1 + 1/aspect²)     // 米
layoutArcHeight = layoutArcWidth / aspect
```

方向（与 `SphereScreen.Direction` 同一套约定，只是把"屏内 u,v"换成"画布 s,t"）：

```
aDeg = (s - 0.5) * (layoutArcWidth  / R) * (180/π)      // 水平偏移角
bDeg = (0.5 - t) * (layoutArcHeight / R) * (180/π)      // 垂直偏移角（t 向下，故用 0.5 - t）
dir  = centerRotation * (AngleAxis(aDeg, up) * (AngleAxis(-bDeg, right) * forward))
```

顶点 = `sphereCenter + dir * R`，法线 `-dir`，UV = `(s, v)`，其中 `v = 1 - t`（Unity 纹理 v 向上）。

#### 与现方案的等价性验证

- 当只有一块屏时：`s,t` 就退化成该屏的 `u,v`，`layoutArcWidth/Height` 等于该屏弧长，结果与现方案**完全一致**——所以这个改法是平滑的推广，不是推倒重来。
- 多屏时：相邻屏在画布上是**像素相邻**，在球面上也是**同一映射下的相邻弧段**，因此边界完全重合、无缝隙、无重叠，这是现方案做不到的。
- 校验：`s=0,t=0` 与 `s=1,t=1` 之间的水平角差 = `layoutArcWidth/R`，垂直角差 = `layoutArcHeight/R`，对角弧长 = `R * fovDeg * π/180`。

#### 网格细分

不要再按"每屏 48×27"给，而按**角度分辨率**给整张画布：

```
SEG_X = ceil(总水平角度 / 1.0°)      // 1°/格，43° 约 43 格
SEG_Y = ceil(总垂直角度 / 1.0°)
```

更密的网格不会让画面更准（曲线本身是解析的），只影响 silhouette 的平滑度；1°/格 足够。

#### 相机与纬度限制

- 相机 `fieldOfView` 默认 20°，只看到整个布局中间约 20°/43° 的区域，靠转头看边缘。
- 纬度限制改为对**整张画布**成立：要求 `(layoutArcHeight/2/R)*(180/π) ≤ 75°`。当前参数（43° 对角、常规宽高比）远小于该上限，无需裁剪；**不要**再对每屏做 ±75° 裁剪，那会在多屏拼接处引入不一致。

### 5.3 三条实现路径（新 Unity 项目里三选一）

**路径 A：纹理图集（最贴合"矩形盒"的字面形态，推荐）**

- 建 `RenderTexture`（或带 GPU 写的 `Texture2D`）尺寸 `W × H`，格式 `B8G8R8A8_UNorm`，`filterMode=Bilinear`；
- 创建时清成纯黑；此后每帧对每块屏 `Graphics.CopyTexture(srcScreenTex, dstAtlas, srcElement, dstElement, srcW, srcH, dstX, dstY)` —— **GPU 内拷贝**，不经过 CPU，1920×1080 约 0.1ms 级；
- 整个布局只有一块 mesh + 一个 `DesktopUnlit` 材质，采样这张图集；
- 优点：与"先合成矩形盒、再整体投影"一一对应；单一材质、单一 draw call；黑色边框天然正确。
- 风险：`CopyTexture` 要求源/目标格式兼容；若报格式不支持，退到路径 B。

```mermaid
flowchart LR
  A1[屏 0 纹理 1920x1080] -->|Graphics.CopyTexture| AT[图集 RenderTexture W×H<br/>清成纯黑]
  A2[屏 1 纹理 2400x1080] -->|Graphics.CopyTexture| AT
  A3[屏 n 纹理] -->|Graphics.CopyTexture| AT
  AT --> M[单个球面片 mesh<br/>UV = 画布归一化坐标]
  M --> C[相机 + 头部姿态]
```

**路径 B：共享映射的多子网格（零风险等价实现）**

- 保持每屏各自一张纹理、各自一个 mesh（甚至各自的材质）；
- 但**几何与 UV 全部由 5.2 的全局公式生成**（即每屏只是画布中的一个子矩形，映射函数相同）；
- 额外加一块覆盖整个画布、材质纯黑的底片（同一映射），就得到"黑底 + 屏窗"的效果；
- 优点：不需要 `CopyTexture`，不涉及格式兼容；draw call 只有 2~4 个，对 AR 眼镜毫无压力；
- 缺点：黑底与屏窗是否严丝合缝取决于两套 mesh 的细分是否一致——**务必用同一套 SEG 参数与同一映射函数**，或者干脆让底片比画布大 1~2 像素等效角度。

**路径 C：CPU 合成一张 Texture2D（不推荐）**

- 每帧 `Marshal.Copy` 每屏数据到一张大 `Texture2D` 再 `Apply()`；
- 4320×1080 的图集每帧约 18MB 上传，60fps 约 1.1GB/s，纯浪费——本项目已实测"单屏 8.3MB 上传只要 0.8ms"，但**多屏合成后是全量上传**，与路径 A 的增量拷贝不在一个量级。除非要录像/截图存档，否则不要走这条。

### 5.4 为什么不会再出现白块/白缝

| 历史故障 | 现方案成因 | 新方案为何不会发生 |
| --- | --- | --- |
| 光标 1 米大白块 | `MouseRenderer` 四边形默认 1 米、材质无贴图 → 白色 | 新方案不画光标（沿用 `cursor_overlay.exe`）；若仍要画，一律用"未就绪就隐藏 + 0.01 米"的兜底 |
| 屏间亮缝 | 缝隙是几何留白，看到的是背景/光照/环境反射 | 缝隙是画布里的**显式黑像素**，且材质 `Lighting Off`，不可能被点亮 |
| 整屏白 | Unity `Screen.fullScreen` 导致 Present 停摆 | 沿用 Win32 无边框全屏（见 7.1） |
| 虚拟屏整块白 | 虚拟屏不发 `PointerShape`，贴图为空 → 默认白 | 画布底色为黑；任何未写入区域恒为黑 |

### 5.5 渲染与采样细节

- 材质：沿用 `HyperStudio/DesktopUnlit`（`Assets/HDD/Shaders/DesktopUnlit.shader`）：`Lighting Off`、`Cull Off`、`ZWrite On`、`ZTest LEqual`、`Fallback Off`，只做 `tex2D(_MainTex, uv) * _Color`。
- **场景里不要留任何 Light**（本项目已删掉 `Directional Light`），并确保屏的 `castShadows/receiveShadows` 为 0、`lightProbeUsage/reflectionProbeUsage` 为 0。
- 保留 `_Color`：本项目用它做悬停呼吸高亮（`Color.Lerp(white, gray, PingPong)`）。若不需要该反馈，可退化为 `Unlit/Texture`。
- 采样：`filterMode=Bilinear`、`mipChain=false`。缩小观看（FOV 小、屏像素多）时会有摩尔纹，若介意可开 mipmap + trilinear，代价是锐度下降。
- 抗锯齿：本项目用 Unity 默认设置；AR 眼镜 1:1 像素输出时 MSAA 意义不大，反而可能引入边缘发灰。

### 5.6 待确认（下一个项目开工前需与需求方确认）

1. "矩形盒"是否需要**立体厚度**（3D 盒体、屏幕嵌在盒子里）还是只要**平面画布**。若需要厚度，在 5.2 的平面画布外再建一个略大的黑色盒体（`BoxCollider` 不需要，只要 mesh），盒体材质同样 `Unlit` 纯黑。
2. `ScreenGap` 是否保留。纯二维画布下"无缝"是最自然的状态；若希望屏间有可视黑边，建议按像素留边（见 5.2 第一步）而不是靠几何间隙。
3. 是否需要"窗口/边框"视觉（例如给每块屏加一圈 1px 深灰描边），如有，直接画进画布即可，无需几何改动。
4. 混合 DPI 场景是否要求"物理尺寸等比"。现方案（含新方案）是**保像素不保物理尺寸**：像素多的屏在球面上张角更大。若要按物理尺寸等比，需在画布里按 `dpi/96` 折算每屏的布局宽度，属于可选增强。

---

## 6. 复用 / 重写清单（新 Unity 工程）

| 模块 | 结论 | 说明 |
| --- | --- | --- |
| `Win32.cs`（显示器枚举/窗口/光标 P/Invoke） | **原样复制** | 与引擎无关，已验证 |
| `DisplaySetup.cs`（选输出屏 + 无边框全屏 + 输出屏排除） | **原样复制** | 强烈建议保留，7.1 的坑都在这 |
| `HDD_Manager.cs` / `HDD_Monitor.cs`（gRPC + 共享内存 + 采集循环） | **原样复制**，仅删掉光标相关分支 | 采集循环的"常驻 + 2ms 兜底"是性能关键 |
| `Shremdup.cs` / `ShremdupGrpc.cs`（protobuf 生成代码） | **原样复制** | 与 `shremdup.exe` 版本绑定，不要重新生成 |
| `OpenTrackReceiver.cs` / `XRCamera.cs` | **原样复制** | 只旋转不平移的设计决定要保留 |
| `Config.cs` | 复制并增删字段 | 新方案可能需要 `LayoutPixelScale`（降采样）等 |
| `MonitorManager.cs` 布局计算 | **改写** | 从"逐屏算 yaw/pitch/arc"改为"算画布尺寸 + 每屏在图集中的像素矩形" |
| `SphereScreen.cs` | **改写** | 从"每屏一片"改为"整张画布一片"（或共享映射的 N 片） |
| `MonitorControl.cs` 交互 | 小改复用 | 拖拽/缩放/FOV 逻辑不变，`IsHovering` 改为对整张画布做命中 |
| 材质/着色器 | 复用 + 新增纯黑材质 | `DesktopUnlit` 直接用；黑底可用同一着色器配黑色 `_Color` |
| `cursor_overlay.py/.exe` | **原样复用** | 与引擎无关，见 3.7 |
| `shremdup.exe` | **原样复用** | 不需要重新编译（Rust 源码不在本仓库，上游为 DiscreteTom/shremdup） |
| `launch.bat` | 复制并改 exe 名 | 保持"shremdup → overlay → 主程序"的顺序与 `--kill` 联动 |
| `sphere_layout_demo.py` | 可作参考 | Python 版布局/投影原型，可用来在不动 Unity 的情况下验证公式 |

---

## 7. 踩坑记录（每条都花过调试时间）

### 7.1 Unity 全屏会导致整屏白

`Screen.fullScreen = true` 让 Unity 接管全屏时，在"窗口换屏 + 高分辨率"的组合下会停止 Present，表现为整屏白。**结论：用 Win32 `SetWindowLongPtr(GWL_STYLE, WS_POPUP|WS_VISIBLE)` + `SetWindowPos` 做无边框全屏，Unity 始终保持窗口模式**；并且在启动后 90 帧内周期性重新校正，防止 Unity 首帧把窗口尺寸改回去。

### 7.2 不要给叠加层设置录屏排除标志

`SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` 会让 Desktop Duplication 把该窗口排除，光标就录不进去了——与目的完全相反。

### 7.3 光标在虚拟屏上拿不到（本项目最重要的发现）

- 真实屏（NVIDIA）：光标在**硬件光标层**，duplication 抓到的帧**不含**光标，必须靠 `PointerShape`/`PointerPosition` 自己画；
- 虚拟屏（GlideX / IDD）：没有硬件光标层，DWM 把光标**合成进桌面帧**，duplication 因此**不再上报任何光标字段**（`ShapeType=0`、`PointerPosition=null`，可持续几十秒不变）。
- 结论：任何"靠 duplication 光标字段画光标"的方案在混合环境里必然对一半错一半。**改用像素级叠加层（把光标画进桌面像素）是唯一一把钥匙开两把锁的做法**，且它天然与桌面内容同帧、同坐标系，不需要任何坐标换算。

### 7.4 DPI 缩放与光标坐标

`GetCursorPos` 在多 DPI 下返回的是**被系统虚拟化**的坐标，与 duplication 上报的物理像素坐标不是同一坐标系，会产生随屏变化的常数偏移（本项目早期"光标偏高""差一块屏"的元凶之一）。BUG 修复方向有二：进程声明 `PER_MONITOR_AWARE_V2`，或干脆**不做坐标换算**（本项目选了后者：光标进像素，绕开整个问题）。用 Python 写诊断脚本时也别忘了 `SetProcessDpiAwarenessContext(-4)`，否则截屏坐标会错。

### 7.5 采集只有 30fps

"每帧 `Update` 发起一次 `TakeCapture`"会让周期 = gRPC 往返（16.6ms）+ 等下一帧（16.6ms）= 33ms。改成常驻 `while` 循环 `await` 后，往返与渲染重叠，实测 60fps。实测数据见第 9 节。

### 7.6 日志过滤前缀

`HyperDesktopDuplication.Logger.Log` 会给消息加前缀 `"HyperDesktopDuplication: "`，所以按 `StartsWith("[Perf]")` 过滤永远匹配不到；必须用 `Contains("[Perf]")`。

### 7.7 批处理文件的编码

用代码/编辑器重写 `.bat` 时，若写成纯 LF 换行或丢掉 UTF-8 BOM，cmd 在解析 `goto`/标签时会失败并**静默退出**——表现为"启动脚本不执行任何命令"（本项目因此出现过"shremdup 没起来 → 一个屏都建不出来 → Unity 白屏"的连环故障）。结论：`.bat` 保持 **UTF-8 BOM + CRLF**，改完用 `od -c` 确认。

### 7.8 shremdup 必须先启动

主程序 `Refresh()` 在 `shremdup` 未就绪时抛 `RpcException: Status(StatusCode="Unavailable")`，且后续不会自动重试，结果是**所有屏都建不出来**。启动脚本里必须保证顺序；`cursor_overlay --kill shremdup.exe` 负责退出时清理。

### 7.9 `DesktopUpdated=false` 不代表故障

桌面静止时 duplication 不产生新帧，`TakeCapture` 立即返回 `DesktopUpdated=false`，帧率统计会掉到 1~3fps。做性能统计时要**只统计有更新的帧**，否则会误判。

### 7.10 虚拟显示器会污染显示器列表

IDD 类驱动（GlideX/Oray/Parsec/Todesk/GameViewer/LuminonCore）会在 `EnumDisplayMonitors` 里混入多块伪屏，按"索引"选屏极易选错。用**名字子串匹配 + 非主屏优先**，并在日志里打印每块屏的名字与矩形，便于核对。

---

## 8. 打包与部署（本项目已验证的做法）

### 8.1 运行目录清单（`Release/`，约 105MB）

| 文件/目录 | 必需 | 大小 | 说明 |
| --- | --- | --- | --- |
| `HyperStudio.exe` | 是 | 640K | 主程序 |
| `HyperStudio_Data/` | 是 | 45M | 场景/资源/托管程序集 |
| `UnityPlayer.dll` | 是 | 28M | Unity 运行时 |
| `MonoBleedingEdge/` | 是 | 8.7M | Mono 脚本后端 |
| `shremdup.exe` | 是 | 14M | 录屏服务 |
| `cursor_overlay.exe` | 是 | 8.2M | 光标叠加层（PyInstaller 单文件） |
| `UnityCrashHandler64.exe` | 否 | 1.1M | 崩溃上报，可省 |
| `config.json` | 是 | 1K | 必须与 exe 同目录 |
| `launch.bat` | 是 | 4K | 内含 `CD /D "%~dp0"`，可在任意位置双击 |
| `README.md` / `LICENSE` / `LICENCE` | 否 | — | 说明与许可 |

**不要**打包：`Library/`（296M 的导入缓存）、`Assets/`、`Packages/`、`ProjectSettings/`、`UserSettings/`、`__pycache__/`、`Logs/`、`log.txt`、各类 `.py` 一次性工具脚本。

### 8.2 第三方依赖（新项目需一并导入，版本务必对齐）

`shremdup.exe` 的 gRPC 接口由 protobuf 生成代码调用，运行时依赖下面这些程序集；版本不匹配会出现反序列化失败或原生库加载失败。

| 依赖 | 版本 | 本项目位置 |
| --- | --- | --- |
| Google.Protobuf | 3.23.0 | `Assets/Packages/Google.Protobuf.3.23.0/lib/netstandard2.0/Google.Protobuf.dll` |
| Grpc.Core | 2.46.6 | `Assets/Packages/Grpc.Core.2.46.6/lib/netstandard2.0/Grpc.Core.dll` |
| Grpc.Core.Api | 2.46.6 | `Assets/Packages/Grpc.Core.Api.2.46.6/lib/netstandard2.1/Grpc.Core.Api.dll` |
| System.Runtime.CompilerServices.Unsafe | 4.5.2 | `Assets/Packages/System.Runtime.CompilerServices.Unsafe.4.5.2/...` |
| grpc_csharp_ext（原生） | 2.46.6 配套 | `Assets/Plugins/x64/grpc_csharp_ext.dll`（打包后落在 `HyperStudio_Data/Plugins/x86_64`） |
| UniStart（本项目架构基础） | git 依赖 | `Packages/manifest.json`: `com.discretetom.unistart` |

### 8.3 构建命令

Unity Player（批处理，无需打开编辑器）：

```bash
"C:/Program Files/Unity/Hub/Editor/2021.3.15f1c1/Editor/Unity.exe" \
  -batchmode -quit \
  -projectPath "d:/3_Machine_Learning_in_Python/HyperStudio-main" \
  -buildWindows64Player "d:/3_Machine_Learning_in_Python/HyperStudio-main/HyperStudio.exe" \
  -logFile "C:/Users/<user>/AppData/Local/Temp/hs_build.log"
# 校验：日志里应有 "Build Finished, Result: Success."，且无 "error CS"
```

光标叠加层（改完 `cursor_overlay.py` 后）：

```bash
python -m PyInstaller --onefile --console --name cursor_overlay \
  --distpath . --workpath <tmp> --specpath <tmp> --noconfirm cursor_overlay.py
```

### 8.4 启动脚本（要点，完整内容见 `launch.bat`）

```
start shremdup.exe 3030
start "" cursor_overlay.exe --watch HyperStudio.exe --kill shremdup.exe
start HyperStudio.exe -screen-width 3840 -screen-height 2160
```

- 需要管理员权限（脚本开头有 UAC 自提权段）；
- 关闭 HyperStudio → 叠加层自动结束 → 顺带结束 shremdup，做到"关主程序即全清"；
- `-screen-width/height` 用于提高窗口分辨率，属可选。

---

## 9. 性能基线（本项目实测，RTX 4070 Ti SUPER / 双屏 1920×1080 + 2400×1080）

| 指标 | 改前 | 改后 | 说明 |
| --- | --- | --- | --- |
| 渲染帧率 | 60.0 | 60.0 | vsync 锁定 |
| 采集帧率 | 29.8 | **60.0** | 常驻采集循环与渲染重叠 |
| gRPC 往返 `capture` | 16.6ms | 15.8ms | 这串时间主要是"等下一帧新鲜画面" |
| 纹理上传 `upload` | 0.8ms | 0.8ms | 1920×1080×4 ≈ 8.3MB |
| 端到端延迟 | ~100ms | ~50~70ms | 剩余为 duplication 1 帧 + 渲染 1 帧 + 显示端 1 帧 |

延迟预算（60fps 下每帧 16.7ms）：duplication 等帧 0~16ms、gRPC+共享内存（已重叠）≈0、上传 0.8ms、渲染+vsync 0~16.7ms、眼镜输出 ≥1 帧。**这套架构的下限就在这里**，要再压只能关 vsync（可能撕裂）或改 shremdup 为推送模式（需改 Go/Rust 侧）。

新方案引入图集后，`Graphics.CopyTexture` 每屏约 0.1ms 量级，不应成为瓶颈；但**不要**退回 CPU 合成（路径 C）。

---

## 10. 文件索引（本项目）

| 路径 | 作用 | 新项目处置 |
| --- | --- | --- |
| `Assets/Scripts/App.cs` | 入口、日志、热键 | 复用 |
| `Assets/Scripts/Config.cs` | 配置读写与兼容 | 复用+增改 |
| `Assets/Scripts/DisplaySetup.cs` | 输出屏选择、无边框全屏 | 原样复用 |
| `Assets/Scripts/DLL/Win32.cs` | Win32 P/Invoke | 原样复用 |
| `Assets/Scripts/MonitorManager.cs` | 布局计算 | 改写（第 5 节） |
| `Assets/Scripts/SphereScreen.cs` | 球面片几何 | 改写（第 5 节） |
| `Assets/Scripts/MonitorControl.cs` | 交互 | 小改复用 |
| `Assets/Scripts/XRCamera.cs` | 姿态→相机 | 原样复用 |
| `Assets/Scripts/OpenTrackReceiver.cs` | UDP 姿态接收 | 原样复用 |
| `Assets/HDD/Scripts/HDD_Manager.cs` | gRPC + 列表 | 原样复用 |
| `Assets/HDD/Scripts/HDD_Monitor.cs` | 采集 + 纹理 | 复用，删光标分支 |
| `Assets/HDD/Scripts/DesktopRenderer.cs` | 可见性标记 | 复用 |
| `Assets/HDD/Scripts/Shremdup.cs`、`ShremdupGrpc.cs` | protobuf 生成 | 原样复用（勿重生成） |
| `Assets/HDD/Shaders/DesktopUnlit.shader` | 无光照着色器 | 复用 |
| `Assets/HDD/Materials/DesktopUnlit.mat` | 屏材质 | 复用 |
| `Assets/HDD/Prefabs/HDD_Monitor.prefab` | 屏预制体（含 `DesktopRenderer` 子物体、遗留 `MouseRenderer`） | 重做 |
| `cursor_overlay.py` / `.exe` | 光标叠加层 | 原样复用 |
| `shremdup.exe` | 录屏服务 | 原样复用 |
| `launch.bat` | 启动脚本 | 复制改 | 
| `sphere_layout_demo.py` | 布局/投影 Python 原型 | 参考用 |
| `ROADMAP.md` | 已完成的两项优化记录 | 参考用 |
| `README.md` | 使用说明（本项目定制版在前） | 参考用 |
| `Release/` | 可直接分发的运行目录 | 参考用 |

---

## 11. 下一步建议（新项目开工 checklist）

1. 建 Unity 工程（建议 2021.3 LTS 或更新），按 8.2 导入 Google.Protobuf 3.23.0 / Grpc.Core 2.46.6 / grpc_csharp_ext 与 `com.discretetom.unistart`（版本必须与 `shremdup.exe` 侧一致，否则反序列化会失败）。
2. 先原样搬入第 6 节标"原样复制"的 6 个文件，跑通"能录到一块屏并显示成平面贴图"。
3. 实现 5.2 的**画布 + 单张球面片**（路径 B 最省事，先不碰 `CopyTexture`），验证两块屏在球面上是像素级连续、缝隙为纯黑。
4. 再按需切到路径 A（图集）以获得单 draw call 与"矩形盒"的字面实现。
5. 接上 opentrack（只旋转）、`MonitorControl` 的交互。
6. 把 `cursor_overlay.exe --watch <新 exe 名> --kill shremdup.exe` 写进新的 `launch.bat`。
7. 用第 9 节的 `[Perf]` 日志（`LogToFile=true`、`LogTags=["Perf"]`）复核帧率，确认采集仍能到 60fps。
8. 最后再考虑 5.6 的四项待确认（盒体厚度、是否留缝、描边、混合 DPI 等比）。

---

## 附：与本文档相关的既有文档

- `README.md`：本项目使用说明（启动/操作/投影模型/光标/config/已知限制/构建调试）
- `ROADMAP.md`：已完成的两项优化（日志默认不落盘、全部改为无光照自发光）
- `sphere_layout_demo.py`：球面布局与投影的 Python 原型，可在不改 Unity 的前提下试参数
