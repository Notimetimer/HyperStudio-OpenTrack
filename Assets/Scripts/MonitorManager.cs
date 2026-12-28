using System.Collections;
using DT.UniStart;
using HyperDesktopDuplication;
using UnityEngine;

public class MonitorManager : CBC {
  [SerializeField] float scale = 100;

  static MonitorManager current;

  static void ForEachScreen(System.Action<SphereScreen> action) {
    var screens = FindObjectsOfType<SphereScreen>();
    foreach (var s in screens) action(s);
  }

  /// 整体缩放：所有屏幕同步变化，保持布局拼接关系
  public static void SetLayoutZoom(float zoom) {
    ForEachScreen(s => s.SetZoom(zoom));
  }

  /// 整体平移：所有屏幕的每个点加上相同的经纬增量，保持拼接关系
  public static void OffsetLayout(float dYaw, float dPitch) {
    ForEachScreen(s => s.OffsetCenter(dYaw, dPitch));
  }

  /// 复位所有屏幕的拖拽偏移与缩放
  public static void ResetLayout() {
    ForEachScreen(s => s.ResetView());
  }

  void Awake() {
    current = this;
  }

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
    var cfg = Config.instance;

    // 第一遍：筛出要录制的显示器，并求整体布局包围盒（只用于确定相对位置与统一比例）
    var ids = new System.Collections.Generic.List<int>();
    var minLeft = int.MaxValue;
    var minTop = int.MaxValue;
    var maxRight = int.MinValue;
    var maxBottom = int.MinValue;
    for (var i = 0; i < manager.Monitors.Count; i++) {
      // skip hidden monitors
      if (cfg.Monitors.Length > i) {
        var config = cfg.Monitors[i];
        if (!config.Show) continue;
      }

      var info = manager.Monitors[i];
      // 跳过 HyperStudio 输出所在的显示器，避免把自身画面再录进去（递归）
      if (!cfg.CaptureOutputDisplay && DisplaySetup.instance != null &&
          DisplaySetup.instance.IsOutputDisplay(info.Left, info.Top, info.Right, info.Bottom)) {
        HyperDesktopDuplication.Logger.Log($"display {i}: skipped, it is the output display");
        continue;
      }

      ids.Add(i);
      minLeft = Mathf.Min(minLeft, info.Left);
      minTop = Mathf.Min(minTop, info.Top);
      maxRight = Mathf.Max(maxRight, info.Right);
      maxBottom = Mathf.Max(maxBottom, info.Bottom);
    }

    // 统一比例：整个布局的对角张角 = ScreenDiagonalFov
    var radius = Mathf.Clamp(cfg.SphereRadius > 0 ? cfg.SphereRadius : 1f, 0.1f, 10f);
    var fov = cfg.ScreenDiagonalFov > 0 ? cfg.ScreenDiagonalFov : 43f;
    var gapDeg = Mathf.Max(0f, cfg.ScreenGap);
    var metersPerPixel = 0f;
    if (ids.Count > 0) {
      var layoutWidth = Mathf.Max(1, maxRight - minLeft);
      var layoutHeight = Mathf.Max(1, maxBottom - minTop);
      var layoutAspect = (float)layoutWidth / layoutHeight;
      var layoutArcWidth = radius * fov * Mathf.Deg2Rad / Mathf.Sqrt(1f + 1f / (layoutAspect * layoutAspect));
      metersPerPixel = layoutArcWidth / layoutWidth;
    }
    var layoutCenterX = (minLeft + maxRight) * 0.5f;
    var layoutCenterY = (minTop + maxBottom) * 0.5f;
    // 每块屏四边各内缩半个间隙，相邻边界之间留出 ScreenGap 度
    var inset = radius * (gapDeg * 0.5f) * Mathf.Deg2Rad;

    // 第二遍：逐屏独立计算方位与弧长
    foreach (var i in ids) {
      var info = manager.Monitors[i];
      var cx = (info.Left + info.Right) * 0.5f;
      var cy = (info.Top + info.Bottom) * 0.5f;
      var yaw = (cx - layoutCenterX) * metersPerPixel / radius * Mathf.Rad2Deg;
      // 屏幕坐标 Y 轴向下，球面俯仰向上为正，故取反
      var pitch = (layoutCenterY - cy) * metersPerPixel / radius * Mathf.Rad2Deg;
      var arcWidth = Mathf.Max(0.001f, (info.Right - info.Left) * metersPerPixel - inset * 2f);
      var arcHeight = Mathf.Max(0.001f, (info.Bottom - info.Top) * metersPerPixel - inset * 2f);
      HyperDesktopDuplication.Logger.Log($"[Layout] display {i} rect=({info.Left},{info.Top})-({info.Right},{info.Bottom}) yaw={yaw:F2} pitch={pitch:F2} arc={arcWidth:F3}x{arcHeight:F3}");
      manager.CreateMonitor(i, yaw, pitch, arcWidth, arcHeight);
    }

    this.rebuilding = false;
  }
}
