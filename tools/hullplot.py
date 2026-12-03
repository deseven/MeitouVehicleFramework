#!/usr/bin/env python3
"""Top-down pictures of the hulls from a VEHICLE_ROUTE_TRACE log (README.md "Debugging").

  hullplot.py <trace> <out dir> [--bumps [n]] [--at HH:MM:SS ...] [--every s] [--trail s]

--bumps: one picture per bump (the first n, default 12); --at: the picture nearest each time; --every: one each s seconds.
Each hull is its rectangle (bow marked), its name, speed and cap; a line to the point it steers for; a dashed line to its place in
its column (a ring); its track over the last --trail seconds (default 40). Red: the two that bumped; orange: on a way of its own;
purple: waiting at the side; grey: lying still. +X right, +Z down, as the game's map. PNG with macOS Quick Look or ImageMagick, else SVG.
"""
import math, os, shutil, subprocess, sys


def read(path):
    shots, bumps = [], []
    for line in open(path, errors="replace"):
        stamp, _, rest = line.rstrip("\n").partition(" ")
        if rest.startswith("bump "):
            bumps.append((stamp, rest.split()[1:3]))
        elif rest.startswith("hulls "):
            hulls = {}
            for part in rest[6:].split(" | "):
                f = part.split()
                if len(f) < 15:
                    continue
                hulls[f[0]] = dict(x=float(f[1]), z=float(f[2]), hx=float(f[3]), hz=float(f[4]), w=float(f[5]), l=float(f[6]),
                                   v=float(f[7]), ax=float(f[8]), az=float(f[9]), ev=float(f[10]), cap=float(f[11]), mode=f[12],
                                   px=float(f[13]), pz=float(f[14]))
            shots.append((stamp, hulls))
    return shots, bumps


def seconds(stamp):
    h, m, s = stamp.split(":")
    return int(h) * 3600 + int(m) * 60 + float(s)


