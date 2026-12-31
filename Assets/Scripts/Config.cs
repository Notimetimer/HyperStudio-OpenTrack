using System.IO;
using UnityEngine;

[System.Serializable]
public class MonitorConfig {
  public bool Show;
  public Vector3 Position;
  public Vector3 Rotation;
  public Vector3 Scale;
  // public bool Bend;
  // public float BendRadius;
}

[System.Serializable]
public class Config {
  public bool ShowOnAllDesktops;
  public bool AutoLookAtCamera;
  public float TipMessageTimeout;
  public int Port;
  public string OpenTrackHost;
  public int OpenTrackPort;
  public float OpenTrackPositionScale;
  public bool ForceOutputDisplay;
  public string OutputDisplayName;
  public int OutputDisplayIndex;
  public bool CaptureOutputDisplay;
  public float SphereRadius;
  public float ScreenDiagonalFov;
  public float CameraFov;
  public float CameraFovMin;
  public float CameraFovMax;
  public float CameraFovStep;
  public float SphereZoomStep;
  public float MaxLatitude;
  public float ScreenGap;
  // 日志默认不落盘，仅在 LogToFile 打开时写 log.txt；LogTags 为空表示不过滤
  public bool LogToFile;
  public string[] LogTags;
  public MonitorConfig[] Monitors;

  public static Config Load() {
    Config config;
    try {
      config = JsonUtility.FromJson<Config>(File.ReadAllText("config.json"));
    } catch {
      config = null;
    }
    var changed = false;
    if (config == null) {
      config = new Config();
      config.ShowOnAllDesktops = true;
      config.AutoLookAtCamera = true;
      config.TipMessageTimeout = 5;
      config.Port = 3030;
      config.OpenTrackHost = "127.0.0.1";
      config.OpenTrackPort = 4242;
      config.OpenTrackPositionScale = 0.01f;
      config.SphereRadius = 1f;
      config.ScreenDiagonalFov = 43f;
      config.CameraFov = 50f;
      config.CameraFovMin = 10f;
      config.CameraFovMax = 120f;
      config.CameraFovStep = 0.05f;
      config.SphereZoomStep = 0.05f;
      config.MaxLatitude = 75f;
      config.ScreenGap = 0.5f;
      config.LogToFile = false;
      config.LogTags = new string[0];
      config.Monitors = new MonitorConfig[0];
      changed = true;
    }
    // 兼容缺少新字段的旧 config.json
    if (config.OpenTrackHost == null) { config.OpenTrackHost = "127.0.0.1"; changed = true; }
    if (config.OpenTrackPort <= 0) { config.OpenTrackPort = 4242; changed = true; }
    if (config.OpenTrackPositionScale <= 0) { config.OpenTrackPositionScale = 0.01f; changed = true; }
    if (config.SphereRadius <= 0) { config.SphereRadius = 1f; changed = true; }
    if (config.ScreenDiagonalFov <= 0) { config.ScreenDiagonalFov = 43f; changed = true; }
    if (config.CameraFov <= 0) { config.CameraFov = 50f; changed = true; }
    if (config.CameraFovMin <= 0) { config.CameraFovMin = 10f; changed = true; }
    if (config.CameraFovMax <= 0) { config.CameraFovMax = 120f; changed = true; }
    if (config.CameraFovMax <= config.CameraFovMin) { config.CameraFovMax = config.CameraFovMin + 1f; changed = true; }
    if (config.CameraFovStep <= 0) { config.CameraFovStep = 0.05f; changed = true; }
    if (config.SphereZoomStep <= 0) { config.SphereZoomStep = 0.05f; changed = true; }
    if (config.MaxLatitude <= 0) { config.MaxLatitude = 75f; changed = true; }
    if (config.ScreenGap < 0) { config.ScreenGap = 0.5f; changed = true; }
    if (config.LogTags == null) { config.LogTags = new string[0]; changed = true; }
    if (changed) Save(config);
    return config;
  }

  public static void Save() {
    Save(Config.instance);
  }

  public static void Save(Config config) {
    File.WriteAllText("config.json", JsonUtility.ToJson(config, true));
  }

  // singleton
  private static Config _instance;
  public static Config instance {
    get {
      if (_instance == null) {
        _instance = Load();
      }
      return _instance;
    }
  }
}