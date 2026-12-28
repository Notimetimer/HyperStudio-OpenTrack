using System.Collections;
using DT.UniStart;
using HyperDesktopDuplication;
using UnityEngine;

public class MonitorManager : CBC {
  [SerializeField] float scale = 100;

  HDD_Manager manager;
  bool ready;
  bool rebuilding;

  void Start() {
    var eb = this.Get<IEventBus>();

    this.Watch(eb, "hdd.manager.initialized", () => {
      this.manager = this.Get<HDD_Manager>();
      this.ready = true;
      Rebuild();

      // 输出屏变化（窗口换屏）时重建屏幕，保证录制方向始终正确
      if (DisplaySetup.instance != null) {
        DisplaySetup.instance.onOutputChanged += OnOutputChanged;
        this.onDestroy.AddListener(() => DisplaySetup.instance.onOutputChanged -= OnOutputChanged);
      }
    });
  }

  void OnOutputChanged() {
    if (this.ready) Rebuild();
  }

  void Rebuild() {
    if (this.rebuilding) return;
    StartCoroutine(RebuildRoutine());
  }

  IEnumerator RebuildRoutine() {
    this.rebuilding = true;

    // 先销毁已有屏幕
    var old = this.manager.GetComponentsInChildren<HDD_Monitor>();
    for (var i = 0; i < old.Length; ++i) {
      var monitor = old[i];
      if (monitor == null) continue;
      monitor.DestroyMonitor();
      Destroy(monitor.gameObject);
    }
    // 等一帧确保销毁完成，避免重复创建
    yield return null;

    var manager = this.manager;

    for (var i = 0; i < manager.Monitors.Count; i++) {
      // skip hidden monitors
      // TODO: identify monitors by serial number or something, don't rely on the order
      if (Config.instance.Monitors.Length > i) {
        var config = Config.instance.Monitors[i];
        if (!config.Show) continue;
      }

      var info = manager.Monitors[i];
      // 跳过 HyperStudio 输出所在的显示器，避免把自身画面再录进去（递归）
      if (!Config.instance.CaptureOutputDisplay && DisplaySetup.instance != null &&
          DisplaySetup.instance.IsOutputDisplay(info.Left, info.Top, info.Right, info.Bottom)) {
        HyperDesktopDuplication.Logger.Log($"display {i}: skipped, it is the output display");
        continue;
      }
      // 球面模式下画面位置由 SphereScreen 负责，不再按系统布局摆放
      manager.CreateMonitor(i);
    }

    this.rebuilding = false;
  }
}
