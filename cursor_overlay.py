"""把光标画进桌面像素的叠加层（供 HyperStudio 的球面投影使用）。

背景：DXGI Desktop Duplication / GDI BitBlt 都不包含 GPU 硬件光标层，但都包含
DWM 合成后的窗口像素。所以这里用一个 click-through 的逐像素透明窗口，把光标位图
贴在指针热点处 —— 任何抓屏都会把光标一起录进去，且与桌面内容同帧、同坐标系，
不需要再做"系统光标 -> 屏内像素 -> 球面 uv"的换算。

用法：
  cursor_overlay.exe                 # 跟随指针绘制光标
  cursor_overlay.exe --watch HyperStudio   # 并跟随该进程生命周期：它退出时本程序也退出
  Ctrl+C 或关闭控制台窗口即可停止

注意：
  - 物理屏上会看到系统硬件光标与这个叠加光标重合（相差 1 帧，快速甩动时有轻微拖影）；
  - 虚拟屏（GlideX 等）驱动本身会把光标合成进画面，叠加层会让它变成两层；
  - 不要给本窗口设 WDA_EXCLUDEFROMCAPTURE，否则会被录屏排除。
"""

import ctypes
import ctypes.wintypes as w
import sys
import time

user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32
kernel32 = ctypes.windll.kernel32

WS_POPUP = 0x80000000
WS_EX_LAYERED = 0x00080000
WS_EX_TRANSPARENT = 0x00000020
WS_EX_TOOLWINDOW = 0x00000080
WS_EX_NOACTIVATE = 0x08000000
WS_EX_TOPMOST = 0x00000008

SW_SHOWNOACTIVATE = 4
SW_HIDE = 0

ULW_ALPHA = 0x00000002
AC_SRC_OVER = 0x00
AC_SRC_ALPHA = 0x01

BI_RGB = 0
DIB_RGB_COLORS = 0

PM_REMOVE = 0x0001
WM_QUIT = 0x0012

CURSOR_SHOWING = 0x0001
MONITOR_DEFAULTTONEAREST = 2
MDT_EFFECTIVE_DPI = 0
SM_CXCURSOR = 13

TH32CS_SNAPPROCESS = 0x00000002
INVALID_HANDLE_VALUE = ctypes.c_void_p(-1).value
SYNCHRONIZE = 0x00100000
PROCESS_TERMINATE = 0x0001
WAIT_TIMEOUT = 0x00000102

HWND_TOPMOST = ctypes.c_void_p(-1)
GW_HWNDPREV = 3
SWP_NOSIZE = 0x0001
SWP_NOMOVE = 0x0002
SWP_NOACTIVATE = 0x0010

VERSION = "2026-12-29 zorder-fix"

VK_LBUTTON = 0x01


class CURSORINFO(ctypes.Structure):
  _fields_ = [
    ("cbSize", w.DWORD),
    ("flags", w.DWORD),
    ("hCursor", w.HANDLE),
    ("ptScreenPos", w.POINT),
  ]


class ICONINFO(ctypes.Structure):
  _fields_ = [
    ("fIcon", w.BOOL),
    ("xHotspot", w.DWORD),
    ("yHotspot", w.DWORD),
    ("hbmMask", w.HANDLE),
    ("hbmColor", w.HANDLE),
  ]


class BLENDFUNCTION(ctypes.Structure):
  _fields_ = [
    ("BlendOp", ctypes.c_ubyte),
    ("BlendFlags", ctypes.c_ubyte),
    ("SourceConstantAlpha", ctypes.c_ubyte),
    ("AlphaFormat", ctypes.c_ubyte),
  ]


class BITMAP(ctypes.Structure):
  _fields_ = [
    ("bmType", w.LONG),
    ("bmWidth", w.LONG),
    ("bmHeight", w.LONG),
    ("bmWidthBytes", w.LONG),
    ("bmPlanes", w.WORD),
    ("bmBitsPixel", w.WORD),
    ("bmBits", ctypes.c_void_p),
  ]


