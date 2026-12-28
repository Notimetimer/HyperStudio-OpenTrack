using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;

namespace HyperDesktopDuplication {
  public class HDD_Monitor : MonoBehaviour {
    [DllImport("Kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    static extern IntPtr OpenFileMapping(int dwDesiredAccess, bool bInheritHandle, string lpName);
    [DllImport("Kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    static extern IntPtr CreateFileMappingA(int hFile, IntPtr lpAttributes, int flProtect, int dwMaxSizeHi, int dwMaxSizeLow, string lpName);
    [DllImport("Kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    static extern IntPtr MapViewOfFile(IntPtr hFileMappingObject, int dwDesiredAccess, int dwFileOffsetHigh, int dwFileOffsetLow, int dwNumberOfBytesToMap);
    [DllImport("Kernel32.dll", CharSet = CharSet.Auto)]
    static extern bool UnmapViewOfFile(IntPtr pvBaseAddress);
    [DllImport("Kernel32.dll", CharSet = CharSet.Auto)]
    static extern bool CloseHandle(IntPtr handle);
    const int FILE_MAP_ALL_ACCESS = ((0x000F0000) | 0x0001 | 0x0002 | 0x0004 | 0x0008 | 0x0010);

    enum State {
      Idle,
      CreateCapture,
      TakeCapture,
      TakeCaptureDone,
    }

    State state = State.Idle;
    Shremdup.Shremdup.ShremdupClient client;
    IntPtr handle;
    IntPtr address;
    int bufSize;
    Texture2D texture;
    string filename; // name of shared memory
    Transform mouse;
    (int, int) mousePixelPosition;
    Vector2 mousePixelSize = new Vector2(1, 1);
    Shremdup.PointerShape pointerShapeCache;
    Material mouseMaterial;
    Shremdup.DisplayInfo info;
    DesktopRenderer desktopRenderer;
    SphereScreen screen;
    bool destroyed;
    Texture2D dotTexture;
    int diagFrames;

    public int id { get; private set; } = 0;
    public int pixelWidth => (int)this.info.PixelWidth;
    public int pixelHeight => (int)this.info.PixelHeight;
    public int rotation => this.info.Rotation;
    public bool portrait => this.rotation == 2 || this.rotation == 4;
    public bool landscape => this.rotation == 1 || this.rotation == 3;
    public int width => this.portrait ? this.info.Bottom - this.info.Top : this.info.Right - this.info.Left;
    public int height => this.portrait ? this.info.Right - this.info.Left : this.info.Bottom - this.info.Top;

    public void Setup(Shremdup.Shremdup.ShremdupClient client, int id, Shremdup.DisplayInfo info, string filenamePrefix) {
      this.client = client;
      this.id = id;
      this.filename = $"{filenamePrefix}-{id}";
      this.info = info;
      this.pointerShapeCache = new Shremdup.PointerShape();
      this.destroyed = false;

      this.mouse = this.transform.Find("MouseRenderer");
      this.mouseMaterial = this.mouse.GetComponent<Renderer>().material;
      this.desktopRenderer = this.GetComponentInChildren<DesktopRenderer>();

      this.bufSize = this.pixelWidth * this.pixelHeight * 4; // 4 for BGRA32
      this.texture = new Texture2D(this.portrait ? this.pixelHeight : this.pixelWidth, this.portrait ? this.pixelWidth : this.pixelHeight, TextureFormat.BGRA32, false);
      this.desktopRenderer.GetComponent<Renderer>().material.mainTexture = this.texture;
      Logger.Log($"display {this.id}: texture created with size: {this.pixelWidth}x{this.pixelHeight}");
      // 球面画面：以相机为球心，对角视场固定，滚转恒为 0
      var desktop = this.desktopRenderer.transform;
      desktop.localPosition = Vector3.zero;
      desktop.localRotation = Quaternion.identity;
      desktop.localScale = Vector3.one;
      this.transform.localPosition = Vector3.zero;
      this.transform.localRotation = Quaternion.identity;
      this.transform.localScale = Vector3.one;

      var cfg = Config.instance;
      var radius = cfg.SphereRadius > 0 ? Mathf.Clamp(cfg.SphereRadius, 0.1f, 10f) : 1f;
      var fov = cfg.ScreenDiagonalFov > 0 ? cfg.ScreenDiagonalFov : 43f;
      var aspect = (float)this.width / Mathf.Max(1, this.height);
      var diagonal = radius * fov * Mathf.Deg2Rad;
      var arcWidth = diagonal / Mathf.Sqrt(1f + 1f / (aspect * aspect));
      var sphereCenter = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
      this.screen = this.desktopRenderer.gameObject.AddComponent<SphereScreen>();
      this.screen.Initialize(sphereCenter, radius, arcWidth, arcWidth / aspect, this.rotation * 90 - 90);

      // 球面模式下不再使用平面碰撞体（鼠标拾取改为射线与球面片求交）
      var box = this.desktopRenderer.GetComponent<Collider>();
      if (box != null) Destroy(box);

      this.CreateCapture();
    }

    async void CreateCapture() {
      this.state = State.CreateCapture;

      await client.CreateCaptureAsync(new Shremdup.CreateCaptureRequest { Id = (uint)this.id, Name = filename, Open = false });

      this.handle = OpenFileMapping(FILE_MAP_ALL_ACCESS, false, filename);
      if (handle == IntPtr.Zero) {
        Logger.Log($"display {this.id}: OpenFileMapping() failed: {Marshal.GetLastWin32Error()}");
        return;
      }

      this.address = MapViewOfFile(handle, FILE_MAP_ALL_ACCESS, 0, 0, this.bufSize);
      if (address == IntPtr.Zero) {
        Logger.Log($"display {this.id}: MapViewOfFile() failed");
        return;
      }

      this.TakeCapture();
    }

    async void TakeCapture() {
      this.state = State.TakeCapture;

      try {
        var res = await client.TakeCaptureAsync(new Shremdup.TakeCaptureRequest { Id = (uint)this.id });

        // don't access memory if this is destroyed
        // to avoid crash
        if (this.destroyed) return;

        if (res.DesktopUpdated) {
          // load from shared memory
          texture.LoadRawTextureData(address, bufSize);
          texture.Apply();
        }

        if (res.PointerPosition != null) {
          // 记录指针像素坐标（仅用于光标形状蒙版），位置由系统光标决定
          var pos = res.PointerPosition;
          this.mousePixelPosition = (pos.X, pos.Y);
        }

        if (res.PointerShape != null) {
          // update mouse shape
          var shape = res.PointerShape;
          this.pointerShapeCache = shape;
          switch (shape.ShapeType) {
            case 1: {
                // DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MONOCHROME
                // IMPORTANT: cursor height = shape.Height / 2
                var cursorTexture = new Texture2D((int)shape.Width, (int)shape.Height / 2, TextureFormat.ARGB32, false);
                var raw = shape.Data.ToByteArray();
                var shift = raw.Length / 2; // use the second half of the raw buffer
                var pixelCount = (int)shape.Width * (int)shape.Height / 2;
                var textureBuffer = new byte[pixelCount * 4];
                for (var i = 0; i < pixelCount; ++i) {
                  var bitMask = (byte)(0b10000000 >> (i % 8)); // 8 pixels per byte
                  var andMask = (byte)(raw[i / 8] & bitMask);
                  var xorMask = (byte)(raw[i / 8 + shift] & bitMask);

                  // IMPORTANT: masks only affect RGB, not A
                  if (andMask != 0 && xorMask != 0) {
                    // if AND and XOR: (any AND 1) XOR 1 => invert any, this shouldn't happen
                    Logger.Log("AND and XOR: any xor 1 == invert, this shouldn't happen");
                  } else if (andMask != 0 && xorMask == 0) {
                    // if AND and not XOR: (any AND 1) XOR 0 => any, transparent
                    textureBuffer[i * 4] = 0; // just set alpha to 0
                  } else if (andMask == 0 && xorMask != 0) {
                    // if not AND and XOR: (any AND 0) XOR 1 => 1, all one, white
                    textureBuffer[i * 4] = 255;
                    textureBuffer[i * 4 + 1] = 255;
                    textureBuffer[i * 4 + 2] = 255;
                    textureBuffer[i * 4 + 3] = 255;
                  } else if (andMask == 0 && xorMask == 0) {
                    // if not AND and not XOR: (any AND 0) XOR 0 == 0, all zero, black
                    textureBuffer[i * 4] = 255; // A is not affected by masks
                    textureBuffer[i * 4 + 1] = 0;
                    textureBuffer[i * 4 + 2] = 0;
                    textureBuffer[i * 4 + 3] = 0;
                  }
                }
                cursorTexture.SetPixelData(textureBuffer, 0);
                cursorTexture.Apply();
                this.mouseMaterial.mainTexture = cursorTexture;
                this.SetMouseScale(shape.Width, shape.Height / 2);
                break;
              }
            case 2: {
                // DXGI_OUTDUPL_POINTER_SHAPE_TYPE_COLOR
                var cursorTexture = new Texture2D((int)shape.Width, (int)shape.Height, TextureFormat.ARGB32, false);
                cursorTexture.SetPixelData(shape.Data.ToByteArray(), 0);
                cursorTexture.Apply();
                this.mouseMaterial.mainTexture = cursorTexture;
                this.SetMouseScale(shape.Width, shape.Height);
                break;
              }
            case 4: {
                // DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MASKED_COLOR
                // will update pointer shape with mask below
                break;
              }
            default: {
                Logger.Log($"display {this.id}: unknown pointer shape type {shape.ShapeType}");
                break;
              }
          }
        }

        if (this.pointerShapeCache.ShapeType == 4 && (res.DesktopUpdated || res.PointerPosition != null || res.PointerShape != null)) {
          // DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MASKED_COLOR
          this.UpdatePointerShapeWithMask();
        }
      } catch (Exception e) {
        Logger.Log($"display {this.id}: TakeCapture failed: {e}");
      }

      this.state = State.TakeCaptureDone;
    }

    void UpdatePointerShapeWithMask() {
      var shape = this.pointerShapeCache;
      var cursorTexture = this.mouseMaterial.mainTexture as Texture2D; // check if we can reuse the existing texture
      if (cursorTexture == null || cursorTexture.width != shape.Width || cursorTexture.height != shape.Height)
        cursorTexture = new Texture2D((int)shape.Width, (int)shape.Height, TextureFormat.ARGB32, false);
      var raw = shape.Data.ToByteArray();
      for (var i = 0; i < raw.Length; i += 4) {
        var cursorPixelIndex = i / 4;
        var desktopX = (cursorPixelIndex % (int)shape.Width) + this.mousePixelPosition.Item1;
        var desktopY = (cursorPixelIndex / (int)shape.Width) + this.mousePixelPosition.Item2;
        var desktopPixelOffset = desktopX + (long)desktopY * this.pixelWidth;
        var desktopPixelAddress = ((long)this.address) + desktopPixelOffset * 4;
        // desktop pixel
        byte r, g, b;
        unsafe {
          // desktop pixel format is BGRA
          b = *(byte*)(desktopPixelAddress);
          g = *(byte*)(desktopPixelAddress + 1);
          r = *(byte*)(desktopPixelAddress + 2);
        }
        if (raw[i] == 0xFF) {
          // XOR with the desktop pixel
          raw[i] = 255;
          raw[i + 1] ^= r;
          raw[i + 2] ^= g;
          raw[i + 3] ^= b;
        }
        // else: transparent, just keep the the alpha channel `raw[i]` to 0
      }
      cursorTexture.SetPixelData(raw, 0);
      cursorTexture.Apply();
      this.mouseMaterial.mainTexture = cursorTexture;
      this.SetMouseScale(shape.Width, shape.Height);
    }

    /// 把光标像素尺寸换算成球面上的实际尺寸
    void SetMouseScale(float pixelWidth, float pixelHeight) {
      this.mousePixelSize = new Vector2(pixelWidth, pixelHeight);
      var metersPerPixel = this.screen != null
        ? this.screen.arcWidth / Mathf.Max(1, this.pixelWidth)
        : 0.01f;
      this.mouse.transform.localScale = new Vector3(pixelWidth * metersPerPixel, pixelHeight * metersPerPixel, 1);
    }

    void Update() {
      // call take capture in Update to control the request interval
      if (this.state == State.TakeCaptureDone && this.desktopRenderer.visible) this.TakeCapture();
      UpdateMouseFromSystem();
    }

    /// 直接用系统光标坐标与热点决定虚拟光标位置，并贴合球面
    void UpdateMouseFromSystem() {
      if (this.screen == null || this.mouse == null) return;

      Win32.POINT p;
      int hx, hy;
      if (!Win32.TryGetCursorInfo(out p, out hx, out hy)) return;

      var localX = p.x - this.info.Left;
      var localY = p.y - this.info.Top;
      var inside = localX >= 0 && localX < this.pixelWidth && localY >= 0 && localY < this.pixelHeight;
      this.mouse.gameObject.SetActive(inside);
      if (!inside) return;

      // 让光标热点落在指针处：四边形以中心为原点，需补偿 (半个尺寸 - 热点)
      // 额外的 CursorOffsetX/Y 用于修正固定的像素级偏差
      var offsetX = Config.instance.CursorOffsetX;
      var offsetY = Config.instance.CursorOffsetY;
      var metersPerPixel = this.screen.arcWidth / Mathf.Max(1, this.pixelWidth);

      float u, v;
      if (Config.instance.CursorDotMode) {
        // 点模式：不加任何锚点补偿，直接画一个小方块验证映射本身
        u = localX / (float)Mathf.Max(1, this.pixelWidth);
        v = 1f - localY / (float)Mathf.Max(1, this.pixelHeight);
        this.mouse.transform.localScale = Vector3.one * (40f * metersPerPixel);
        if (this.dotTexture == null) {
          this.dotTexture = new Texture2D(1, 1, TextureFormat.ARGB32, false);
          this.dotTexture.SetPixel(0, 0, Color.white);
          this.dotTexture.Apply();
          Logger.Log($"[Cursor] dot mode active, size=40px ({40f * metersPerPixel:F4}m)");
        }
        this.mouseMaterial.mainTexture = this.dotTexture;
        this.mouseMaterial.color = Color.magenta;
      } else {
        u = (localX - hx + this.mousePixelSize.x / 2f + offsetX) / Mathf.Max(1, this.pixelWidth);
        v = 1f - (localY - hy + this.mousePixelSize.y / 2f + offsetY) / Mathf.Max(1, this.pixelHeight);
        this.mouseMaterial.color = Color.white;
      }
      u = Mathf.Clamp01(u);
      v = Mathf.Clamp01(v);

      var dir = this.screen.DirectionAt(u, v);
      this.mouse.position = this.screen.sphereCenter + dir * (this.screen.radius * 0.997f);
      this.mouse.rotation = Quaternion.LookRotation(dir);

      if (Config.instance.CursorDotMode && (++this.diagFrames % 60 == 0)) {
        Logger.Log($"[CursorDbg] p=({p.x},{p.y}) hotspot=({hx},{hy}) info=({this.info.Left},{this.info.Top}) size={this.pixelWidth}x{this.pixelHeight} local=({localX},{localY}) uv=({u:F3},{v:F3}) active={this.mouse.gameObject.activeSelf}");
      }
    }

    public void DestroyMonitor() {
      if (this.destroyed) return;
      this.destroyed = true;

      // first, set to idle to prevent further updates
      this.state = State.Idle;

      // close shared memory file
      if (address != IntPtr.Zero && !UnmapViewOfFile(address)) {
        Logger.Log($"display {this.id}: UnmapViewOfFile() failed");
        Logger.Log(Marshal.GetLastWin32Error());
      }
      if (handle != IntPtr.Zero && !CloseHandle(handle)) {
        Logger.Log($"display {this.id}: CloseHandle() failed");
        Logger.Log(Marshal.GetLastWin32Error());
      }

      // stop server capture
      try {
        client.DeleteCapture(new Shremdup.DeleteCaptureRequest { Id = (uint)this.id });
        Logger.Log($"display {this.id}: capture deleted");
      } catch (Exception e) {
        Logger.Log($"display {this.id}: delete capture failed: {e}");
      }
    }

    void OnDestroy() {
      if (!this.destroyed)
        this.DestroyMonitor();
    }
  }
}
