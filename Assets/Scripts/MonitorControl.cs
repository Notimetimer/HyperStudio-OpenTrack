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
          screen.SetCenter(
            screen.yaw + delta.x * (wAng / Mathf.Max(1, Screen.width)),
            screen.pitch - delta.y * (hAng / Mathf.Max(1, Screen.height))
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
        if (ctrl && camera != null) {
          // ctrl + 滚轮调整相机视场角：向上变长焦（视野变窄），向下变广角
          if (Mathf.Abs(scroll) > 0.0001f) {
            camera.fieldOfView = Mathf.Clamp(camera.fieldOfView * (1f - scroll * 0.5f), 10f, 120f);
          }
          // 键盘兜底（滚轮事件到不了窗口时使用）
          if (Input.GetKeyDown(KeyCode.PageUp)) camera.fieldOfView = Mathf.Clamp(camera.fieldOfView * 0.95f, 10f, 120f);
          if (Input.GetKeyDown(KeyCode.PageDown)) camera.fieldOfView = Mathf.Clamp(camera.fieldOfView / 0.95f, 10f, 120f);
        } else {
          if (Mathf.Abs(scroll) > 0.0001f) screen.SetRadius(screen.radius * (1f - scroll * 0.5f));

          // 键盘兜底：滚动/缩放
          if (Input.GetKeyDown(KeyCode.PageUp)) screen.SetRadius(screen.radius * 0.95f);
          if (Input.GetKeyDown(KeyCode.PageDown)) screen.SetRadius(screen.radius / 0.95f);
        }

        // ctrl + R to reset：回到正前方、默认半径、默认视场角
        if (ctrl && Input.GetKeyDown(KeyCode.R)) {
          screen.SetCenter(0f, 0f);
          screen.SetRadius(Config.instance.SphereRadius > 0 ? Config.instance.SphereRadius : 2f);
          if (camera != null) camera.fieldOfView = initialFov;
        }

        // press backspace to delete the object
        if (Input.GetKeyDown(KeyCode.Backspace)) {
          var monitor = this.GetComponent<HDD_Monitor>();
          var id = monitor.id;
          monitor.DestroyMonitor();
          Destroy(this.gameObject);
          eb.Invoke("tip", "Remove Screen: " + id);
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