class BITMAPINFOHEADER(ctypes.Structure):
  _fields_ = [
    ("biSize", w.DWORD),
    ("biWidth", w.LONG),
    ("biHeight", w.LONG),
    ("biPlanes", w.WORD),
    ("biBitCount", w.WORD),
    ("biCompression", w.DWORD),
    ("biSizeImage", w.DWORD),
    ("biXPelsPerMeter", w.LONG),
    ("biYPelsPerMeter", w.LONG),
    ("biClrUsed", w.DWORD),
    ("biClrImportant", w.DWORD),
  ]


class BITMAPINFO(ctypes.Structure):
  _fields_ = [("bmiHeader", BITMAPINFOHEADER), ("bmiColors", w.DWORD * 4)]


class WNDCLASSW(ctypes.Structure):
  _fields_ = [
    ("style", w.UINT),
    ("lpfnWndProc", ctypes.c_void_p),
    ("cbClsExtra", ctypes.c_int),
    ("cbWndExtra", ctypes.c_int),
    ("hInstance", w.HINSTANCE),
    ("hIcon", w.HICON),
    ("hCursor", w.HANDLE),
    ("hbrBackground", w.HBRUSH),
    ("lpszMenuName", w.LPCWSTR),
    ("lpszClassName", w.LPCWSTR),
  ]


class PROCESSENTRY32W(ctypes.Structure):
  _fields_ = [
    ("dwSize", w.DWORD),
    ("cntUsage", w.DWORD),
    ("th32ProcessID", w.DWORD),
    ("th32DefaultHeapID", ctypes.c_void_p),
    ("th32ModuleID", w.DWORD),
    ("cntThreads", w.DWORD),
    ("th32ParentProcessID", w.DWORD),
    ("pcPriClassBase", w.LONG),
    ("dwFlags", w.DWORD),
    ("szExeFile", w.WCHAR * 260),
  ]


WNDPROC = ctypes.WINFUNCTYPE(ctypes.c_ssize_t, w.HWND, w.UINT, w.WPARAM, w.LPARAM)

# 64 位下必须声明句柄的返回类型，否则会被截断
user32.DefWindowProcW.restype = ctypes.c_ssize_t
user32.DefWindowProcW.argtypes = [w.HWND, w.UINT, w.WPARAM, w.LPARAM]
user32.CreateWindowExW.restype = w.HWND
user32.CreateWindowExW.argtypes = [
  w.DWORD, w.LPCWSTR, w.LPCWSTR, w.DWORD,
  ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int,
  w.HWND, w.HMENU, w.HINSTANCE, ctypes.c_void_p,
]
user32.UpdateLayeredWindow.argtypes = [
  w.HWND, w.HDC, ctypes.POINTER(w.POINT), ctypes.POINTER(w.SIZE),
  w.HDC, ctypes.POINTER(w.POINT), w.DWORD, ctypes.POINTER(BLENDFUNCTION), w.DWORD,
]
user32.ShowWindow.argtypes = [w.HWND, ctypes.c_int]
user32.MonitorFromPoint.argtypes = [w.POINT, w.DWORD]
user32.MonitorFromPoint.restype = w.HMONITOR
user32.GetCursorInfo.argtypes = [ctypes.POINTER(CURSORINFO)]
user32.GetIconInfo.argtypes = [w.HANDLE, ctypes.POINTER(ICONINFO)]
user32.GetWindow.restype = w.HWND
user32.GetWindow.argtypes = [w.HWND, w.UINT]
user32.SetWindowPos.restype = w.BOOL
user32.SetWindowPos.argtypes = [
  w.HWND, w.HWND, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int, w.UINT,
]
user32.IsWindowVisible.restype = w.BOOL
user32.IsWindowVisible.argtypes = [w.HWND]
user32.GetAsyncKeyState.restype = ctypes.c_short
user32.GetAsyncKeyState.argtypes = [ctypes.c_int]
kernel32.CreateMutexW.restype = w.HANDLE
kernel32.CreateMutexW.argtypes = [ctypes.c_void_p, w.BOOL, w.LPCWSTR]
kernel32.GetModuleHandleW.restype = w.HINSTANCE
kernel32.CreateToolhelp32Snapshot.restype = w.HANDLE
kernel32.OpenProcess.restype = w.HANDLE
gdi32.CreateCompatibleDC.restype = w.HDC
gdi32.CreateCompatibleDC.argtypes = [w.HDC]
gdi32.CreateDIBSection.restype = w.HBITMAP
gdi32.CreateDIBSection.argtypes = [
  w.HDC, ctypes.POINTER(BITMAPINFO), w.UINT, ctypes.POINTER(ctypes.c_void_p), w.HANDLE, w.DWORD,
]
gdi32.SelectObject.restype = w.HGDIOBJ
gdi32.SelectObject.argtypes = [w.HDC, w.HGDIOBJ]
gdi32.DeleteObject.argtypes = [w.HGDIOBJ]
gdi32.DeleteDC.argtypes = [w.HDC]
gdi32.GetObjectW.argtypes = [w.HANDLE, ctypes.c_int, ctypes.c_void_p]
gdi32.GetDIBits.argtypes = [
  w.HDC, w.HANDLE, w.UINT, w.UINT, ctypes.c_void_p, ctypes.POINTER(BITMAPINFO), w.UINT,
]


