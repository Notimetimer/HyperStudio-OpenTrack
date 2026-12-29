# 后续更新计划

> 记录时间：2026-12-28 ｜ 状态：**两条均已实施**（见每节的「实施结果」）｜ 当前版本见 `README.md`

以下两条已按计划落地，保留原文作为设计依据与验收清单。

---

## 1. 日志默认不落盘，改为 `config.json` 控制

### 现状

- `Assets/Scripts/App.cs` 在 `#if !UNITY_EDITOR` 下把 `Application.logMessageReceived` 挂到一个回调上，
  回调里**每条消息都 `new StreamWriter(logFilename, true)` 打开、写入、关闭** `log.txt`。
- 结果：`log.txt` 无条件生成并持续增长（历史单次会话已达 2.5 MB），排查完也没人清。
- 日志内容主要来自 `HyperDesktopDuplication.Logger.Log`、`[Display]`、`[Layout]`、`[OpenTrack]` 等前缀行。

### 目标

- **默认不写 `log.txt`**；只有显式开启时才写。
- 开关与粒度都放在 `config.json`，改完重启即生效，不需要重新打包。
- Unity 侧行为不变：`Logger.Log` 仍打到 Unity 控制台 / `Player.log`，只是不再落盘到 `log.txt`。

### 实现要点

1. `Assets/Scripts/Config.cs` 新增字段（保持与其他项相同的写法，`0/false` 即默认关闭）：
   - `bool LogToFile`（默认 `false`）—— 总开关
   - `string[] LogTags`（默认空数组，空 = 全部记录）—— 只记录指定前缀，例如 `["Display", "Layout"]`
2. `App.cs` 里把挂回调的逻辑包在 `if (Config.instance.LogToFile)` 内；不满足条件时完全不注册回调，避免无谓的字符串拼接。
3. 回调实现改为**持有一个 `StreamWriter`**（`AutoFlush = true`），在 `onDestroy` 里 `Flush + Dispose`，
   不再每条消息开关文件（现在这种写法在采集高频报错时会产生明显 I/O 抖动）。
4. `LogTags` 非空时按 `message` 前缀过滤（`[Display]`、`[Layout]` 这类由日志正文自带，直接 `StartsWith`）。
5. `log.txt` 的写入路径保持与 exe 同目录（`Application.dataPath` 的上一级），不要改成 `persistentDataPath`，
   否则现有排查习惯会被打乱。

### 验收

- `LogToFile = false` 时启动并跑完整流程，目录下**不产生** `log.txt`。
- 把 `LogToFile` 改为 `true` 重启，`log.txt` 内容格式与现在一致（`[时间] [日志类型]: 正文`）。
- `LogTags = ["Layout"]` 时只有 `[Layout]` 行被写入。
- 关闭程序后文件句柄释放，可以直接删除 `log.txt` 不被占用。

### 实施结果（已完成）

- `Config.cs`：新增 `LogToFile`（默认 `false`）与 `LogTags`（默认空数组，旧配置缺字段时自动补上并回写）。
- `App.cs`：整段落盘逻辑包进 `if (Config.instance.LogToFile)`；回调持有一个 `AutoFlush` 的 `StreamWriter`，退出时 `Flush + Dispose`；`LogTags` 非空时按 `[Tag]` 前缀过滤。
- `config.json`：已补上两个字段的默认值。

---

## 2. 取消虚拟光源，全部改为无光照自发光

### 现状

- `Assets/Scenes/SampleScene.unity`（第 297 行附近）有一个 `Directional Light`。
- `Assets/HDD/Prefabs/HDD_Monitor.prefab` 里 `DesktopRenderer` 与 `MouseRenderer` 都设了 `m_CastShadows: 1`，
  且材质用的是 Unity **内置默认 Standard**（`DesktopRenderer` 的材质引用是 `fileID: 10303`）。
- Standard 材质受光照与环境反射影响：屏幕画面会带高光、边缘反光、被环境光染色，还可能在球面自遮挡时产生阴影。

