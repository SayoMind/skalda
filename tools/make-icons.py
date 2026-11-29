#!/usr/bin/env python3
"""Generates src/Skalda.UI.WinUI/Helpers/IconData.g.cs: one outline icon set for the whole app.

Every icon is drawn on a 16x16 grid with a 1.5 px line, round caps and round joins (the weight of the view icons: table, board,
calendar, gallery). PathIcon fills a geometry, so each stroke is turned into a filled outline: every segment becomes a quad and every
vertex a circle of radius 0.75, all with the same winding. Drawn with the non-zero rule ("F1") they merge into one shape.

Run:  python tools/make-icons.py
"""
import math
import os

W = 1.5          # stroke width
R = W / 2

# ------------------------------------------------------------------ path sampler


def arc_points(cx, cy, r, a0, a1, step=12.0):
    """Points on a circle arc; angles in degrees, clockwise on screen (y down), from +x."""
    n = max(2, int(abs(a1 - a0) / step) + 1)
    return [(cx + r * math.cos(math.radians(a0 + (a1 - a0) * i / n)), cy + r * math.sin(math.radians(a0 + (a1 - a0) * i / n))) for i in range(n + 1)]


def bez(p0, p1, p2, p3, n=10):
    pts = []
    for i in range(1, n + 1):
        t = i / n
        u = 1 - t
        pts.append((u ** 3 * p0[0] + 3 * u * u * t * p1[0] + 3 * u * t * t * p2[0] + t ** 3 * p3[0],
                    u ** 3 * p0[1] + 3 * u * u * t * p1[1] + 3 * u * t * t * p2[1] + t ** 3 * p3[1]))
    return pts


def quad(p0, p1, p2, n=8):
    return bez(p0, ((p0[0] + 2 * p1[0]) / 3, (p0[1] + 2 * p1[1]) / 3), ((p2[0] + 2 * p1[0]) / 3, (p2[1] + 2 * p1[1]) / 3), p2, n)


def rrect(x, y, w, h, r=0.0):
    if r <= 0:
        return [[(x, y), (x + w, y), (x + w, y + h), (x, y + h), (x, y)]]
    pts = []
    pts += arc_points(x + w - r, y + r, r, -90, 0)
    pts += arc_points(x + w - r, y + h - r, r, 0, 90)
    pts += arc_points(x + r, y + h - r, r, 90, 180)
    pts += arc_points(x + r, y + r, r, 180, 270)
    pts.append(pts[0])
    return [pts]


def circle(cx, cy, r):
    return [arc_points(cx, cy, r, 0, 360, 15)]


def line(*pts):
    return [list(pts)]


def poly(*pts):
    return [list(pts) + [pts[0]]]


def path(*cmds):
    """M x y | L x y | C x1 y1 x2 y2 x y | Q x1 y1 x y | A cx cy r a0 a1 | Z"""
    out, cur, start = [], [], None
    for c in cmds:
        k = c[0]
        if k == 'M':
            if cur:
                out.append(cur)
            cur = [(c[1], c[2])]
            start = cur[0]
        elif k == 'L':
            cur.append((c[1], c[2]))
        elif k == 'C':
            cur += bez(cur[-1], (c[1], c[2]), (c[3], c[4]), (c[5], c[6]))
        elif k == 'Q':
            cur += quad(cur[-1], (c[1], c[2]), (c[3], c[4]))
        elif k == 'A':
            pts = arc_points(c[1], c[2], c[3], c[4], c[5])
            if cur:
                cur += pts
            else:
                cur = pts
        elif k == 'Z':
            cur.append(start)
    if cur:
        out.append(cur)
    return out


def dot(cx, cy, r=1.0):
    return ('dot', cx, cy, r)


def flatten(items):
    flat = []
    for s in items:
        if isinstance(s, list) and s and isinstance(s[0], list):
            flat += s
        else:
            flat.append(s)
    return flat


def mirror(items):
    return [[(16 - x, y) for x, y in s] if isinstance(s, list) else ('dot', 16 - s[1], s[2], s[3]) for s in flatten(items)]


# ------------------------------------------------------------------ outline writer


def f(v):
    s = f"{v:.2f}".rstrip('0').rstrip('.')
    return s if s not in ('-0', '') else '0'


