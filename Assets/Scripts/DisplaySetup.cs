using System;
using System.Collections.Generic;
using UnityEngine;

/// 多显示器处理：
/// 1. 用 Win32 枚举显示器并把窗口以无边框全屏方式放到目标屏；
/// 2. 记录输出屏矩形，供其它模块排除自身，避免录到自己的画面造成递归；
/// 3. 全屏由 Win32 管理，不隐藏窗口、不调用 Screen.fullScreen，避免 Unity 停止 Present 导致白屏。
public class DisplaySetup : MonoBehaviour {
  public static DisplaySetup instance { get; private set; }

  /// 输出所在显示器的矩形（虚拟桌面坐标，原点在左上角）
  public RectInt outputRect { get; private set; }
  public bool hasOutputRect { get; private set; }
  /// 输出屏发生变化时触发（例如窗口被移到另一块屏）
  public event Action onOutputChanged;

  IntPtr hwnd;
  bool borderless;
  int settleFrames;
  int tick;
  const int SETTLE_FRAMES = 90;

  void Awake() {
    instance = this;
    if (Application.isEditor) return;

    hwnd = Win32.GetOwnWindow();
    if (hwnd == IntPtr.Zero) {
      Debug.LogWarning("[Display] window handle not found, skip display setup");
      return;
    }

    // 全屏交给 Win32 管理；Unity 保持窗口模式，避免它把窗口移回默认屏
    if (Screen.fullScreen) Screen.fullScreen = false;

    var monitors = Win32.GetMonitors();
    for (var i = 0; i < monitors.Count; i++) {
      var m = monitors[i];
      Debug.Log($"[Display] #{i} {m.name} primary={m.primary} rect=({m.rect.left},{m.rect.top})-({m.rect.right},{m.rect.bottom})");
    }
    if (monitors.Count == 0) return;

    var index = SelectMonitor(monitors);
    var target = monitors[index];
    SetOutputRect(ToRectInt(target.rect));
    Win32.SetBorderless(hwnd, true);
    borderless = true;
    ApplyBorderless(outputRect);
    settleFrames = SETTLE_FRAMES;
    Debug.Log($"[Display] output display #{index} {target.name} primary={target.primary} rect=({outputRect.x},{outputRect.y})-({outputRect.xMax},{outputRect.yMax}), borderless fullscreen");
  }

  void Update() {
    if (Application.isEditor || hwnd == IntPtr.Zero) return;

    // 启动后一段时间内持续校正，防止 Unity 首帧把窗口尺寸/位置改回去
    if (settleFrames > 0) {
      settleFrames--;
      if (borderless && settleFrames % 15 == 0) ApplyBorderless(outputRect);
      RefreshOutputRect();
      return;
    }

    if (++tick < 15) return;
    tick = 0;
    if (RefreshOutputRect()) {
      // 窗口换屏了：全屏跟随新屏幕，并通知其它模块重建画面
      if (borderless) ApplyBorderless(outputRect);
      onOutputChanged?.Invoke();
    }
  }

  /// 选屏规则：配置名称匹配 → 双屏时选非主显示器 → 配置序号 → 窗口当前所在屏
  int SelectMonitor(List<Win32.Monitor> monitors) {
    var cfg = Config.instance;
    if (!cfg.ForceOutputDisplay) return FindWindowMonitor(monitors);

    var name = cfg.OutputDisplayName;
    if (!string.IsNullOrEmpty(name)) {
      for (var i = 0; i < monitors.Count; i++) {
        if (monitors[i].name != null && monitors[i].name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) return i;
      }
    }
    // 两块屏时，眼镜通常是扩展屏（非主显示器），不依赖 Windows 的 1/2 号编号
    if (monitors.Count == 2) {
      for (var i = 0; i < monitors.Count; i++) {
        if (!monitors[i].primary) return i;
      }
    }
    var index = cfg.OutputDisplayIndex;
    if (index >= 0 && index < monitors.Count) return index;
    return FindWindowMonitor(monitors);
  }

