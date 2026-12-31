using UnityEngine;

/// 球面画面：把桌面纹理铺在以相机为球心的局部球面上。
/// 只保留经纬度位置与半径，滚转恒为 0；纬度限制在 ±75°，避免万向锁。
public class SphereScreen : MonoBehaviour {
  /// 纬度裁剪上限（度），来自 config.json 的 MaxLatitude，缺省 75
  static float maxLatitude {
    get {
      var v = Config.instance != null ? Config.instance.MaxLatitude : 0f;
      return v > 0f ? Mathf.Min(v, 89f) : 75f;
    }
  }
  const float MAX_HALF_ANGLE = 80f;   // 单个方向上的最大半张角，避免半径极小时球面自身缠绕
  const float MIN_RADIUS = 0.1f;
  const float MAX_RADIUS = 10f;
  const int SEG_X = 48;
  const int SEG_Y = 27;

  public Vector3 sphereCenter;
  public float radius = 2f;
  public float arcWidth = 1.3f;   // 画面在球面上的水平弧长（米），随整体缩放变化
  public float arcHeight = 0.73f; // 画面在球面上的垂直弧长（米）
  public float uvRotation;        // 显示器物理旋转角（度），仅用于对齐纹理
  public float yaw;               // 经度（度）
  public float pitch;             // 纬度（度），限制 ±75°

  // 布局基准（由显示器布局决定）与用户拖拽偏移分开保存，
  // 这样整体缩放时所有屏幕的角尺寸与角位置同步变化，相邻关系不会被打乱
  public float baseYaw;
  public float basePitch;
  public float baseArcWidth = 1.3f;
  public float baseArcHeight = 0.73f;
  public float dragYaw;
  public float dragPitch;
  public float zoom = 1f;

  Mesh mesh;

  public Quaternion centerRotation => Quaternion.Euler(pitch, yaw, 0f);

  /// 由布局基准 + 拖拽偏移 + 整体缩放计算最终角度与弧长
  void ApplyLayout() {
    arcWidth = baseArcWidth * zoom;
    arcHeight = baseArcHeight * zoom;
    yaw = baseYaw * zoom + dragYaw;
    pitch = Mathf.Clamp(basePitch * zoom + dragPitch, -maxLatitude, maxLatitude);
    Rebuild();
  }

  /// 设置布局基准（多屏时由 MonitorManager 逐屏计算）
  public void SetLayout(float baseYaw, float basePitch, float baseArcWidth, float baseArcHeight) {
    this.baseYaw = baseYaw;
    this.basePitch = basePitch;
    this.baseArcWidth = baseArcWidth;
    this.baseArcHeight = baseArcHeight;
    ApplyLayout();
  }

  /// 改变整体缩放：所有屏幕按同一比例放大/缩小，相邻关系保持不变
  public void SetZoom(float zoom) {
    this.zoom = Mathf.Clamp(zoom, 0.2f, 5f);
    ApplyLayout();
  }

  /// 用户拖拽：在当前角度上叠加偏移（同样按整体缩放生效）
  public void OffsetCenter(float dYaw, float dPitch) {
    this.dragYaw += dYaw;
    this.dragPitch += dPitch;
    ApplyLayout();
  }

  /// 复位拖拽偏移与缩放
  public void ResetView() {
    this.dragYaw = 0f;
    this.dragPitch = 0f;
    this.zoom = 1f;
    ApplyLayout();
  }

  /// u/v 为纹理坐标（0~1），返回从球心指向该点的单位方向
  public Vector3 DirectionAt(float u, float v) {
    var wAng = (arcWidth / radius) * Mathf.Rad2Deg;
    var hAng = (arcHeight / radius) * Mathf.Rad2Deg;
    return Direction((u - 0.5f) * wAng, (v - 0.5f) * hAng);
  }

  public void Initialize(Vector3 center, float radius, float arcWidth, float arcHeight, float uvRotation) {
    this.sphereCenter = center;
    this.radius = Mathf.Clamp(radius, MIN_RADIUS, MAX_RADIUS);
    this.baseArcWidth = arcWidth;
    this.baseArcHeight = arcHeight;
    this.uvRotation = uvRotation;
    this.baseYaw = 0f;
    this.basePitch = 0f;
    this.dragYaw = 0f;
    this.dragPitch = 0f;
    this.zoom = 1f;
    ApplyLayout();
  }

  /// 直接设置布局基准的经纬度（纬度超出 ±75° 时截断）
  public void SetCenter(float yaw, float pitch) {
    this.baseYaw = yaw;
    this.basePitch = pitch;
    ApplyLayout();
  }

