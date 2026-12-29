#if !UNITY_EDITOR
using System.IO;
#endif
using DT.UniStart;
using HyperDesktopDuplication;
using UnityEngine;
using UnityEngine.SceneManagement;

public class App : Entry {
  void Awake() {
#if !UNITY_EDITOR
    // 日志默认不落盘：只有 config.json 里 LogToFile=true 时才写 log.txt
    // LogTags 非空时只记录以 "[Tag]" 开头的消息，例如 ["Layout", "Display"]
    if (Config.instance.LogToFile) {
      var logFilename = "log.txt";
      var tags = Config.instance.LogTags;
      var writer = new StreamWriter(logFilename, true) { AutoFlush = true };
      Application.LogCallback fileLogger = (string str, string stack, LogType type) => {
        if (tags != null && tags.Length > 0) {
          var matched = false;
          for (var i = 0; i < tags.Length; i++) {
            if (string.IsNullOrEmpty(tags[i])) continue;
            // 日志正文可能带 Logger 的 "HyperDesktopDuplication: " 前缀，所以用包含匹配
            if (str.Contains("[" + tags[i] + "]")) { matched = true; break; }
          }
          if (!matched) return;
        }
        var stackStr = stack.Length > 0 ? "\n" + stack : "";
        writer.WriteLine($"[{System.DateTime.Now}] [{type}]: {str}{stackStr}");
      };
      Application.logMessageReceived += fileLogger;
      this.onDestroy.AddListener(() => {
        Application.logMessageReceived -= fileLogger;
        writer.Flush();
        writer.Dispose();
      });
    }
#endif

    // show on all desktops
#if !UNITY_EDITOR
    if (Config.instance.ShowOnAllDesktops) {
      var handle = Win32.GetActiveWindow();
      // -20: GWL_EXSTYLE
      // 0x80: WS_EX_TOOLWINDOW, show window on all desktops
      Win32.SetWindowLongA(handle, -20, 0x80);
    }
#endif

    // 处理多显示器：记录输出屏幕，避免录到自身画面
    this.gameObject.AddComponent<DisplaySetup>();

    // inject context
    var manager = this.Add(this.GetComponentInChildren<HDD_Manager>());
#if UNITY_EDITOR
    var eb = this.Add<IEventBus>(new DebugEventBus());
#else
    var eb = this.Add<IEventBus>(new EventBus());
#endif

    // wait for other controllers to register event handlers
    this.onNextUpdate.AddListener(async () => {
      manager.server = "localhost:" + Config.instance.Port;
      await manager.Refresh();
      eb.Invoke("hdd.manager.initialized");
    });

    this.onUpdate.AddListener(() => {
      // Ctrl + S to save config
      if (Input.GetKey(KeyCode.LeftControl) && Input.GetKeyDown(KeyCode.S)) {
        // get monitor info
        var old = Config.instance.Monitors;
        Config.instance.Monitors = new MonitorConfig[manager.Monitors.Count];
        for (var i = 0; i < manager.Monitors.Count; i++) {
          Config.instance.Monitors[i] = new MonitorConfig();
          Config.instance.Monitors[i].Show = false;
        }
        GameObject.Find("MonitorManager").GetComponentsInChildren<HDD_Monitor>().ForEach((monitor) => {
          var config = Config.instance.Monitors[monitor.id];
          config.Show = true;
          config.Position = monitor.transform.position;
          config.Rotation = monitor.transform.rotation.eulerAngles;
          config.Scale = monitor.transform.localScale;
          // config.Bend = texture.bend;
          // config.BendRadius = texture.radius;
        });

        Config.Save();
        eb.Invoke("tip", "Saved");
      }

      // Ctrl + Shift + R to reload scene
      if (Input.GetKey(KeyCode.LeftControl) && Input.GetKey(KeyCode.LeftShift) && Input.GetKeyDown(KeyCode.R)) {
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
      }

      // Ctrl + F to toggle LookAt
      if (Input.GetKey(KeyCode.LeftControl) && Input.GetKeyDown(KeyCode.F)) {
        Config.instance.AutoLookAtCamera = !Config.instance.AutoLookAtCamera;
        eb.Invoke("tip", "AutoLookAtCamera: " + Config.instance.AutoLookAtCamera);
      }

      // Ctrl + Alt + Left/Right to switch output display
      if (Input.GetKey(KeyCode.LeftControl) && Input.GetKey(KeyCode.LeftAlt)) {
        if (Input.GetKeyDown(KeyCode.LeftArrow) && DisplaySetup.instance != null) {
          DisplaySetup.instance.CycleOutputDisplay(-1);
        }
        if (Input.GetKeyDown(KeyCode.RightArrow) && DisplaySetup.instance != null) {
          DisplaySetup.instance.CycleOutputDisplay(1);
        }
      }

      // press esc to exit
      if (Input.GetKeyDown(KeyCode.Escape)) {
        this.ExitGame();
      }

      // press enter to toggle full screen
      if (Input.GetKeyDown(KeyCode.Return)) {
        // 全屏由 DisplaySetup 用 Win32 管理，始终停留在当前输出屏
        if (DisplaySetup.instance != null) {
          DisplaySetup.instance.ToggleFullScreen();
        } else {
          Screen.fullScreen = !Screen.fullScreen;
        }
      }
    });

    // 全局帧率统计：每 2 秒一次，只在 LogToFile 打开时写盘
    var perfTimer = 0f;
    var perfFrames = 0;
    this.onUpdate.AddListener(() => {
      perfTimer += Time.unscaledDeltaTime;
      perfFrames++;
      if (perfTimer >= 2f) {
        if (Config.instance.LogToFile) HyperDesktopDuplication.Logger.Log($"[Perf] app fps={perfFrames / perfTimer:F1}");
        perfTimer = 0f;
        perfFrames = 0;
      }
    });
  }
}