def circle_sub(cx, cy, r):
    return f"M{f(cx - r)},{f(cy)}A{f(r)},{f(r)} 0 1 1 {f(cx + r)},{f(cy)}A{f(r)},{f(r)} 0 1 1 {f(cx - r)},{f(cy)}Z"


def outline(strokes):
    d = ["F1"]
    seen = set()
    for s in strokes:
        if isinstance(s, tuple) and s[0] == 'dot':
            d.append(circle_sub(s[1], s[2], s[3]))
            continue
        pts = []
        for p in s:
            if not pts or abs(p[0] - pts[-1][0]) > 1e-6 or abs(p[1] - pts[-1][1]) > 1e-6:
                pts.append(p)
        def turn(i):
            if i == 0 or i == len(pts) - 1:
                return 180.0
            a = math.atan2(pts[i][1] - pts[i - 1][1], pts[i][0] - pts[i - 1][0])
            b = math.atan2(pts[i + 1][1] - pts[i][1], pts[i + 1][0] - pts[i][0])
            return abs(math.degrees((b - a + math.pi) % (2 * math.pi) - math.pi))
        for i, p in enumerate(pts):
            key = (round(p[0], 2), round(p[1], 2))
            if key not in seen and turn(i) > 14:
                seen.add(key)
                d.append(circle_sub(p[0], p[1], R))
            if i == 0:
                continue
            q = pts[i - 1]
            dx, dy = p[0] - q[0], p[1] - q[1]
            ln = math.hypot(dx, dy)
            if ln < 1e-6:
                continue
            nx, ny = -dy / ln * R, dx / ln * R
            quad_pts = [(q[0] + nx, q[1] + ny), (p[0] + nx, p[1] + ny), (p[0] - nx, p[1] - ny), (q[0] - nx, q[1] - ny)]
            area = sum(quad_pts[j][0] * quad_pts[(j + 1) % 4][1] - quad_pts[(j + 1) % 4][0] * quad_pts[j][1] for j in range(4))
            if area < 0:
                quad_pts.reverse()
            d.append("M" + "L".join(f"{f(x)},{f(y)}" for x, y in quad_pts) + "Z")
    return "".join(d)


# ------------------------------------------------------------------ the icons (16 x 16 grid)

ICONS = {}


def icon(name, *strokes):
    flat = []
    for s in strokes:
        if isinstance(s, list) and s and isinstance(s[0], list):
            flat += s
        else:
            flat.append(s)
    ICONS[name] = flat


def lines(*segs):
    return [line(*s) for s in segs]


icon('search', circle(7, 7, 4.5), line((10.4, 10.4), (14, 14)))
icon('plus', line((8, 3), (8, 13)), line((3, 8), (13, 8)))
icon('minus', line((3, 8), (13, 8)))
icon('close', line((4, 4), (12, 12)), line((12, 4), (4, 12)))
icon('more', dot(3.5, 8, 1.1), dot(8, 8, 1.1), dot(12.5, 8, 1.1))
gear = [circle(8, 8, 2.1), circle(8, 8, 4.9)]
for k in range(8):
    a = math.radians(k * 45)
    gear.append(line((8 + 4.9 * math.cos(a), 8 + 4.9 * math.sin(a)), (8 + 6.7 * math.cos(a), 8 + 6.7 * math.sin(a))))
icon('settings', *gear)
icon('templates', rrect(2, 2, 12, 12, 2), line((2, 6), (14, 6)), line((6, 6), (6, 14)))
icon('trash', line((3, 4.5), (13, 4.5)), line((6, 4.5), (6, 3), (10, 3), (10, 4.5)),
     line((4.4, 4.5), (5.2, 13), (10.8, 13), (11.6, 4.5)), line((6.9, 7), (6.9, 10.8)), line((9.1, 7), (9.1, 10.8)))
undo = [line((5.5, 3.2), (3, 5.8), (5.5, 8.4)), line((3.2, 5.8), (9, 5.8)), path(('M', 9, 5.8), ('A', 9, 9.4, 3.6, -90, 90)), line((9, 13), (5.5, 13))]
icon('undo', *undo)
icon('redo', *mirror(undo))
icon('page', path(('M', 4.5, 14), ('L', 4, 14), ('Q', 3, 14, 3, 13), ('L', 3, 3), ('Q', 3, 2, 4, 2), ('L', 9.5, 2), ('L', 13, 5.5), ('L', 13, 13), ('Q', 13, 14, 12, 14), ('L', 4.5, 14)),
     line((9.5, 2), (9.5, 5.5), (13, 5.5)), line((5.5, 8.5), (10.5, 8.5)), line((5.5, 11), (10.5, 11)))