  /// 改变球面半径
  public void SetRadius(float radius) {
    this.radius = Mathf.Clamp(radius, MIN_RADIUS, MAX_RADIUS);
    Rebuild();
  }

  Vector3 Direction(float aDeg, float bDeg) {
    var rot = centerRotation;
    var right = rot * Vector3.right;
    var up = rot * Vector3.up;
    var forward = rot * Vector3.forward;

    // 把面板内的偏移按显示器旋转角整体旋转（竖屏等）
    var r = uvRotation * Mathf.Deg2Rad;
    var a = aDeg * Mathf.Deg2Rad;
    var b = bDeg * Mathf.Deg2Rad;
    var a2 = (a * Mathf.Cos(r) - b * Mathf.Sin(r)) * Mathf.Rad2Deg;
    var b2 = (a * Mathf.Sin(r) + b * Mathf.Cos(r)) * Mathf.Rad2Deg;
    a2 = Mathf.Clamp(a2, -MAX_HALF_ANGLE, MAX_HALF_ANGLE);
    b2 = Mathf.Clamp(b2, -MAX_HALF_ANGLE, MAX_HALF_ANGLE);

    return (Quaternion.AngleAxis(a2, up) * (Quaternion.AngleAxis(-b2, right) * forward)).normalized;
  }

  /// 判断从球心出发的方向是否落在画面范围内（用于鼠标拾取）
  public bool ContainsDirection(Vector3 worldDir) {
    var local = Quaternion.Inverse(centerRotation) * worldDir.normalized;
    var aDeg = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
    var bDeg = Mathf.Atan2(local.y, local.z) * Mathf.Rad2Deg;
    // 撤销显示器旋转，还原到面板自身坐标
    var r = uvRotation * Mathf.Deg2Rad;
    var a = aDeg * Mathf.Deg2Rad;
    var b = bDeg * Mathf.Deg2Rad;
    var a2 = (a * Mathf.Cos(r) + b * Mathf.Sin(r)) * Mathf.Rad2Deg;
    var b2 = (-a * Mathf.Sin(r) + b * Mathf.Cos(r)) * Mathf.Rad2Deg;
    var wAng = (arcWidth / radius) * Mathf.Rad2Deg;
    var hAng = (arcHeight / radius) * Mathf.Rad2Deg;
    return Mathf.Abs(a2) <= wAng / 2f && Mathf.Abs(b2) <= hAng / 2f;
  }

  public void Rebuild() {
    if (mesh == null) mesh = new Mesh { name = "SphereScreen" };
    mesh.Clear();

    var wAng = (arcWidth / radius) * Mathf.Rad2Deg;
    var hAng = (arcHeight / radius) * Mathf.Rad2Deg;

    var count = (SEG_X + 1) * (SEG_Y + 1);
    var verts = new Vector3[count];
    var normals = new Vector3[count];
    var uvs = new Vector2[count];
    var tris = new int[SEG_X * SEG_Y * 6];

    var origin = this.transform.position;
    var k = 0;
    for (var iy = 0; iy <= SEG_Y; iy++) {
      var v = iy / (float)SEG_Y;
      for (var ix = 0; ix <= SEG_X; ix++) {
        var u = ix / (float)SEG_X;
        var dir = Direction((u - 0.5f) * wAng, (v - 0.5f) * hAng);
        verts[k] = sphereCenter + dir * radius - origin;
        normals[k] = -dir; // 法线朝向球心，从球心看是正面
        uvs[k] = new Vector2(u, v);
        k++;
      }
    }

    var t = 0;
    for (var iy = 0; iy < SEG_Y; iy++) {
      for (var ix = 0; ix < SEG_X; ix++) {
        var i0 = iy * (SEG_X + 1) + ix;
        var i1 = i0 + 1;
        var i2 = i0 + (SEG_X + 1);
        var i3 = i2 + 1;
        tris[t++] = i0; tris[t++] = i2; tris[t++] = i1;
        tris[t++] = i1; tris[t++] = i2; tris[t++] = i3;
      }
    }

    mesh.vertices = verts;
    mesh.normals = normals;
    mesh.uv = uvs;
    mesh.triangles = tris;
    mesh.RecalculateBounds();

    var filter = GetComponent<MeshFilter>();
    if (filter == null) filter = gameObject.AddComponent<MeshFilter>();
    filter.sharedMesh = mesh;
  }
}
