"""球面布局原型（不改 Unity，仅验证几何映射）。

左侧：读取当前 Windows 的 N 块显示器矩形，按比例画出它们的二维布局。
右侧：以相机为中心的球面透视渲染——经纬网格与每块屏都按真实球面投影绘制。

操作与 Unity 版本保持一致：
  拖拽        -> 旋转相机（改变视线方位/俯仰）
  滚轮        -> 改变球面半径（弧长固定，张角随 1/R 变化）
  Ctrl + 滚轮 -> 改变相机视场角（向上长焦、向下广角）
  Ctrl + R    -> 复位方位、俯仰、半径、视场角
  Backspace   -> 隐藏鼠标悬停的那块屏
  F5          -> 重新枚举显示器

不接入 opentrack。
"""
import ctypes
import ctypes.wintypes as wt
import math
import tkinter as tk

USER32 = ctypes.windll.user32

# 让进程按物理像素读取显示器布局
try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception:
    pass

BASE_DIAG_FOV = 43.0   # 整个布局的对角张角（度），对应半径 R0
R0 = 1.0               # 参考半径（米）
MIN_R = 0.1
MAX_R = 10.0
MAX_LAT = 75.0         # 纬度裁剪范围
SCREEN_GAP = 0.5       # 相邻屏幕之间预留的间隔（度）
COLORS = ["#4e79a7", "#f28e2b", "#e15759", "#76b7b2", "#59a14f", "#edc948", "#b07aa1", "#ff9da7"]


class RECT(ctypes.Structure):
    _fields_ = [("left", wt.LONG), ("top", wt.LONG), ("right", wt.LONG), ("bottom", wt.LONG)]


class MONITORINFOEXW(ctypes.Structure):
    _fields_ = [
        ("cbSize", wt.DWORD),
        ("rcMonitor", RECT),
        ("rcWork", RECT),
        ("dwFlags", wt.DWORD),
        ("szDevice", wt.WCHAR * 32),
    ]


MONITORENUMPROC = ctypes.WINFUNCTYPE(wt.BOOL, wt.HANDLE, wt.HDC, ctypes.POINTER(RECT), wt.LPARAM)


def enum_monitors():
    """返回 [{name, left, top, right, bottom, dpi, primary}, ...]（物理像素）"""
    result = []

    def callback(hmon, hdc, lprc, data):
        mi = MONITORINFOEXW()
        mi.cbSize = ctypes.sizeof(MONITORINFOEXW)
        if USER32.GetMonitorInfoW(hmon, ctypes.byref(mi)):
            dpi = 96
            try:
                dx, dy = wt.UINT(96), wt.UINT(96)
                if ctypes.windll.shcore.GetDpiForMonitor(hmon, 0, ctypes.byref(dx), ctypes.byref(dy)) == 0:
                    dpi = dx.value
            except Exception:
                pass
            result.append({
                "name": mi.szDevice,
                "left": mi.rcMonitor.left,
                "top": mi.rcMonitor.top,
                "right": mi.rcMonitor.right,
                "bottom": mi.rcMonitor.bottom,
                "dpi": dpi,
                "primary": bool(mi.dwFlags & 1),
            })
        return True

    USER32.EnumDisplayMonitors(0, 0, MONITORENUMPROC(callback), 0)
    return result


def dir_of(lon_deg, lat_deg):
    """经纬度（度）→ 单位方向向量（y 向上，z 为 0 经度方向）"""
    lo = math.radians(lon_deg)
    la = math.radians(lat_deg)
    return (math.sin(lo) * math.cos(la), math.sin(la), math.cos(lo) * math.cos(la))