icon('table', rrect(2, 2.5, 12, 11, 2), line((2, 6.2), (14, 6.2)), line((2, 9.8), (14, 9.8)), line((6.2, 6.2), (6.2, 13.5)))
icon('board', rrect(2, 2.5, 3.2, 11, 1), rrect(6.4, 2.5, 3.2, 7, 1), rrect(10.8, 2.5, 3.2, 9, 1))
icon('calendar', rrect(2, 3, 12, 11, 2), line((2, 6.6), (14, 6.6)), line((5.5, 1.8), (5.5, 4.4)), line((10.5, 1.8), (10.5, 4.4)))
icon('gallery', rrect(2, 2, 5, 5, 1.2), rrect(9, 2, 5, 5, 1.2), rrect(2, 9, 5, 5, 1.2), rrect(9, 9, 5, 5, 1.2))
icon('list', dot(3, 4, 1), dot(3, 8, 1), dot(3, 12, 1), line((6, 4), (13.5, 4)), line((6, 8), (13.5, 8)), line((6, 12), (13.5, 12)))
icon('timeline', rrect(2, 3, 6, 2.6, 1.3), rrect(5, 6.7, 8, 2.6, 1.3), rrect(3, 10.4, 7, 2.6, 1.3))
icon('chevron-down', line((4, 6), (8, 10), (12, 6)))
icon('chevron-up', line((4, 10), (8, 6), (12, 10)))
icon('chevron-left', line((10, 4), (6, 8), (10, 12)))
icon('chevron-right', line((6, 4), (10, 8), (6, 12)))
icon('check', line((3.5, 8.5), (6.5, 11.5), (12.5, 4.5)))
icon('copy', rrect(5.5, 5.5, 8, 8, 1.6), line((10.5, 5.5), (10.5, 4.2), (9.3, 3), (4.2, 3), (3, 4.2), (3, 9.3), (4.2, 10.5), (5.5, 10.5)))
icon('play', poly((5, 3), (12.5, 8), (5, 13)))
icon('stop', rrect(3.5, 3.5, 9, 9, 1.6))
icon('terminal', rrect(1.5, 2.5, 13, 11, 2), line((4.5, 6), (7, 8.2), (4.5, 10.4)), line((8.5, 10.6), (11.5, 10.6)))
icon('clear', line((3, 13), (13, 13)), path(('M', 4, 10.5), ('L', 9.2, 3.8), ('Q', 9.9, 3, 10.7, 3.7), ('L', 12.4, 5.2), ('Q', 13.1, 5.9, 12.5, 6.6), ('L', 8, 11.4), ('L', 5.2, 11.4), ('Z',)), line((6.5, 6.5), (10, 9.5)))
icon('folder', path(('M', 2.5, 12.5), ('Q', 2, 12.5, 2, 12), ('L', 2, 4), ('Q', 2, 3.5, 2.5, 3.5), ('L', 6, 3.5), ('L', 7.5, 5.2), ('L', 13.5, 5.2), ('Q', 14, 5.2, 14, 5.7), ('L', 14, 12), ('Q', 14, 12.5, 13.5, 12.5), ('Z',)))
icon('comment', rrect(2, 2.5, 12, 8.5, 2), line((5.5, 11), (5.5, 14), (8.8, 11)))
icon('history', path(('M', 3, 8), ('A', 8, 8, 5.2, 180, 520)), line((8, 5), (8, 8), (10.3, 9.6)), line((1.5, 6), (3, 8), (4.8, 6.4)))
star = []
for i in range(10):
    a = math.radians(-90 + i * 36)
    r = 6 if i % 2 == 0 else 2.7
    star.append((8 + r * math.cos(a), 8.6 + r * math.sin(a)))
