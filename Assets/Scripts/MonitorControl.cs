using System;
using DT.UniStart;
using HyperDesktopDuplication;
using UnityEngine;

public class MonitorControl : CBC {
  void Start() {
    var dragging = false;
    var lastCursor = Vector2.zero;
    var hwnd = Win32.GetOwnWindow();
    var eb = this.Get<IEventBus>();
    var desktopBehaviour = this.transform.Find("DesktopRenderer").gameObject.AddComponent<ComposableBehaviour>();
    var desktopRenderer = desktopBehaviour.gameObject;
    var renderer = desktopRenderer.GetComponent<Renderer>();
    var initialFov = Config.instance.CameraFov > 0f
      ? Config.instance.CameraFov
      : (Camera.main != null ? Camera.main.fieldOfView : 60f);
    // 视场角上下限、视场角步长、整体缩放步长全部来自 config.json（均为等比调节）
    var fovMin = Mathf.Clamp(Config.instance.CameraFovMin, 1f, 179f);
    var fovMax = Mathf.Clamp(Config.instance.CameraFovMax, fovMin + 0.5f, 179f);
    var fovStep = Mathf.Clamp(Config.instance.CameraFovStep, 0.001f, 0.5f);
    var zoomStep = Mathf.Clamp(Config.instance.SphereZoomStep, 0.001f, 0.5f);
    initialFov = Mathf.Clamp(initialFov, fovMin, fovMax);

    this.onUpdate.AddListener(() => {
      var screen = this.GetComponentInChildren<SphereScreen>();
      if (screen == null) return;

      // 窗口输出在眼镜屏，系统光标通常停在电脑屏，因此用 Win32 全局光标而不是 Unity 鼠标事件
      var focused = hwnd != IntPtr.Zero && Win32.GetForegroundWindow() == hwnd;

      Win32.POINT p;
      var hasCursor = Win32.GetCursorPos(out p);
      var cursor = hasCursor ? new Vector2(p.x, p.y) : lastCursor;
      var buttonDown = focused && (Win32.GetAsyncKeyState(Win32.VK_LBUTTON) & 0x8000) != 0;

      // 悬停高亮（纯视觉提示）
      var hovering = focused && hasCursor && IsHovering(screen, cursor);
      renderer.material.color = hovering
        ? Color.Lerp(Color.white, Color.gray, Mathf.PingPong(Time.time * 2, 1))
        : Color.white;

      // 拖动：读取全局光标位移，光标在电脑屏上也能移动画面
      if (buttonDown) {
        if (!dragging) {
          dragging = true;
          lastCursor = cursor;
        }
        var delta = cursor - lastCursor;
        if (delta.sqrMagnitude > 0f) {
          var wAng = (screen.arcWidth / screen.radius) * Mathf.Rad2Deg;
          var hAng = (screen.arcHeight / screen.radius) * Mathf.Rad2Deg;
          MonitorManager.OffsetLayout(
            delta.x * (wAng / Mathf.Max(1, Screen.width)),
            -delta.y * (hAng / Mathf.Max(1, Screen.height))
          );
        }
      } else {
        dragging = false;
      }
      lastCursor = cursor;

      if (focused) {
        // 滚轮改变球面半径（弧长不变，张角随之变化）
        var scroll = Input.GetAxis("Mouse ScrollWheel");
        var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        var camera = Camera.main;
        // Unity 的 Mouse ScrollWheel 每格约 0.1，所以"每格比例"要换算成 step * 10；
        // 增大方向乘 (1+k)、减小方向除 (1+k)，这样来回滚严格互逆，不会累积漂移
        var scrollStep = 10f;
        var kFov = Mathf.Abs(scroll) * fovStep * scrollStep;
        var kZoom = Mathf.Abs(scroll) * zoomStep * scrollStep;
        if (ctrl) {
          // ctrl + 滚轮调节整体缩放：向上放大（等效缩小球面半径），向下缩小
          if (scroll > 0.0001f) MonitorManager.SetLayoutZoom(screen.zoom * (1f + kZoom));
          else if (scroll < -0.0001f) MonitorManager.SetLayoutZoom(screen.zoom / (1f + kZoom));
          if (Input.GetKeyDown(KeyCode.PageUp)) MonitorManager.SetLayoutZoom(screen.zoom * (1f + zoomStep));
          if (Input.GetKeyDown(KeyCode.PageDown)) MonitorManager.SetLayoutZoom(screen.zoom / (1f + zoomStep));
        } else {
          // 滚轮调节相机视场角：向上变长焦（视场角变小），向下变广角
          if (scroll > 0.0001f && camera != null) {
            camera.fieldOfView = Mathf.Clamp(camera.fieldOfView / (1f + kFov), fovMin, fovMax);
          } else if (scroll < -0.0001f && camera != null) {
            camera.fieldOfView = Mathf.Clamp(camera.fieldOfView * (1f + kFov), fovMin, fovMax);
          }
          // 键盘兜底（滚轮事件到不了窗口时使用）
          if (Input.GetKeyDown(KeyCode.PageUp) && camera != null) camera.fieldOfView = Mathf.Clamp(camera.fieldOfView / (1f + fovStep), fovMin, fovMax);
          if (Input.GetKeyDown(KeyCode.PageDown) && camera != null) camera.fieldOfView = Mathf.Clamp(camera.fieldOfView * (1f + fovStep), fovMin, fovMax);
        }

        // ctrl + R to reset：回到布局初始方位、默认缩放、默认视场角
        if (ctrl && Input.GetKeyDown(KeyCode.R)) {
          MonitorManager.ResetLayout();
          if (camera != null) camera.fieldOfView = initialFov;
        }
      }
    });
  }

  /// 把系统光标换算到窗口内坐标后判断射线是否落在球面画面上
  bool IsHovering(SphereScreen screen, Vector2 screenPoint) {
    if (Camera.main == null) return false;
    var origin = DisplaySetup.instance != null && DisplaySetup.instance.hasOutputRect
      ? (Vector2)DisplaySetup.instance.outputRect.position
      : Vector2.zero;
    var dir = Camera.main.ScreenPointToRay(screenPoint - origin).direction;
    return screen.ContainsDirection(dir);
  }
}
