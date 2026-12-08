#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
生成应用图标：蓝色圆角底 + 白色闹钟。
输出 assets/app.ico（16~256 多尺寸）与 assets/app.png（用于界面展示）。

纯标准库实现：逐像素超采样绘制 + zlib 手写 PNG + ICO 容器封装。
用法：python tools/make_icon.py
"""

import math
import os
import struct
import zlib

SIZE = 256          # 主画布尺寸
SS = 4              # 每像素超采样倍数
OUT_DIR = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "assets")

BG_TOP = (0x4F, 0x8B, 0xFF)
BG_BOTTOM = (0x1E, 0x5B, 0xE0)
WHITE = (0xFF, 0xFF, 0xFF)


def seg_dist(px, py, ax, ay, bx, by):
    vx, vy = bx - ax, by - ay
    wx, wy = px - ax, py - ay
    denom = vx * vx + vy * vy
    t = 0.0 if denom == 0 else max(0.0, min(1.0, (wx * vx + wy * vy) / denom))
    dx, dy = px - (ax + t * vx), py - (ay + t * vy)
    return math.hypot(dx, dy)


def rounded_square(u, v, radius=0.30):
    """圆角方形遮罩，|u|,|v| <= 1 区域，radius 为圆角半径比例。"""
    edge = 0.985
    au, av = abs(u), abs(v)
    if au > edge or av > edge:
        return False
    k = edge - radius
    if au <= k or av <= k:
        return True
    return (au - k) ** 2 + (av - k) ** 2 <= radius * radius


def clock_coverage(u, v):
    """返回该点被白色闹钟覆盖的比例（0 或 1，超采样后取平均）。"""
    # 表盘圆环
    d = math.hypot(u, v)
    if 0.455 <= d <= 0.545:
        return 1.0

    # 左右铃铛（位于 10 点与 2 点方向）
    if math.hypot(u + 0.405, v + 0.405) <= 0.150:
        return 1.0
    if math.hypot(u - 0.405, v + 0.405) <= 0.150:
        return 1.0

    # 顶部提环
    if abs(u) <= 0.058 and -0.86 <= v <= -0.52:
        return 1.0

    # 指针：时针指向 10 点，分针指向 2 点
    if seg_dist(u, v, 0, 0, -0.235, -0.135) <= 0.050:
        return 1.0
    if seg_dist(u, v, 0, 0, 0.325, -0.190) <= 0.050:
        return 1.0

    # 中心轴
    if d <= 0.080:
        return 1.0

    # 底部双脚
    if seg_dist(u, v, -0.285, 0.415, -0.455, 0.575) <= 0.048:
        return 1.0
    if seg_dist(u, v, 0.285, 0.415, 0.455, 0.575) <= 0.048:
        return 1.0

    return 0.0


def render(size=SIZE, ss=SS):
    """渲染为 RGBA 字节串（自上而下）。"""
    pixels = []
    inv = 1.0 / (size * ss)
    for y in range(size):
        row = bytearray()
        for x in range(size):
            bg_hits = 0
            fg_hits = 0
            for sy in range(ss):
                for sx in range(ss):
                    u = ((x * ss + sx + 0.5) * inv) * 2.0 - 1.0
                    v = ((y * ss + sy + 0.5) * inv) * 2.0 - 1.0
                    if not rounded_square(u, v):
                        continue
                    bg_hits += 1
                    fg_hits += clock_coverage(u, v)

            total = ss * ss
            if bg_hits == 0:
                row += b"\x00\x00\x00\x00"
                continue

            alpha = int(round(255 * bg_hits / total))
            ratio = fg_hits / total

            # 垂直渐变底色
            t = y / max(1, size - 1)
            base = tuple(int(round(BG_TOP[i] + (BG_BOTTOM[i] - BG_TOP[i]) * t)) for i in range(3))
            color = tuple(int(round(base[i] + (WHITE[i] - base[i]) * ratio)) for i in range(3))
            row += bytes((color[0], color[1], color[2], alpha))
        pixels.append(bytes(row))
    return b"".join(pixels)


def png_bytes(width, height, rgba):
    raw = bytearray()
    stride = width * 4
    for y in range(height):
        raw.append(0)
        raw += rgba[y * stride:(y + 1) * stride]
    compressed = zlib.compress(bytes(raw), 9)

    def chunk(tag, payload):
        return (struct.pack(">I", len(payload)) + tag + payload +
                struct.pack(">I", zlib.crc32(tag + payload) & 0xFFFFFFFF))

    return (b"\x89PNG\r\n\x1a\n" +
            chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)) +
            chunk(b"IDAT", compressed) +
            chunk(b"IEND", b""))


def downscale(rgba, size, target):
    """盒式滤波缩小。"""
    factor = size // target
    out = bytearray()
    for y in range(target):
        for x in range(target):
            r = g = b = a = 0
            for dy in range(factor):
                for dx in range(factor):
                    i = ((y * factor + dy) * size + (x * factor + dx)) * 4
                    r += rgba[i]
                    g += rgba[i + 1]
                    b += rgba[i + 2]
                    a += rgba[i + 3]
            n = factor * factor
            out += bytes((r // n, g // n, b // n, a // n))
    return bytes(out)


def write_ico(path, frames):
    """frames: [(size, png_bytes)]"""
    count = len(frames)
    header = struct.pack("<HHH", 0, 1, count)
    offset = 6 + 16 * count
    entries = b""
    blobs = b""
    for size, data in frames:
        dim = 0 if size >= 256 else size
        entries += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset)
        blobs += data
        offset += len(data)
    with open(path, "wb") as f:
        f.write(header + entries + blobs)


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    print(f"rendering {SIZE}x{SIZE} with {SS}x supersampling ...")
    rgba = render()

    frames = []
    for target in (256, 128, 64, 48, 32, 24, 16):
        data = rgba if target == SIZE else downscale(rgba, SIZE, target)
        frames.append((target, png_bytes(target, target, data)))

    ico_path = os.path.join(OUT_DIR, "app.ico")
    write_ico(ico_path, frames)
    print(f"written {ico_path}")

    png_path = os.path.join(OUT_DIR, "app.png")
    with open(png_path, "wb") as f:
        f.write(png_bytes(128, 128, downscale(rgba, SIZE, 128)))
    print(f"written {png_path}")


if __name__ == "__main__":
    main()