  /// 窗口当前所在的显示器序号
  int FindWindowMonitor(List<Win32.Monitor> monitors) {
    Win32.RECT r;
    if (!Win32.TryGetWindowRect(hwnd, out r)) return 0;
    var cx = (r.left + r.right) / 2;
    var cy = (r.top + r.bottom) / 2;
    for (var i = 0; i < monitors.Count; i++) {
      var m = monitors[i].rect;
      if (cx >= m.left && cx < m.right && cy >= m.top && cy < m.bottom) return i;
    }
    return 0;
  }

  /// 运行时切换输出屏（direction = -1 / 1），切换后自动全屏并触发屏幕重建
  public void CycleOutputDisplay(int direction) {
    if (Application.isEditor || hwnd == IntPtr.Zero) return;
    var monitors = Win32.GetMonitors();
    if (monitors.Count < 2) {
      Debug.Log("[Display] only one display, nothing to switch");
      return;
    }

    var current = FindWindowMonitor(monitors);
    var next = ((current + direction) % monitors.Count + monitors.Count) % monitors.Count;
    var target = monitors[next];

    Win32.SetBorderless(hwnd, true);
    borderless = true;
    SetOutputRect(ToRectInt(target.rect));
    ApplyBorderless(outputRect);
    settleFrames = SETTLE_FRAMES;
    Debug.Log($"[Display] switched output display to #{next} {target.name} primary={target.primary} rect=({outputRect.x},{outputRect.y})-({outputRect.xMax},{outputRect.yMax})");
    // 立即通知重建，Update 里不会再重复触发（矩形已同步）
    onOutputChanged?.Invoke();
  }

  /// 无边框全屏到指定显示器矩形
  void ApplyBorderless(RectInt rect) {
    Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, rect.x, rect.y, rect.width, rect.height, Win32.SWP_SHOWWINDOW);
  }

  void SetOutputRect(RectInt rect) {
    outputRect = rect;
    hasOutputRect = true;
  }

  bool RefreshOutputRect() {
    if (hwnd == IntPtr.Zero) return false;
    Win32.RECT r;
    if (!Win32.TryGetMonitorRect(hwnd, out r)) return false;
    var rect = ToRectInt(r);
    var changed = !hasOutputRect || !rect.Equals(outputRect);
    outputRect = rect;
    hasOutputRect = true;
    if (changed) Debug.Log($"[Display] output monitor rect=({r.left},{r.top})-({r.right},{r.bottom})");
    return changed;
  }

  static RectInt ToRectInt(Win32.RECT r) {
    return new RectInt(r.left, r.top, r.right - r.left, r.bottom - r.top);
  }

  /// Enter 触发的全屏切换：始终在当前输出屏内切换，不再调用 Screen.fullScreen
  public void ToggleFullScreen() {
    if (Application.isEditor || hwnd == IntPtr.Zero || !hasOutputRect) return;
    if (borderless) {
      // 退出全屏：恢复带边框窗口，居中显示在当前输出屏
      Win32.SetBorderless(hwnd, false);
      var w = Mathf.Min(1280, outputRect.width);
      var h = Mathf.Min(720, outputRect.height);
      var x = outputRect.x + (outputRect.width - w) / 2;
      var y = outputRect.y + (outputRect.height - h) / 2;
      Win32.SetWindowPos(hwnd, Win32.HWND_NOTOPMOST, x, y, w, h, Win32.SWP_SHOWWINDOW);
      borderless = false;
    } else {
      Win32.SetBorderless(hwnd, true);
      ApplyBorderless(outputRect);
      borderless = true;
    }
    RefreshOutputRect();
  }

  /// 判断 shremdup 的显示器矩形是否就是输出屏幕（重叠面积超过一半即视为同一块屏）
  public bool IsOutputDisplay(int left, int top, int right, int bottom) {
    if (!hasOutputRect) return false;
    var overlapWidth = Mathf.Max(0, Mathf.Min(right, outputRect.xMax) - Mathf.Max(left, outputRect.xMin));
    var overlapHeight = Mathf.Max(0, Mathf.Min(bottom, outputRect.yMax) - Mathf.Max(top, outputRect.yMin));
    long overlap = (long)overlapWidth * overlapHeight;
    long area = (long)Mathf.Max(1, right - left) * Mathf.Max(1, bottom - top);
    return overlap * 2 >= area;
  }
}