class Demo:
    LEFT_W = 320

    def __init__(self, root):
        self.root = root
        self.root.title("Sphere Layout Demo")
        self.canvas = tk.Canvas(root, width=1200, height=680, bg="#111111", highlightthickness=0)
        self.canvas.pack(fill="both", expand=True)

        self.monitors = enum_monitors()
        self.hidden = set()
        self.layout_offset = [0.0, 0.0]   # 整个布局的经纬偏移（度），所有屏幕一起移动

        self.radius = R0
        self.fov = 50.0
        self.yaw = 0.0
        self.pitch = 0.0

        self.drag_origin = None
        self.screen_drag = None
        self.cursor = (0.0, 0.0)
        self.hover_index = -1

        self.canvas.bind("<Configure>", lambda e: self.redraw())
        self.canvas.bind("<ButtonPress-1>", self.on_left_press)
        self.canvas.bind("<B1-Motion>", self.on_left_drag)
        self.canvas.bind("<ButtonRelease-1>", self.on_release)
        self.canvas.bind("<ButtonPress-3>", self.on_right_press)
        self.canvas.bind("<B3-Motion>", self.on_right_drag)
        self.canvas.bind("<ButtonRelease-3>", self.on_release)
        self.canvas.bind("<Motion>", self.on_motion)
        self.canvas.bind_all("<MouseWheel>", self.on_wheel)
        self.canvas.bind_all("<KeyPress>", self.on_key)
        self.canvas.focus_set()

        self.redraw()

    # ---------- 布局几何 ----------

    def layout_box(self):
        if not self.monitors:
            return None
        left = min(m["left"] for m in self.monitors)
        top = min(m["top"] for m in self.monitors)
        right = max(m["right"] for m in self.monitors)
        bottom = max(m["bottom"] for m in self.monitors)
        return left, top, right, bottom

    def deg_per_pixel(self):
        """整个布局的对角张角为 BASE_DIAG_FOV，半径变化时按 1/R 缩放。"""
        box = self.layout_box()
        if box is None:
            return 0.0
        left, top, right, bottom = box
        w = max(1, right - left)
        h = max(1, bottom - top)
        aspect = w / h
        arc_w = R0 * math.radians(BASE_DIAG_FOV) / math.sqrt(1.0 + 1.0 / (aspect * aspect))
        angle_w_deg = math.degrees(arc_w / self.radius)
        return angle_w_deg / w

    def screen_rects(self):
        """返回 [(index, lon0, lon1, lat0, lat1), ...]（世界经纬度，纬度裁剪到 ±75）"""
        box = self.layout_box()
        if box is None:
            return []
        left, top, right, bottom = box
        cx_layout = (left + right) * 0.5
        cy_layout = (top + bottom) * 0.5
        mpp = self.deg_per_pixel()
        rects = []
        for i, m in enumerate(self.monitors):
            if i in self.hidden:
                continue
            cx = (m["left"] + m["right"]) * 0.5
            cy = (m["top"] + m["bottom"]) * 0.5
            w = (m["right"] - m["left"]) * mpp
            h = (m["bottom"] - m["top"]) * mpp
            lon = (cx - cx_layout) * mpp + self.layout_offset[0]
            lat = (cy_layout - cy) * mpp + self.layout_offset[1]
            # 每块屏四边各内缩半个间隔，使相邻边界留下 SCREEN_GAP 度的空隙，避免混叠
            inset = SCREEN_GAP * 0.5
            lon0 = lon - w * 0.5 + inset
            lon1 = lon + w * 0.5 - inset
            lat0 = max(lat - h * 0.5 + inset, -MAX_LAT)
            lat1 = min(lat + h * 0.5 - inset, MAX_LAT)
            if lat1 > lat0 and lon1 > lon0:
                rects.append((i, lon0, lon1, lat0, lat1))
        return rects

    # ---------- 相机 ----------

    def view_basis(self):
        f = dir_of(self.yaw, self.pitch)
        r = (math.cos(math.radians(self.yaw)), 0.0, -math.sin(math.radians(self.yaw)))
        # u = f × r
        u = (
            f[1] * r[2] - f[2] * r[1],
            f[2] * r[0] - f[0] * r[2],
            f[0] * r[1] - f[1] * r[0],
        )
        return r, u, f

    def canvas_size(self):
        """窗口未完成布局时 winfo_width 只有 1，这里做一次兜底"""
        w = self.canvas.winfo_width()
        h = self.canvas.winfo_height()
        return (w if w > 10 else 1200), (h if h > 10 else 680)

    def project(self, lon, lat, view):
        """世界经纬度 → 画布坐标；不可见返回 None"""
        r, u, f = view
        v = dir_of(lon, lat)
        z = v[0] * f[0] + v[1] * f[1] + v[2] * f[2]
        if z <= 0.05:
            return None
        x = v[0] * r[0] + v[1] * r[1] + v[2] * r[2]
        y = v[0] * u[0] + v[1] * u[1] + v[2] * u[2]
        w, h = self.canvas_size()
        right_w = w - self.LEFT_W
        if right_w <= 1:
            return None
        scale = (h * 0.5) / math.tan(math.radians(self.fov) * 0.5)
        cx = self.LEFT_W + right_w * 0.5
        cy = h * 0.5
        return cx + x / z * scale, cy - y / z * scale

    def lon_lat_at(self, px, py):
        """画布坐标 → 世界经纬度（透视反投影）"""
        w, h = self.canvas_size()
        right_w = w - self.LEFT_W
        if right_w <= 1 or px < self.LEFT_W:
            return None
        scale = (h * 0.5) / math.tan(math.radians(self.fov) * 0.5)
        x = (px - (self.LEFT_W + right_w * 0.5)) / scale
        y = (h * 0.5 - py) / scale
        r, u, f = self.view_basis()
        vx = x * r[0] + y * u[0] + f[0]
        vy = x * r[1] + y * u[1] + f[1]
        vz = x * r[2] + y * u[2] + f[2]
        n = math.sqrt(vx * vx + vy * vy + vz * vz)
        if n < 1e-9:
            return None
        vx, vy, vz = vx / n, vy / n, vz / n
        lon = math.degrees(math.atan2(vx, vz))
        lat = math.degrees(math.asin(max(-1.0, min(1.0, vy))))
        return lon, lat

    # ---------- 绘制 ----------

    def redraw(self):
        self.canvas.delete("all")
        w, h = self.canvas_size()
        split = self.LEFT_W
        right_w = w - split

        self.draw_left(0, 0, split, h)
        self.draw_right(split, 0, right_w, h)
        self.draw_hud(split, h)

    def draw_left(self, x0, y0, width, height):
        c = self.canvas
        c.create_rectangle(x0, y0, x0 + width, y0 + height, fill="#181818", outline="#333333")
        c.create_text(x0 + 12, y0 + 12, anchor="nw", fill="#dddddd", font=("Consolas", 11, "bold"),
                      text="System layout (physical px)")
        box = self.layout_box()
        if box is None:
            c.create_text(x0 + 12, y0 + 40, anchor="nw", fill="#ff8080", text="no monitor found")
            return
        left, top, right, bottom = box
        bw = max(1, right - left)
        bh = max(1, bottom - top)
        pad = 24
        area_w = width - pad * 2
        area_h = height - 90
        scale = min(area_w / bw, area_h / bh)
        ox = x0 + pad + (area_w - bw * scale) * 0.5
        oy = y0 + 55 + (area_h - bh * scale) * 0.5

        for i, m in enumerate(self.monitors):
            rx = ox + (m["left"] - left) * scale
            ry = oy + (m["top"] - top) * scale
            rw = (m["right"] - m["left"]) * scale
            rh = (m["bottom"] - m["top"]) * scale
            color = COLORS[i % len(COLORS)]
            outline = "#ffffff" if i == self.hover_index else "#000000"
            fill = "#2a2a2a" if i in self.hidden else color
            c.create_rectangle(rx, ry, rx + rw, ry + rh, fill=fill, outline=outline, width=2)
            c.create_text(rx + 6, ry + 6, anchor="nw", fill="#ffffff", font=("Consolas", 9),
                          text=f"#{i} {m['right'] - m['left']}x{m['bottom'] - m['top']}")
            c.create_text(rx + 6, ry + 22, anchor="nw", fill="#ffffff", font=("Consolas", 9),
                          text=f"dpi={m['dpi']} ({int(round(m['dpi'] / 96 * 100))}%)")

    def draw_right(self, x0, y0, width, height):
        c = self.canvas
        c.create_rectangle(x0, y0, x0 + width, y0 + height, fill="#000000", outline="#333333")
        if width <= 1 or height <= 1:
            return
        view = self.view_basis()

        # 经线（每 15°，从 -180 到 165）
        for lon in range(-180, 180, 15):
            pts = []
            for lat_i in range(-80, 81, 2):
                p = self.project(lon, lat_i, view)
                if p is not None:
                    pts.append(p)
                else:
                    if len(pts) > 1:
                        c.create_line(*[v for pt in pts for v in pt], fill="#243a24")
                    pts = []
            if len(pts) > 1:
                c.create_line(*[v for pt in pts for v in pt], fill="#243a24")

        # 纬线（每 15°），±75 边界加亮
        for lat in range(-75, 76, 15):
            pts = []
            for lon_i in range(-180, 181, 2):
                p = self.project(lon_i, lat, view)
                if p is not None:
                    pts.append(p)
                else:
                    if len(pts) > 1:
                        c.create_line(*[v for pt in pts for v in pt],
                                      fill="#7f4f4f" if abs(lat) >= MAX_LAT - 0.01 else "#243a24")
                    pts = []
            if len(pts) > 1:
                c.create_line(*[v for pt in pts for v in pt],
                              fill="#7f4f4f" if abs(lat) >= MAX_LAT - 0.01 else "#243a24")

        # 屏幕：细分成网格，逐格填充，形成真实球面透视形状
        sub_u, sub_v = 16, 12
        for i, lon0, lon1, lat_a, lat_b in self.screen_rects():
            color = COLORS[i % len(COLORS)]
            for iu in range(sub_u):
                for iv in range(sub_v):
                    lo_a = lon0 + (lon1 - lon0) * iu / sub_u
                    lo_b = lon0 + (lon1 - lon0) * (iu + 1) / sub_u
                    la_a = lat_a + (lat_b - lat_a) * iv / sub_v
                    la_b = lat_a + (lat_b - lat_a) * (iv + 1) / sub_v
                    pts = [self.project(lo_a, la_a, view), self.project(lo_b, la_a, view),
                           self.project(lo_b, la_b, view), self.project(lo_a, la_b, view)]
                    if any(p is None for p in pts):
                        continue
                    flat = [coord for p in pts if p is not None for coord in p]
                    c.create_polygon(*flat, fill=color, outline=color)
            center = self.project((lon0 + lon1) * 0.5, (lat_a + lat_b) * 0.5, view)
            if center is not None:
                c.create_text(center[0], center[1], fill="#ffffff", font=("Consolas", 12, "bold"),
                              text=f"#{i}")

    def draw_hud(self, x0, height):
        c = self.canvas
        text = (f"R={self.radius:.2f}m  FOV={self.fov:.0f}deg  yaw={self.yaw:+.1f}  pitch={self.pitch:+.1f}"
                f"   LMB=move screen  RMB=rotate camera  wheel=radius  ctrl+wheel=fov  ctrl+R=reset  backspace=hide  F5=refresh")
        c.create_text(x0 + 8, height - 8, anchor="sw", fill="#cccccc", font=("Consolas", 9), text=text)

    # ---------- 交互 ----------

    def update_hover(self):
        x, y = self.cursor
        self.hover_index = -1
        ll = self.lon_lat_at(x, y)
        if ll is None:
            return
        lon, lat = ll
        for i, lon0, lon1, lat_a, lat_b in self.screen_rects():
            if lon0 <= lon <= lon1 and lat_a <= lat <= lat_b:
                self.hover_index = i
                break

    def on_motion(self, event):
        self.cursor = (event.x, event.y)
        self.update_hover()
        self.redraw()

    def on_right_press(self, event):
        """右键拖动：旋转相机"""
        self.canvas.focus_set()
        self.drag_origin = (event.x, event.y, self.yaw, self.pitch)

    def on_right_drag(self, event):
        if self.drag_origin is None:
            return
        w, h = self.canvas_size()
        if w - self.LEFT_W <= 1:
            return
        scale = (h * 0.5) / math.tan(math.radians(self.fov) * 0.5)
        ox, oy, yaw0, pitch0 = self.drag_origin
        self.yaw = yaw0 - (event.x - ox) / scale * 57.2958
        self.pitch = pitch0 + (event.y - oy) / scale * 57.2958
        self.pitch = max(-MAX_LAT, min(MAX_LAT, self.pitch))
        self.cursor = (event.x, event.y)
        self.update_hover()
        self.redraw()

    def on_left_press(self, event):
        """左键拖动：整体平移所有屏幕（每个屏幕的每个点经纬增量相同，保证不会互相重叠）"""
        self.canvas.focus_set()
        self.cursor = (event.x, event.y)
        self.update_hover()
        ll = self.lon_lat_at(event.x, event.y)
        if ll is None:
            return
        self.screen_drag = (ll[0], ll[1], self.layout_offset[0], self.layout_offset[1])

    def on_left_drag(self, event):
        if self.screen_drag is None:
            return
        lon0, lat0, off_lon0, off_lat0 = self.screen_drag
        ll = self.lon_lat_at(event.x, event.y)
        if ll is None:
            return
        self.layout_offset = [off_lon0 + ll[0] - lon0, off_lat0 + ll[1] - lat0]
        self.cursor = (event.x, event.y)
        self.update_hover()
        self.redraw()

    def on_release(self, event):
        self.drag_origin = None
        self.screen_drag = None

    def on_wheel(self, event):
        if event.x < self.LEFT_W:
            return
        steps = event.delta / 120.0
        if event.state & 0x0004:  # Ctrl
            self.fov = max(10.0, min(120.0, self.fov * (1.0 - steps * 0.1)))
        else:
            self.radius = max(MIN_R, min(MAX_R, self.radius * (1.0 - steps * 0.1)))
        self.cursor = (event.x, event.y)
        self.update_hover()
        self.redraw()

    def on_key(self, event):
        key = event.keysym
        ctrl = bool(event.state & 0x0004)
        if ctrl and key.lower() == "r":
            self.radius = R0
            self.fov = 50.0
            self.yaw = 0.0
            self.pitch = 0.0
            self.layout_offset = [0.0, 0.0]
        elif key == "BackSpace" and self.hover_index >= 0:
            self.hidden.add(self.hover_index)
        elif key == "F5":
            self.monitors = enum_monitors()
            self.hidden.clear()
            self.hover_index = -1
        elif key == "Page_Up":
            if ctrl:
                self.fov = max(10.0, self.fov * 0.95)
            else:
                self.radius = max(MIN_R, self.radius * 0.95)
        elif key == "Page_Down":
            if ctrl:
                self.fov = min(120.0, self.fov / 0.95)
            else:
                self.radius = min(MAX_R, self.radius / 0.95)
        else:
            return
        self.update_hover()
        self.redraw()


def main():
    root = tk.Tk()
    root.geometry("1200x680")
    Demo(root)
    root.mainloop()


if __name__ == "__main__":
    main()