icon('star', poly(*star))
icon('image', rrect(2, 2.5, 12, 11, 2), circle(5.6, 6, 1.1), line((2.6, 12), (6.2, 8.6), (9, 11.2), (10.8, 9.6), (13.4, 12)))
face = [circle(8, 8, 5.9), dot(6.1, 6.7, 0.7), dot(9.9, 6.7, 0.7), path(('M', 5.3, 9.3), ('Q', 8, 12, 10.7, 9.3))]
icon('smile', *face)
icon('smile-plus', circle(7.2, 8.8, 5.3), dot(5.4, 7.6, 0.7), dot(9, 7.6, 0.7), path(('M', 4.8, 10.3), ('Q', 7.2, 12.6, 9.6, 10.3)), line((12.3, 1.8), (12.3, 5.4)), line((10.5, 3.6), (14.1, 3.6)))
icon('lock', rrect(3.5, 7, 9, 6.8, 1.6), path(('M', 5.5, 7), ('L', 5.5, 5.3), ('A', 8, 5.3, 2.5, 180, 360), ('L', 10.5, 7)))
icon('unlock', rrect(3.5, 7, 9, 6.8, 1.6), path(('M', 5.5, 7), ('L', 5.5, 5.3), ('A', 8, 5.3, 2.5, 180, 330)))
icon('user', circle(8, 5.4, 2.8), path(('M', 2.8, 14), ('A', 8, 14, 5.2, 180, 360)))
icon('user-plus', circle(6.4, 5.4, 2.7), path(('M', 1.8, 14), ('A', 6.4, 14, 4.6, 180, 360)), line((12.6, 4.6), (12.6, 9)), line((10.4, 6.8), (14.8, 6.8)))
icon('sign-out', line((7, 2.5), (3.5, 2.5), (3, 3), (3, 13), (3.5, 13.5), (7, 13.5)), line((6.5, 8), (13.5, 8)), line((10.5, 5), (13.5, 8), (10.5, 11)))
icon('edit', poly((3.4, 10.6), (10.4, 3.6), (12.4, 5.6), (5.4, 12.6)), line((3.4, 10.6), (2.8, 13.2), (5.4, 12.6)), line((8.6, 5.4), (10.6, 7.4)))
icon('refresh', path(('M', 12.5, 5.2), ('A', 8, 8, 4.7, -40, 235)), line((12.8, 2.2), (12.8, 5.4), (9.6, 5.4)))
icon('palette', path(('M', 8, 2), ('C', 4, 2, 2, 5, 2, 8), ('C', 2, 11.5, 4.7, 14, 8, 14), ('C', 9.3, 14, 9.9, 13.2, 9.5, 12.2), ('C', 9, 11, 9.8, 10, 11, 10), ('L', 12.5, 10), ('C', 13.5, 10, 14, 9.4, 14, 8.4), ('C', 14, 4.7, 11.4, 2, 8, 2)),
     dot(5.2, 7.4, 0.9), dot(7.6, 4.9, 0.9), dot(10.8, 5.9, 0.9))
icon('link', path(('M', 7, 4.5), ('L', 5.5, 4.5), ('A', 5.5, 8, 3.5, -90, -270)), path(('M', 7, 11.5), ('L', 5.5, 11.5)), path(('M', 9, 4.5), ('L', 10.5, 4.5), ('A', 10.5, 8, 3.5, -90, 90), ('L', 9, 11.5)), line((5.8, 8), (10.2, 8)))
icon('mail', rrect(2, 3.5, 12, 9, 1.8), line((2.6, 4.7), (8, 9), (13.4, 4.7)))
icon('phone', rrect(4.5, 1.8, 7, 12.4, 1.8), dot(8, 12, 0.7), line((7, 3.8), (9, 3.8)))
icon('paperclip', path(('M', 10.6, 5.2), ('L', 5.9, 9.9), ('C', 5, 10.8, 5, 11.9, 5.8, 12.6), ('C', 6.6, 13.3, 7.7, 13.3, 8.6, 12.4), ('L', 13, 8), ('C', 14.3, 6.7, 14.3, 4.9, 13, 3.6), ('C', 11.7, 2.3, 9.9, 2.3, 8.6, 3.6), ('L', 3.6, 8.6), ('C', 2, 10.2, 2, 12.6, 3.6, 14.2)))
icon('filter', poly((2.5, 3.5), (13.5, 3.5), (9.6, 8.5), (9.6, 12.8), (6.4, 11.3), (6.4, 8.5)))
icon('sort', line((5, 13), (5, 3)), line((3, 5), (5, 3), (7, 5)), line((11, 3), (11, 13)), line((9, 11), (11, 13), (13, 11)))
icon('eye-off', path(('M', 2, 8), ('Q', 8, 2.2, 14, 8), ('Q', 8, 13.8, 2, 8)), circle(8, 8, 1.9), line((3, 2.8), (13, 13.2)))
icon('export', line((5, 6.5), (3.5, 6.5), (3.5, 13.5), (12.5, 13.5), (12.5, 6.5), (11, 6.5)), line((8, 10), (8, 2.5)), line((5.5, 5), (8, 2.5), (10.5, 5)))
icon('upload', line((2.5, 10), (2.5, 13.5), (13.5, 13.5), (13.5, 10)), line((8, 10.5), (8, 2.8)), line((5, 5.8), (8, 2.8), (11, 5.8)))
icon('download', line((2.5, 10), (2.5, 13.5), (13.5, 13.5), (13.5, 10)), line((8, 2.5), (8, 10.2)), line((5, 7.2), (8, 10.2), (11, 7.2)))
icon('save', path(('M', 3.2, 2.5), ('L', 11.4, 2.5), ('L', 13.5, 4.6), ('L', 13.5, 12.8), ('Q', 13.5, 13.5, 12.8, 13.5), ('L', 3.2, 13.5), ('Q', 2.5, 13.5, 2.5, 12.8), ('L', 2.5, 3.2), ('Q', 2.5, 2.5, 3.2, 2.5)),
     line((5, 2.5), (5, 6), (10, 6), (10, 2.5)), line((5, 13.5), (5, 9.5), (11, 9.5), (11, 13.5)))
