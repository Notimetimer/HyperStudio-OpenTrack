using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

/// <summary>
/// 通过 UDP 接收 opentrack 的头部姿态，并在主线程提供最新姿态。
///
/// opentrack 的 "UDP over network" 输出每个数据报为 6 个小端 double（共 48 字节）：
///   偏移 0 / 8 / 16   -> x / y / z 位置（厘米）
///   偏移 24 / 32 / 40 -> yaw / pitch / roll 角度（度）
///
/// 默认端点：127.0.0.1:4242，可通过 Config.OpenTrackHost / OpenTrackPort 配置。
/// 位置用 Config.OpenTrackPositionScale 缩放（默认 0.01，即厘米 -> Unity 米）。
/// </summary>
public class OpenTrackReceiver : MonoBehaviour {
  private static OpenTrackReceiver _instance;
  public static OpenTrackReceiver instance => _instance;

  /// <summary>是否已收到过至少一个有效数据报。</summary>
  public bool isReceiving { get; private set; }

  private UdpClient _udp;
  private Thread _thread;
  private volatile bool _running;
  private float _scale = 0.01f;

  private readonly object _lock = new object();
  private Vector3 _position;   // Unity 米
  private Quaternion _rotation;
  private bool _hasData;
  private bool _loggedFirstPacket;
  private string _error;

  void Awake() {
    if (_instance != null && _instance != this) { Destroy(this); return; }
    _instance = this;
  }

  void Start() {
    var cfg = Config.instance;
    _scale = cfg.OpenTrackPositionScale > 0 ? cfg.OpenTrackPositionScale : 0.01f;
    // 端点只在此处组装一次，避免多处拼接 host/port 造成格式漂移
    StartListening(cfg.OpenTrackHost, cfg.OpenTrackPort);
    // 主线程输出日志，确保能被 App 的文件日志捕获
    Debug.Log($"[OpenTrack] listening on {cfg.OpenTrackHost}:{cfg.OpenTrackPort}");
  }

  void Update() {
    // 后台线程不直接打印日志（logMessageReceived 收不到），统一放到主线程输出
    if (_error != null) {
      Debug.LogError("[OpenTrack] receiver error: " + _error);
      _error = null;
    }
    if (isReceiving && !_loggedFirstPacket) {
      _loggedFirstPacket = true;
      Vector3 p;
      Quaternion q;
      TryGetPose(out p, out q);
      Debug.Log($"[OpenTrack] receiving pose: position={p} rotation={q.eulerAngles}");
    }
  }

  void OnDestroy() {
    StopListening();
    if (_instance == this) _instance = null;
  }

  public void StartListening(string host, int port) {
    StopListening();
    IPAddress addr;
    if (!IPAddress.TryParse(host ?? "", out addr)) {
      addr = IPAddress.Loopback;
    }
    _running = true;
    var localEp = new IPEndPoint(addr, port);
    _thread = new Thread(ReceiveLoop) { IsBackground = true, Name = "OpenTrackUDP" };
    _thread.Start(localEp);
  }

  public void StopListening() {
    _running = false;
    try { _udp?.Close(); } catch { }
    if (_thread != null && _thread.IsAlive) {
      try { _thread.Join(500); } catch { }
    }
    _thread = null;
    _udp = null;
  }

  private void ReceiveLoop(object state) {
    var localEp = (IPEndPoint)state;
    try {
      _udp = new UdpClient();
      _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
      _udp.Client.Bind(localEp);

      var remote = new IPEndPoint(IPAddress.Any, 0);
      while (_running) {
        byte[] data;
        try {
          data = _udp.Receive(ref remote);
        } catch (SocketException) {
          break; // 主线程 Close() 会中断阻塞的 Receive()
        } catch (ObjectDisposedException) {
          break;
        }
        if (data == null || data.Length < 48) continue;

        if (!BitConverter.IsLittleEndian) {
          for (int i = 0; i < 6; i++) Array.Reverse(data, i * 8, 8);
        }
        double x = BitConverter.ToDouble(data, 0);
        double y = BitConverter.ToDouble(data, 8);
        double z = BitConverter.ToDouble(data, 16);
        double yaw = BitConverter.ToDouble(data, 24);
        double pitch = BitConverter.ToDouble(data, 32);
        double roll = BitConverter.ToDouble(data, 40);

        // 此处只做纯数学运算，可安全地在后台线程执行
        var pos = new Vector3((float)x * _scale, (float)y * _scale, (float)z * _scale);
        // Unity 欧拉角顺序为 (x=pitch, y=yaw, z=roll)；opentrack 的 pitch 正值朝上，
        // 而 Unity 绕 X 轴正旋转朝下，因此 pitch 取反
        var rot = Quaternion.Euler((float)-pitch, (float)yaw, (float)roll);

        lock (_lock) {
          _position = pos;
          _rotation = rot;
          _hasData = true;
        }
        isReceiving = true;
      }
    } catch (Exception e) {
      // 交给主线程的 Update 打印，避免后台线程日志丢失
      _error = e.Message;
    } finally {
      try { _udp?.Close(); } catch { }
    }
  }

  /// <summary>主线程读取最新姿态；若尚未收到数据包则返回 false。</summary>
  public bool TryGetPose(out Vector3 position, out Quaternion rotation) {
    lock (_lock) {
      position = _position;
      rotation = _rotation;
      return _hasData;
    }
  }
}
