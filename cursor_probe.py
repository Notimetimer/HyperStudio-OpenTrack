"""临时校准工具：全屏显示四个角落的点击点。

每次点击会记录三份数据，写入 cursor_probe.txt：
1. 点击位置（屏幕坐标，即目标点的真实位置）
2. 点击瞬间的系统光标位置（Win32 GetCursorPos）
3. HyperStudio 日志里最近一条 [Cursor] 行（它记录的 pos / local / uv）

用法：
  python cursor_probe.py
  - 把鼠标移到某个点上停 1~2 秒再点击（HyperStudio 每 120 帧打一次日志）
  - 四个点都点完后按 ESC 退出，把 cursor_probe.txt 内容发出来
"""

import ctypes
import ctypes.wintypes
import time
import tkinter as tk
from pathlib import Path

HERE = Path(__file__).resolve().parent
LOG = HERE / "log.txt"
OUT = HERE / "cursor_probe.txt"


def get_cursor_pos():
    pt = ctypes.wintypes.POINT()
    ctypes.windll.user32.GetCursorPos(ctypes.byref(pt))
    return pt.x, pt.y


def last_hdd_cursor_line():
    try:
        lines = LOG.read_text(encoding="utf-8", errors="ignore").splitlines()
    except FileNotFoundError:
        return "(log.txt 不存在)"
    for line in reversed(lines):
        if "[Cursor]" in line and "pos=" in line:
            return line.strip()
    return "(暂无 [Cursor] 日志)"


class Probe:
    def __init__(self, root):
        self.root = root
        root.title("Cursor Probe")
        root.attributes("-fullscreen", True)
        root.configure(bg="black")
        root.bind("<Escape>", lambda e: root.destroy())

        self.canvas = tk.Canvas(root, bg="black", highlightthickness=0)
        self.canvas.pack(fill="both", expand=True)
        root.update()

        w = root.winfo_screenwidth()
        h = root.winfo_screenheight()
        self.targets = {
            "左上": (80, 80),
            "右上": (w - 80, 80),
            "左下": (80, h - 80),
            "右下": (w - 80, h - 80),
        }
        for name, (x, y) in self.targets.items():
            self.canvas.create_oval(x - 18, y - 18, x + 18, y + 18, outline="white", width=3)
            self.canvas.create_oval(x - 3, y - 3, x + 3, y + 3, fill="red", outline="")
            self.canvas.create_text(x, y - 34, text=name, fill="white", font=("Microsoft YaHei", 14))
        self.canvas.create_text(
            w // 2, 40,
            text="把鼠标移到点中央停 1-2 秒后点击；四个点都点完按 ESC 退出",
            fill="gray", font=("Microsoft YaHei", 16),
        )
        self.canvas.bind("<Button-1>", self.on_click)

    def on_click(self, event):
        click = (event.x_root, event.y_root)
        name = min(self.targets, key=lambda k: (self.targets[k][0] - click[0]) ** 2 + (self.targets[k][1] - click[1]) ** 2)
        target = self.targets[name]
        system = get_cursor_pos()
        hdd = last_hdd_cursor_line()
        line = (
            f"[{time.strftime('%H:%M:%S')}] target={name} point={target} "
            f"click={click} system={system}\n    {hdd}\n"
        )
        with OUT.open("a", encoding="utf-8") as f:
            f.write(line)
        print(line, end="", flush=True)
        self.canvas.create_oval(click[0] - 6, click[1] - 6, click[0] + 6, click[1] + 6, outline="green", width=2)


def main():
    root = tk.Tk()
    Probe(root)
    root.mainloop()


if __name__ == "__main__":
    main()