@WNDPROC
def wnd_proc(hwnd, msg, wparam, lparam):
  return user32.DefWindowProcW(hwnd, msg, wparam, lparam)


def keep_on_top(hwnd):
  """任务栏、开始菜单等 shell 窗口同样是 topmost，且后插入的会排在我们上面，
  导致叠加光标被盖住（眼镜里就看不到光标了）。检测到上方有可见窗口时，把自己重新插回
  topmost 组的最前面；本窗口是 click-through 的，置顶不会影响点击。

  注意：z 序里我们上方常年挂着若干隐藏的 IME / tooltip 窗口，它们不算遮挡，
  所以必须向上找到第一个"可见"窗口再判断，否则会每 50ms 无意义地置顶一次。"""
  cur = user32.GetWindow(hwnd, GW_HWNDPREV)
  for _ in range(8):
    if not cur:
      return False
    if user32.IsWindowVisible(cur):
      break
    cur = user32.GetWindow(cur, GW_HWNDPREV)
  else:
    return False
  return bool(user32.SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0,
                                  SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE))


def monitor_scale(hmon):
  """当前显示器相对系统 DPI 的缩放比（125% -> 1.25）"""
  try:
    shcore = ctypes.windll.shcore
  except OSError:
    return 1.0
  dpi_x = ctypes.c_uint()
  dpi_y = ctypes.c_uint()
  if shcore.GetDpiForMonitor(hmon, MDT_EFFECTIVE_DPI, ctypes.byref(dpi_x), ctypes.byref(dpi_y)) != 0:
    return 1.0
  sys_dpi = 96
  try:
    sys_dpi = user32.GetDpiForSystem()
  except AttributeError:
    pass
  if sys_dpi <= 0:
    return 1.0
  return dpi_x.value / float(sys_dpi)


def cursor_size(scale):
  base = user32.GetSystemMetrics(SM_CXCURSOR)
  if base <= 0:
    base = 32
  return max(8, int(round(base * scale)))


def bitmap_size(hbm):
  bm = BITMAP()
  if not gdi32.GetObjectW(hbm, ctypes.sizeof(BITMAP), ctypes.byref(bm)):
    return 0, 0
  return bm.bmWidth, abs(bm.bmHeight)