# the save button's states: the floppy outline with its shutter, and a check (saved), three dots (saving), a dot (unsaved changes)
# or an exclamation mark (failed) on the label
FLOPPY = [path(('M', 3.2, 2.5), ('L', 11.4, 2.5), ('L', 13.5, 4.6), ('L', 13.5, 12.8), ('Q', 13.5, 13.5, 12.8, 13.5), ('L', 3.2, 13.5), ('Q', 2.5, 13.5, 2.5, 12.8), ('L', 2.5, 3.2), ('Q', 2.5, 2.5, 3.2, 2.5)),
          line((5, 2.5), (5, 5.5), (10, 5.5), (10, 2.5))]
icon('save-check', *FLOPPY, line((5.4, 10.1), (7.3, 11.9), (10.7, 8.4)))
icon('save-sync', *FLOPPY, dot(5.5, 10.3, 0.85), dot(8, 10.3, 0.85), dot(10.5, 10.3, 0.85))
icon('save-dot', *FLOPPY, dot(8, 10.2, 1.6))
icon('save-alert', *FLOPPY, line((8, 8), (8, 9.9)), dot(8, 11.8, 0.8))
# the cover's buttons: upload a picture (a frame with an arrow out of it) and move the picture up / down
icon('image-upload', path(('M', 9, 4.2), ('L', 3.6, 4.2), ('Q', 2, 4.2, 2, 5.8), ('L', 2, 12.2), ('Q', 2, 13.8, 3.6, 13.8), ('L', 10.6, 13.8), ('Q', 12.2, 13.8, 12.2, 12.2), ('L', 12.2, 9.5)),
     line((2.6, 12.9), (5.4, 10), (7.4, 12), (8.6, 10.9), (11.6, 13.4)), circle(5.4, 7, 0.9), line((12.5, 7), (12.5, 1.9)), line((10.4, 4), (12.5, 1.9), (14.6, 4)))
icon('arrows-vertical', line((8, 2.5), (8, 13.5)), line((5.2, 5.3), (8, 2.5), (10.8, 5.3)), line((5.2, 10.7), (8, 13.5), (10.8, 10.7)))
icon('info', circle(8, 8, 6), line((8, 7.3), (8, 11)), dot(8, 5, 0.8))
icon('alert', circle(8, 8, 6), line((8, 4.8), (8, 8.8)), dot(8, 11.1, 0.8))
icon('globe', circle(8, 8, 6), line((2, 8), (14, 8)), path(('M', 8, 2), ('Q', 4.4, 8, 8, 14)), path(('M', 8, 2), ('Q', 11.6, 8, 8, 14)))
wifi = [dot(8, 12.4, 1.0)]
for r in (3.2, 6.2, 9.2):
    wifi.append(path(('A', 8, 12.4, r, -135, -45)))