### 目标

- 虚拟屏幕**完全自发光、不参与光照计算**：颜色与源桌面像素 1:1，没有高光、反光、阴影、环境染色。
- 场景里不再需要任何灯光（或灯光存在也不影响画面）。

### 实现要点

1. **材质**：为桌面画面新建 `Unlit/Texture` 材质（建议放在 `Assets/HDD/Materials/`，例如 `DesktopUnlit.mat`），
   替换 `HDD_Monitor.prefab` 中 `DesktopRenderer` 的材质引用。
   - 优先用 `Unlit/Texture`（不受光、无反射、无光照贴图影响，最省）。
   - 若后续需要保留少量自发光亮度控制，可退而用 `Standard` + `Emission`，但要把 `Metallic = 0`、`Smoothness = 0`，
     并在渲染器上关掉 `ReflectionProbeUsage`、`LightProbeUsage`。
2. **阴影**：把 `HDD_Monitor.prefab` 中两个 `MeshRenderer` 的 `m_CastShadows` 改为 `0`（Off）、
   `m_ReceiveShadows` 改为 `0`；同时把 `m_MotionVectors` 保持现状即可。
3. **灯光**：删除 `SampleScene.unity` 里的 `Directional Light`；若担心后续误加灯光影响画面，
   也可以保留灯光但把渲染器的 `m_RenderingLayerMask` 排除，不过**推荐直接删**，语义更清晰。
4. **光标**：`MouseRenderer` 现在已经完全由 `cursor_overlay.exe` 接管（`HDD_Monitor.Setup` 里已 `SetActive(false)`），
   可以把该物件连同 `TransparentBackground.mat` 一并从预制体删除；若暂时保留，也要换成 Unlit 透明材质，
   避免以后误启用时又受光。
5. **法线**：`SphereScreen.Rebuild` 里算的 `normals` 对 Unlit 材质没有影响，可保留（便于将来切回受光材质做对比）。
6. **不需要**加配置开关：这是渲染正确性问题，直接固化；如果确实要对比，用 `Ctrl + Shift + R` 重载场景前手动换材质即可。

### 验收

- 同一张桌面截图，投影画面与源桌面色值一致（可对比同一处纯色区域，无明显偏亮/偏灰）。
- 球面各角度观察：无高光带、无渐变反光、无阴影，屏幕边缘不发灰。
- 拖动 / 滚轮 FOV / `Ctrl + 滚轮` 缩放 / `Ctrl + R` 复位行为与改动前完全一致。

### 实施结果（已完成）

- 新增 `Assets/HDD/Shaders/DesktopUnlit.shader`（`HyperStudio/DesktopUnlit`，无光照、`Cull Off`、保留 `_Color` 以支持悬停高亮）与 `Assets/HDD/Materials/DesktopUnlit.mat`。
- `HDD_Monitor.prefab`：`DesktopRenderer` 材质从内置默认 Standard 换成 `DesktopUnlit`；两个 `MeshRenderer` 的 `m_CastShadows` / `m_ReceiveShadows` 置 0，`m_LightProbeUsage` / `m_ReflectionProbeUsage` 置 0。
- `SampleScene.unity`：删除 `Directional Light` 的 GameObject / Light / Transform 三个块，父物体的 `m_Children` 与 `RenderSettings.m_Sun` 一并清理，无悬挂引用。
- 构建日志确认：着色器编译通过（`HyperStudio/DesktopUnlit` pass vp/fp）、场景正常加载、`Build Finished, Result: Success`。

---

## 附：实施顺序建议

1. 先做 **第 2 条**（渲染）——纯资源改动，改完就能直接看出画面是否更准；
2. 再做 **第 1 条**（日志）——需要动 `Config.cs` 与 `App.cs`，改完要重新构建一次 exe。

两条都涉及重新打包 exe，建议合并到同一次构建，构建命令见 `README.md` 第 7 节。
