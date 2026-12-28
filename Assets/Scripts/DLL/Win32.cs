using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static class Win32 {
  [DllImport("user32.dll")]
  public static extern int GetActiveWindow();
  [DllImport("user32.dll")]
  public static extern int SetWindowLongA(int hwnd, int index, long style);

  public const int GWL_STYLE = -16;
  public const long WS_VISIBLE = 0x10000000;
  public const long WS_POPUP = unchecked((int)0x80000000);
  public const long WS_OVERLAPPEDWINDOW = 0x00CF0000;

  public const uint SWP_NOSIZE = 0x0001;
  public const uint SWP_NOMOVE = 0x0002;
  public const uint SWP_NOZORDER = 0x0004;
  public const uint SWP_NOACTIVATE = 0x0010;
  public const uint SWP_FRAMECHANGED = 0x0020;
  public const uint SWP_SHOWWINDOW = 0x0040;

  public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
  public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

  [StructLayout(LayoutKind.Sequential)]
  public struct RECT {
    public int left;
    public int top;
    public int right;
    public int bottom;
  }

  public struct Monitor {
    public string name;
    public string device;
    public RECT rect;
    public bool primary;
  }

  // MONITORINFOEX：用于枚举显示器并拿到设备名
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
  struct MONITORINFOEX {
    public int cbSize;
    public RECT rcMonitor;
    public RECT rcWork;
    public int dwFlags;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
  }

  delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr lprcMonitor, IntPtr data);

  [DllImport("user32.dll")]
  static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

  [DllImport("user32.dll", EntryPoint = "GetMonitorInfo", CharSet = CharSet.Auto)]
  static extern bool GetMonitorInfoEx(IntPtr hMonitor, ref MONITORINFOEX lpmi);

  [DllImport("user32.dll")]
  public static extern IntPtr MonitorFromWindow(IntPtr hwnd, int dwFlags);

  const int MONITOR_DEFAULTTONEAREST = 2;

  /// 枚举所有显示器（带友好名称、矩形、是否主显示器）
  public static List<Monitor> GetMonitors() {
    var result = new List<Monitor>();
    EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMonitor, hdc, lprc, data) => {
      var info = new MONITORINFOEX();
      info.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
      if (GetMonitorInfoEx(hMonitor, ref info)) {
        result.Add(new Monitor {
          name = info.szDevice ?? "",
          device = info.szDevice,
          rect = info.rcMonitor,
          primary = (info.dwFlags & 1) != 0,
        });
      }
      return true;
    }, IntPtr.Zero);
    return result;
  }

  /// 窗口当前所在显示器的矩形（虚拟桌面坐标，与 shremdup 一致）
  public static bool TryGetMonitorRect(IntPtr hwnd, out RECT rect) {
    rect = new RECT();
    if (hwnd == IntPtr.Zero) return false;
    var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
    if (monitor == IntPtr.Zero) return false;
    // 复用 MONITORINFOEX（其前缀与 MONITORINFO 一致）
    var info = new MONITORINFOEX();
    info.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
    if (!GetMonitorInfoEx(monitor, ref info)) return false;
    rect = info.rcMonitor;
    return true;
  }

  public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

  [DllImport("user32.dll")]
  static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
  [DllImport("user32.dll")]
  static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
  [DllImport("user32.dll")]
  static extern bool IsWindowVisible(IntPtr hWnd);

  [DllImport("user32.dll")]
  public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
  [DllImport("user32.dll")]
  public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
  [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
  static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
  [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
  static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

  /// 按本进程 ID 找到自己的主窗口（比 GetActiveWindow 可靠）
  public static IntPtr GetOwnWindow() {
    var pid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
    var found = IntPtr.Zero;
    EnumWindows((hWnd, lParam) => {
      uint wpid;
      GetWindowThreadProcessId(hWnd, out wpid);
      if (wpid != pid || !IsWindowVisible(hWnd)) return true;
      RECT r;
      if (!GetWindowRect(hWnd, out r)) return true;
      if (r.right - r.left <= 0 || r.bottom - r.top <= 0) return true;
      found = hWnd;
      return false;
    }, IntPtr.Zero);
    return found;
  }

  public static bool TryGetWindowRect(IntPtr hWnd, out RECT rect) {
    rect = new RECT();
    return hWnd != IntPtr.Zero && GetWindowRect(hWnd, out rect);
  }

  [StructLayout(LayoutKind.Sequential)]
  public struct POINT {
    public int x;
    public int y;
  }

  public const int VK_LBUTTON = 0x01;

  [DllImport("user32.dll")]
  public static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")]
  public static extern short GetAsyncKeyState(int vKey);
  [DllImport("user32.dll")]
  public static extern IntPtr GetForegroundWindow();

  [StructLayout(LayoutKind.Sequential)]
  public struct CURSORINFO {
    public int cbSize;
    public int flags;
    public IntPtr hCursor;
    public POINT ptScreenPos;
  }

  [StructLayout(LayoutKind.Sequential)]
  public struct ICONINFO {
    public bool fIcon;
    public int xHotspot;
    public int yHotspot;
    public IntPtr hbmMask;
    public IntPtr hbmColor;
  }

  [DllImport("user32.dll")]
  static extern bool GetCursorInfo(ref CURSORINFO pci);
  [DllImport("user32.dll")]
  static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
  [DllImport("gdi32.dll")]
  static extern bool DeleteObject(IntPtr hObject);

  /// 读取系统光标位置与热点（热点为光标位图内坐标，Windows 光标原点）
  public static bool TryGetCursorInfo(out POINT pos, out int hotspotX, out int hotspotY) {
    pos = new POINT();
    hotspotX = 0;
    hotspotY = 0;
    var ci = new CURSORINFO();
    ci.cbSize = Marshal.SizeOf(typeof(CURSORINFO));
    if (!GetCursorInfo(ref ci)) return false;
    pos = ci.ptScreenPos;
    ICONINFO ii;
    if (GetIconInfo(ci.hCursor, out ii)) {
      hotspotX = ii.xHotspot;
      hotspotY = ii.yHotspot;
      if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
      if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
    }
    return true;
  }

  /// 切换无边框样式（用于自己做全屏，避免 Unity 全屏跳回默认屏）
  public static void SetBorderless(IntPtr hWnd, bool borderless) {
    if (hWnd == IntPtr.Zero) return;
    long style = borderless ? (WS_POPUP | WS_VISIBLE) : (WS_OVERLAPPEDWINDOW | WS_VISIBLE);
    SetWindowLongPtr(hWnd, GWL_STYLE, new IntPtr(style));
    SetWindowPos(hWnd, IntPtr.Zero, 0, 0, 0, 0,
      SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
  }
}