def draw(shots, index, red, trail, out):
    stamp, hulls = shots[index]
    moving = [h for h in hulls.values() if h["mode"] != "still"] or list(hulls.values())
    xs = [h["x"] for h in moving] + [h["px"] for h in moving]
    zs = [h["z"] for h in moving] + [h["pz"] for h in moving]
    span = max(max(xs) - min(xs), max(zs) - min(zs), 600) + 500
    cx, cz, size = (max(xs) + min(xs)) / 2, (max(zs) + min(zs)) / 2, 1100
    k = size / span

    def at(x, z):
        return (x - cx) * k + size / 2, (z - cz) * k + size / 2

    colours = {"own": "#e08a00", "aside": "#8a4fd0", "still": "#999999", "line": "#1f6fd0", "alone": "#1f9f6f"}
    o = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" font-family="Helvetica" font-size="13">',
         f'<rect width="{size}" height="{size}" fill="#eef4f8"/>',
         f'<text x="8" y="18">{stamp}  {"bump: " + " ".join(red) if red else ""}  (grid 100 units = 10 m)</text>']
    step = 100
    g = math.floor((cx - span / 2) / step) * step
    while g < cx + span / 2:
        x, _ = at(g, 0)
        o.append(f'<line x1="{x:.0f}" y1="0" x2="{x:.0f}" y2="{size}" stroke="#d5e0e8"/>')
        g += step
    g = math.floor((cz - span / 2) / step) * step
    while g < cz + span / 2:
        _, y = at(0, g)
        o.append(f'<line x1="0" y1="{y:.0f}" x2="{size}" y2="{y:.0f}" stroke="#d5e0e8"/>')
        g += step

    now = seconds(stamp)
    for name, h in hulls.items():
        colour = "#d01f1f" if name in red else colours.get(h["mode"], "#1f6fd0")
        track = [at(s[1][name]["x"], s[1][name]["z"]) for s in shots[max(0, index - 400):index + 1]
                 if name in s[1] and 0 <= now - seconds(s[0]) <= trail]
        if len(track) > 1:
            o.append(f'<polyline points="{" ".join(f"{x:.1f},{y:.1f}" for x, y in track)}" fill="none" stroke="{colour}" stroke-opacity="0.35" stroke-width="2"/>')

        fx, fz, sx, sz = h["hx"], h["hz"], h["hz"], -h["hx"]
        corners = [(h["x"] + fx * a * h["l"] / 2 + sx * b * h["w"] / 2, h["z"] + fz * a * h["l"] / 2 + sz * b * h["w"] / 2)
                   for a, b in ((1, 0.35), (1, -0.35), (0.7, -1), (-1, -1), (-1, 1), (0.7, 1))]
        pts = " ".join(f"{x:.1f},{y:.1f}" for x, y in (at(*c) for c in corners))
        o.append(f'<polygon points="{pts}" fill="{colour}" fill-opacity="0.45" stroke="{colour}" stroke-width="1.5"/>')
        x, y = at(h["x"], h["z"])
        if h["mode"] != "still":
            ax, ay = at(h["ax"], h["az"])
            o.append(f'<line x1="{x:.1f}" y1="{y:.1f}" x2="{ax:.1f}" y2="{ay:.1f}" stroke="#111" stroke-width="1.2"/>')
            o.append(f'<circle cx="{ax:.1f}" cy="{ay:.1f}" r="3" fill="#111"/>')
            px, py = at(h["px"], h["pz"])
            o.append(f'<line x1="{x:.1f}" y1="{y:.1f}" x2="{px:.1f}" y2="{py:.1f}" stroke="{colour}" stroke-dasharray="4 3"/>')
            o.append(f'<circle cx="{px:.1f}" cy="{py:.1f}" r="6" fill="none" stroke="{colour}" stroke-width="2"/>')
        label = f'{name.replace("meitou-", "")} v{h["v"]:.0f} c{h["cap"]:.0f} {h["mode"]}' + (f' ev{h["ev"]:+.1f}' if h["ev"] else "")
        o.append(f'<text x="{x + 10:.0f}" y="{y - 10:.0f}" stroke="#fff" stroke-width="3" paint-order="stroke">{label}</text>')
    o.append("</svg>")

    svg = os.path.join(out, f'{stamp.replace(":", "").replace(".", "_")}.svg')
    open(svg, "w").write("\n".join(o))
    quick, magick = shutil.which("qlmanage"), shutil.which("magick")
    if quick and subprocess.run([quick, "-t", "-s", str(size), "-o", out, svg], capture_output=True).returncode == 0 and os.path.exists(svg + ".png"):
        os.replace(svg + ".png", svg[:-4] + ".png")
        os.remove(svg)
        svg = svg[:-4] + ".png"
    elif magick and subprocess.run([magick, svg, svg[:-4] + ".png"], capture_output=True).returncode == 0:
        os.remove(svg)
        svg = svg[:-4] + ".png"
    print(svg, "bump " + " ".join(red) if red else "")


def main():
    args = sys.argv[1:]
    if len(args) < 2:
        sys.exit(__doc__)
    shots, bumps = read(args[0])
    os.makedirs(args[1], exist_ok=True)
    trail = float(args[args.index("--trail") + 1]) if "--trail" in args else 40
    if not shots:
        sys.exit("no hulls lines in the trace")

    def nearest(stamp):
        t = seconds(stamp)
        return min(range(len(shots)), key=lambda i: abs(seconds(shots[i][0]) - t))

    print(f"{len(shots)} pictures' worth of data, {len(bumps)} bumps")
    if "--bumps" in args:
        i = args.index("--bumps")
        most = int(args[i + 1]) if i + 1 < len(args) and args[i + 1].isdigit() else 12
        for stamp, pair in bumps[:most]:
            draw(shots, nearest(stamp), pair, trail, args[1])
    if "--at" in args:
        i = args.index("--at") + 1
        while i < len(args) and not args[i].startswith("--"):
            draw(shots, nearest(args[i]), [], trail, args[1])
            i += 1
    if "--every" in args:
        gap, last = float(args[args.index("--every") + 1]), -1e9
        for i, (stamp, _) in enumerate(shots):
            if seconds(stamp) - last >= gap:
                last = seconds(stamp)
                draw(shots, i, [], trail, args[1])


main()