icon('network', *wifi)
icon('shield', path(('M', 8, 1.8), ('L', 13.5, 3.8), ('L', 13.5, 8), ('C', 13.5, 11, 11, 13.2, 8, 14.4), ('C', 5, 13.2, 2.5, 11, 2.5, 8), ('L', 2.5, 3.8), ('Z',)), line((5.6, 8), (7.4, 9.8), (10.6, 6.2)))
icon('sparkle', poly((8, 1.8), (9.6, 6.4), (14.2, 8), (9.6, 9.6), (8, 14.2), (6.4, 9.6), (1.8, 8), (6.4, 6.4)))
icon('building', rrect(3.5, 2, 9, 12, 1.2), dot(6.2, 5, 0.7), dot(9.8, 5, 0.7), dot(6.2, 8, 0.7), dot(9.8, 8, 0.7), line((6.8, 14), (6.8, 11.5), (9.2, 11.5), (9.2, 14)))
icon('tag', path(('M', 2.5, 2.5), ('L', 8.4, 2.5), ('L', 13.8, 7.9), ('L', 7.9, 13.8), ('L', 2.5, 8.4), ('Z',)), dot(5.4, 5.4, 0.9))
icon('checkbox', rrect(2.5, 2.5, 11, 11, 2.2), line((5.2, 8.2), (7.2, 10.2), (11, 5.8)))
icon('list-check', line((2.4, 4.6), (3.7, 5.9), (5.7, 3.6)), line((8, 4.8), (13.6, 4.8)), line((2.4, 10.6), (3.7, 11.9), (5.7, 9.6)), line((8, 10.8), (13.6, 10.8)))
icon('radio', circle(8, 8, 5.9), dot(8, 8, 2.0))
icon('align-left', line((2.5, 4), (13.5, 4)), line((2.5, 8), (10, 8)), line((2.5, 12), (13.5, 12)))
icon('type', line((4, 3.5), (12, 3.5)), line((8, 3.5), (8, 12.5)), line((6, 12.5), (10, 12.5)))
icon('calculator', rrect(3, 1.8, 10, 12.4, 1.8), rrect(5.2, 3.9, 5.6, 2.6, 0.6), dot(5.7, 9, 0.7), dot(8, 9, 0.7), dot(10.3, 9, 0.7), dot(5.7, 11.7, 0.7), dot(8, 11.7, 0.7), dot(10.3, 11.7, 0.7))
icon('external', line((7, 3.5), (4.2, 3.5), (3.5, 4.2), (3.5, 11.8), (4.2, 12.5), (11.8, 12.5), (12.5, 11.8), (12.5, 9)), line((7.2, 8.8), (13, 3)), line((9.2, 3), (13, 3), (13, 6.8)))
icon('swap', line((3, 5.5), (12.5, 5.5)), line((10, 3), (12.5, 5.5), (10, 8)), line((13, 10.5), (3.5, 10.5)), line((6, 8), (3.5, 10.5), (6, 13)))
icon('rename', line((8, 2.5), (8, 13.5)), line((5.5, 2.5), (10.5, 2.5)), line((5.5, 13.5), (10.5, 13.5)))
icon('arrow-up', line((8, 13), (8, 3)), line((4.5, 6.5), (8, 3), (11.5, 6.5)))
icon('arrow-down', line((8, 3), (8, 13)), line((4.5, 9.5), (8, 13), (11.5, 9.5)))
icon('sigma', line((12, 3.5), (4.5, 3.5), (8.6, 8), (4.5, 12.5), (12, 12.5)))
icon('relation', circle(5.9, 8, 3.8), circle(10.1, 8, 3.8))
icon('layout', rrect(2, 2.5, 12, 11, 2), line((2, 6.5), (14, 6.5)), line((7, 6.5), (7, 13.5)))
icon('home', path(('M', 2.5, 8), ('L', 8, 2.8), ('L', 13.5, 8)), line((4, 7), (4, 13.5), (12, 13.5), (12, 7)), line((6.6, 13.5), (6.6, 10), (9.4, 10), (9.4, 13.5)))
icon('win-minimize', line((3.5, 8.5), (12.5, 8.5)))
icon('win-maximize', rrect(3, 3, 10, 10, 1.8))
icon('win-restore', rrect(2.5, 5, 8.2, 8.2, 1.5), path(('M', 5.3, 5), ('L', 5.3, 4), ('Q', 5.3, 2.5, 6.8, 2.5), ('L', 12, 2.5), ('Q', 13.5, 2.5, 13.5, 4), ('L', 13.5, 9.2), ('Q', 13.5, 10.7, 12, 10.7), ('L', 10.7, 10.7)))
icon('win-close', line((3.8, 3.8), (12.2, 12.2)), line((12.2, 3.8), (3.8, 12.2)))
icon('dot', dot(8, 8, 2.0))