def get_dibits(hdc, hbm, width, height, bpp):
  """读出位图的像素：32bpp 为 BGRA，1bpp 为蒙版位（行按 4 字节对齐）"""
  stride = width * 4 if bpp == 32 else ((width + 31) // 32) * 4
  bi = BITMAPINFO()
  bi.bmiHeader.biSize = ctypes.sizeof(BITMAPINFOHEADER)
  bi.bmiHeader.biWidth = width
  bi.bmiHeader.biHeight = -height  # 负数 = 自上而下
  bi.bmiHeader.biPlanes = 1
  bi.bmiHeader.biBitCount = bpp
  bi.bmiHeader.biCompression = BI_RGB
  buf = (ctypes.c_ubyte * (stride * height))()
  if not gdi32.GetDIBits(hdc, hbm, 0, height, buf, ctypes.byref(bi), DIB_RGB_COLORS):
    return None, stride
  return buf, stride


def build_cursor_rgba(hcursor, hdc):
  """把系统光标解码成 (width, height, BGRA 直通 alpha 缓冲区)。

  DrawIconEx 在 32 位 DIB 上不会写 alpha，会导致贴上去完全透明，所以这里直接
  从 hbmColor / hbmMask 解码：有 alpha 通道的彩色光标直接用；没有 alpha 的
  （老式彩色或单色光标）用 AND 蒙版补 alpha，单色光标再用 XOR 蒙版决定黑白。
  """
  ii = ICONINFO()
  if not user32.GetIconInfo(hcursor, ctypes.byref(ii)):
    return None
  try:
    cw = ch = 0
    mw = mh = 0
    if ii.hbmColor:
      cw, ch = bitmap_size(ii.hbmColor)
    if ii.hbmMask:
      mw, mh = bitmap_size(ii.hbmMask)

    if ii.hbmColor and cw > 0 and ch > 0:
      width, height = cw, ch
    elif ii.hbmMask and mw > 0 and mh >= 2:
      width, height = mw, mh // 2
    else:
      return None

    rgba = bytearray(width * height * 4)

    color_buf = None
    color_stride = width * 4
    if ii.hbmColor:
      buf, color_stride = get_dibits(hdc, ii.hbmColor, width, height, 32)
      if buf is not None:
        color_buf = buf
        if any(buf[i] for i in range(3, len(buf), 4)):
          # 现代彩色光标：自带 alpha 通道，逐行拷出即可
          for y in range(height):
            src = y * color_stride
            rgba[y * width * 4:(y + 1) * width * 4] = bytes(buf[src:src + width * 4])
          return width, height, rgba

    mask = None
    mask_stride = 0
    mono = False
    if ii.hbmMask and mw == width:
      mask, mask_stride = get_dibits(hdc, ii.hbmMask, width, mh, 1)
      mono = mask is not None and mh >= height * 2

    for y in range(height):
      for x in range(width):
        i = (y * width + x) * 4
        if mask is not None:
          and_bit = (mask[y * mask_stride + (x >> 3)] >> (7 - (x & 7))) & 1
          if and_bit:
            continue  # AND 位为 1：完全透明
        if color_buf is not None:
          src = y * color_stride + x * 4
          rgba[i:i + 4] = bytes(color_buf[src:src + 4])
          rgba[i + 3] = 255
        elif mono:
          xor_bit = (mask[(height + y) * mask_stride + (x >> 3)] >> (7 - (x & 7))) & 1
          v = 255 if xor_bit else 0
          rgba[i:i + 4] = bytes((v, v, v, 255))
        else:
          rgba[i:i + 4] = bytes((0, 0, 0, 255))
    return width, height, rgba
  finally:
    if ii.hbmMask:
      gdi32.DeleteObject(ii.hbmMask)
    if ii.hbmColor:
      gdi32.DeleteObject(ii.hbmColor)


def make_layered_dib(dst_w, dst_h, src_w, src_h, rgba):
  """缩放（最近邻）并预乘 alpha，输出 (memDC, dib, oldObj)"""
  bi = BITMAPINFO()
  bi.bmiHeader.biSize = ctypes.sizeof(BITMAPINFOHEADER)
  bi.bmiHeader.biWidth = dst_w
  bi.bmiHeader.biHeight = -dst_h
  bi.bmiHeader.biPlanes = 1
  bi.bmiHeader.biBitCount = 32
  bi.bmiHeader.biCompression = BI_RGB

  bits = ctypes.c_void_p()
  mem_dc = gdi32.CreateCompatibleDC(None)
  dib = gdi32.CreateDIBSection(None, ctypes.byref(bi), DIB_RGB_COLORS, ctypes.byref(bits), None, 0)
  if not mem_dc or not dib:
    if mem_dc:
      gdi32.DeleteDC(mem_dc)
    return None, None, None
  old = gdi32.SelectObject(mem_dc, dib)
  out = (ctypes.c_ubyte * (dst_w * dst_h * 4)).from_address(bits.value)

  for y in range(dst_h):
    sy = min(src_h - 1, y * src_h // dst_h)
    for x in range(dst_w):
      sx = min(src_w - 1, x * src_w // dst_w)
      si = (sy * src_w + sx) * 4
      a = rgba[si + 3]
      di = (y * dst_w + x) * 4
      if a == 0:
        out[di] = out[di + 1] = out[di + 2] = out[di + 3] = 0
      elif a == 255:
        out[di] = rgba[si]
        out[di + 1] = rgba[si + 1]
        out[di + 2] = rgba[si + 2]
        out[di + 3] = 255
      else:
        # UpdateLayeredWindow 要求预乘 alpha
        out[di] = rgba[si] * a // 255
        out[di + 1] = rgba[si + 1] * a // 255
        out[di + 2] = rgba[si + 2] * a // 255
        out[di + 3] = a
  return mem_dc, dib, old


def free_dib(mem_dc, dib, old):
  if mem_dc and old:
    gdi32.SelectObject(mem_dc, old)
  if dib:
    gdi32.DeleteObject(dib)
  if mem_dc:
    gdi32.DeleteDC(mem_dc)


def find_process(exe_name):
  """按可执行文件名查进程，返回第一个匹配的 pid，找不到返回 0"""
  snap = kernel32.CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0)
  if not snap or snap == INVALID_HANDLE_VALUE:
    return 0
  try:
    entry = PROCESSENTRY32W()
    entry.dwSize = ctypes.sizeof(PROCESSENTRY32W)
    ok = kernel32.Process32FirstW(snap, ctypes.byref(entry))
    while ok:
      if entry.szExeFile.lower() == exe_name.lower():
        return entry.th32ProcessID
      ok = kernel32.Process32NextW(snap, ctypes.byref(entry))
    return 0
  finally:
    kernel32.CloseHandle(snap)


def process_alive(pid):
  if not pid:
    return False
  handle = kernel32.OpenProcess(SYNCHRONIZE, False, pid)
  if not handle:
    return False
  try:
    return kernel32.WaitForSingleObject(handle, 0) == WAIT_TIMEOUT
  finally:
    kernel32.CloseHandle(handle)


def terminate_process(exe_name):
  """按可执行文件名结束进程（用于跟随 HyperStudio 退出时顺带关掉 shremdup）"""
  pid = find_process(exe_name)
  if not pid:
    return False
  handle = kernel32.OpenProcess(PROCESS_TERMINATE, False, pid)
  if not handle:
    return False
  try:
    return bool(kernel32.TerminateProcess(handle, 1))
  finally:
    kernel32.CloseHandle(handle)


def main():
  # 控制台按行刷新，避免输出被重定向/管道时看不到实时信息
  try:
    sys.stdout.reconfigure(line_buffering=True)
  except Exception:
    pass

  # 单实例守卫：避免旧进程残留时两个叠加层互相抢 z 序（也会让人误以为新版没生效）
  kernel32.CreateMutexW(None, False, "Local\\HyperStudioCursorOverlay")
  if kernel32.GetLastError() == 183:  # ERROR_ALREADY_EXISTS
    print("another cursor_overlay is already running, exiting")
    return 1

  watch = ""
  kill = ""
  argv = sys.argv[1:]
  for i, arg in enumerate(argv):
    if arg == "--watch" and i + 1 < len(argv):
      watch = argv[i + 1]
    elif arg == "--kill" and i + 1 < len(argv):
      kill = argv[i + 1]

  hinst = kernel32.GetModuleHandleW(None)
  wc = WNDCLASSW()
  wc.lpfnWndProc = ctypes.cast(wnd_proc, ctypes.c_void_p)
  wc.hInstance = hinst
  wc.lpszClassName = "HyperStudioCursorOverlay"
  if not user32.RegisterClassW(ctypes.byref(wc)):
    err = ctypes.get_last_error()
    if err not in (0, 1410):  # 1410 = ERROR_CLASS_ALREADY_EXISTS
      print(f"RegisterClassW failed: {err}")

  hwnd = user32.CreateWindowExW(
    WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST,
    "HyperStudioCursorOverlay", "cursor-overlay", WS_POPUP,
    0, 0, 1, 1, None, None, hinst, None)
  if not hwnd:
    print("CreateWindowExW failed")
    return 1

  user32.ShowWindow(hwnd, SW_SHOWNOACTIVATE)
  print(f"cursor overlay v{VERSION} running" + (f", watching {watch}" if watch else "") + (f", will kill {kill}" if kill else "") + " (Ctrl+C to stop)")

  blend = BLENDFUNCTION(AC_SRC_OVER, 0, 255, AC_SRC_ALPHA)
  msg = w.MSG()
  last_cursor = None
  last_size = 0
  mem_dc = dib = old = None
  visible = True
  watched_pid = 0
  last_watch_check = 0.0
  last_top_check = 0.0
  last_mouse_down = False
  top_contested = False
  watch_seen = not watch

  try:
    while True:
      while user32.PeekMessageW(ctypes.byref(msg), None, 0, 0, PM_REMOVE):
        if msg.message == WM_QUIT:
          return 0
        user32.TranslateMessage(ctypes.byref(msg))
        user32.DispatchMessageW(ctypes.byref(msg))

      # 生命周期联动：等目标进程出现，之后它退出就跟着退出
      if watch:
        now = time.time()
        if now - last_watch_check >= 0.5:
          last_watch_check = now
          if not watch_seen:
            watched_pid = find_process(watch)
            if watched_pid:
              watch_seen = True
              print(f"watching {watch} (pid {watched_pid})")
          elif not process_alive(watched_pid):
            print(f"{watch} exited, stopping")
            if kill:
              print(f"terminating {kill}: {'ok' if terminate_process(kill) else 'not found'}")
            return 0

      # 定期自检 z 序：被任务栏/开始菜单这类 shell 窗口盖住时把自己重新置顶。
      # 被压住时（top_contested）缩短到每帧检查，抢回后回到 50ms 一次；点击瞬间额外补一次，
      # 因为点击任务栏按钮会触发 shell 的激活&置顶，那一两帧最容易被盖。
      mouse_down = (user32.GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0
      clicked = mouse_down and not last_mouse_down
      last_mouse_down = mouse_down

      now_top = time.time()
      if clicked:
        last_top_check = now_top
        top_contested = keep_on_top(hwnd)
      elif now_top - last_top_check >= (0.005 if top_contested else 0.05):
        last_top_check = now_top
        top_contested = keep_on_top(hwnd)

      ci = CURSORINFO()
      ci.cbSize = ctypes.sizeof(CURSORINFO)
      if not user32.GetCursorInfo(ctypes.byref(ci)):
        time.sleep(0.008)
        continue

      showing = (ci.flags & CURSOR_SHOWING) != 0
      if showing != visible:
        user32.ShowWindow(hwnd, SW_SHOWNOACTIVATE if showing else SW_HIDE)
        visible = showing
      if not showing:
        time.sleep(0.008)
        continue

      px, py = ci.ptScreenPos.x, ci.ptScreenPos.y
      hmon = user32.MonitorFromPoint(w.POINT(px, py), MONITOR_DEFAULTTONEAREST)
      size = cursor_size(monitor_scale(hmon))

      if ci.hCursor != last_cursor or size != last_size or mem_dc is None:
        free_dib(mem_dc, dib, old)
        mem_dc = dib = old = None
        hdc = gdi32.CreateCompatibleDC(None)
        decoded = build_cursor_rgba(ci.hCursor, hdc)
        gdi32.DeleteDC(hdc)
        if decoded is not None:
          src_w, src_h, rgba = decoded
          mem_dc, dib, old = make_layered_dib(size, size, src_w, src_h, rgba)
        last_cursor = ci.hCursor
        last_size = size
        if mem_dc is None:
          time.sleep(0.05)
          continue

      ii = ICONINFO()
      hx = hy = 0
      if user32.GetIconInfo(ci.hCursor, ctypes.byref(ii)):
        hx, hy = ii.xHotspot, ii.yHotspot
        if ii.hbmMask:
          gdi32.DeleteObject(ii.hbmMask)
        if ii.hbmColor:
          gdi32.DeleteObject(ii.hbmColor)

      dst = w.POINT(px - int(hx), py - int(hy))
      size_struct = w.SIZE(size, size)
      src = w.POINT(0, 0)
      user32.UpdateLayeredWindow(hwnd, None, ctypes.byref(dst), ctypes.byref(size_struct),
                                 mem_dc, ctypes.byref(src), 0, ctypes.byref(blend), ULW_ALPHA)
      time.sleep(0.005)
  except KeyboardInterrupt:
    return 0
  finally:
    free_dib(mem_dc, dib, old)


if __name__ == "__main__":
  sys.exit(main())