# ------------------------------------------------------------------ Segoe Fluent glyph code -> icon name (what the code and the view models still say)
GLYPHS = {
    0xE70D: 'chevron-down', 0xE70E: 'chevron-up', 0xE70F: 'edit', 0xE710: 'plus', 0xE711: 'close', 0xE712: 'more', 0xE713: 'settings',
    0xE715: 'mail', 0xE717: 'phone', 0xE71B: 'link', 0xE71C: 'filter', 0xE721: 'search', 0xE723: 'paperclip', 0xE72C: 'refresh',
    0xE72E: 'lock', 0xE734: 'star', 0xE738: 'minus', 0xE73A: 'checkbox', 0xE73E: 'check', 0xE74A: 'arrow-up', 0xE74B: 'arrow-down',
    0xE74D: 'trash', 0xE74E: 'save', 0xE762: 'list-check', 0xE76B: 'chevron-left', 0xE76C: 'chevron-right', 0xE76E: 'smile',
    0xE774: 'globe', 0xE77B: 'user', 0xE783: 'alert', 0xE787: 'calendar', 0xE790: 'palette', 0xE7A6: 'redo', 0xE7A7: 'undo',
    0xE7BE: 'sparkle', 0xE80A: 'table', 0xE81C: 'history', 0xE821: 'building', 0xE895: 'refresh', 0xE898: 'upload', 0xE899: 'smile-plus',
    0xE8A5: 'page', 0xE8A7: 'external', 0xE8A9: 'layout', 0xE8AB: 'swap', 0xE8AC: 'rename', 0xE8B7: 'folder', 0xE8B9: 'gallery',
    0xE8C8: 'copy', 0xE8CB: 'sort', 0xE8D2: 'type', 0xE8E4: 'relation', 0xE8E5: 'link', 0xE8EA: 'image', 0xE8EF: 'calculator',
    0xE8F4: 'templates', 0xE8FA: 'user-plus', 0xE8FD: 'list', 0xE90A: 'comment', 0xE946: 'info', 0xE968: 'network', 0xE99A: 'sparkle',
    0xE9D2: 'timeline', 0xE9D5: 'radio', 0xE9D9: 'shield', 0xEB9F: 'image', 0xED1A: 'eye-off', 0xEDE1: 'export', 0xF0E2: 'board',
    0xF3B1: 'sign-out', 0xE9F9: 'sigma', 0xE9FA: 'clear', 0xE9FB: 'play', 0xE9FC: 'stop', 0xE9FD: 'copy', 0xE9FE: 'download',
}


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    out = os.path.join(here, '..', 'src', 'Skalda.UI.WinUI', 'Helpers', 'IconData.g.cs')
    lines_out = [
        '// <auto-generated> by tools/make-icons.py: do not edit by hand. </auto-generated>',
        'namespace Skalda.UI.WinUI.Helpers;',
        '',
        '/// <summary>Outline icons on a 16x16 grid, 1.5 px line, round caps and joins (path data for <c>PathIcon</c>, fill rule non-zero).</summary>',
        'internal static class IconData',
        '{',
        '    public static readonly IReadOnlyDictionary<string, string> Paths = new Dictionary<string, string>',
        '    {',
    ]
    for name in sorted(ICONS):
        lines_out.append(f'        ["{name}"] = "{outline(ICONS[name])}",')
    lines_out += ['    };', '', '    /// <summary>The Segoe Fluent code point that older code and the view models still use, mapped to an icon name.</summary>',
                  '    public static readonly IReadOnlyDictionary<int, string> Glyphs = new Dictionary<int, string>', '    {']
    for code in sorted(GLYPHS):
        assert GLYPHS[code] in ICONS, GLYPHS[code]
        lines_out.append(f'        [0x{code:X}] = "{GLYPHS[code]}",')
    lines_out += ['    };', '}', '']
    with open(out, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('\n'.join(lines_out))
    total = sum(len(outline(v)) for v in ICONS.values())
    print(f'{len(ICONS)} icons, {total // 1024} KB of path data -> {os.path.normpath(out)}')


if __name__ == '__main__':
    main()
