#!/usr/bin/env python3
"""Side views of a walker from a VEHICLE_ROUTE_TRACE log.

  walkplot.py <trace> <out dir> [--name <vehicle>] [--from <tick>] [--ticks n] [--every n] [--window n]

One picture per --window ticks (default 60) from --from (default: the first), --ticks of them (default: all). Each picture has
the walker in the world from its side (its heading to the right), drawn every --every ticks (default 3) as its body's line, hips,
knees, ankles and soles (one leg blue, the other red; thick while it stands); under it the same legs as they lie from the hip, the
ankle's path through the window; and its body's height, pitch and roll, speed and which feet stand, by tick.
PNG with macOS Quick Look or ImageMagick, else SVG.
"""
import math, os, shutil, subprocess, sys


def read(path, name):
    rows = []
    for line in open(path, errors="replace"):
        _, _, rest = line.rstrip("\n").partition(" ")
        if not rest.startswith("walk "):
            continue
        head, *legs = rest.split(" | ")
        f = head.split()
        if name and name not in f[1]:
            continue
        kv = dict(p.split("=", 1) for p in f[2:])
        row = dict(tick=int(kv["tick"]), pos=[float(x) for x in kv["pos"].split(",")], yaw=float(kv["yaw"]), pitch=float(kv["pitch"]),
                   roll=float(kv["roll"]), speed=float(kv["speed"]), balance=float(kv["balance"]), state=kv["state"], legs=[])
        for leg in legs:
            n = [float(x) for x in leg.split()]
            row["legs"].append(dict(thigh=n[0], shin=n[1], ankle=n[2], ahead=n[3], sole=n[4], back=n[5] == 1, hip=n[6:9], foot=n[9:12],
                                    yaw=n[12], up=n[13:16], planted=n[16] > 0, swings=n[17] > 0))
        rows.append(row)
    return rows


def side(row, origin, heading):
    """The walker's points along its heading (x) and up (y), from origin: each leg's hip, knee, ankle, heel and toes."""
    fx, fz = heading

    def flat(p):
        return ((p[0] - origin[0]) * fx + (p[2] - origin[2]) * fz, p[1])

    out = []
    for leg in row["legs"]:
        hip = flat(leg["hip"])
        up = leg["up"]
        tx, tz = math.sin(leg["yaw"]), math.cos(leg["yaw"])
        d = tx * up[0] + tz * up[2]
        toes = (tx - up[0] * d, -up[1] * d, tz - up[2] * d)
        n = math.sqrt(sum(c * c for c in toes)) or 1
        toes = [c / n for c in toes]
        foot = leg["foot"]
        ankle3 = [foot[i] + up[i] * leg["ankle"] - toes[i] * leg["ahead"] for i in range(3)]
        heel = flat([foot[i] - toes[i] * leg["sole"] / 2 for i in range(3)])
        tip = flat([foot[i] + toes[i] * leg["sole"] / 2 for i in range(3)])
        ankle = flat(ankle3)
        dx, dy = ankle[0] - hip[0], ankle[1] - hip[1]
        far = math.hypot(dx, dy) or 1e-3
        a, b = leg["thigh"], leg["shin"]
        reach = min(max(far, abs(a - b) + 0.05), a + b - 0.05)
        ux, uy = dx / far, dy / far
        cos = max(-1, min(1, (a * a + reach * reach - b * b) / (2 * a * reach)))
        sin = math.sqrt(1 - cos * cos) * (-1 if leg["back"] else 1)
        # The knee to the front (or the back) of the line from hip to ankle.
        knee = (hip[0] + ux * a * cos - uy * a * sin, hip[1] + uy * a * cos + ux * a * sin)
        if knee[0] < hip[0] + ux * a * cos and not leg["back"] or knee[0] > hip[0] + ux * a * cos and leg["back"]:
            knee = (hip[0] + ux * a * cos + uy * a * sin, hip[1] + uy * a * cos - ux * a * sin)
        out.append(dict(hip=hip, knee=knee, ankle=ankle, heel=heel, tip=tip, planted=leg["planted"], far=far / (a + b)))
    return out


COLOURS = ["#1f6fd0", "#d0401f", "#1f9f6f", "#8a4fd0"]


def draw(rows, every, out):
    first = rows[0]
    heading = (math.sin(first["yaw"]), math.cos(first["yaw"]))
    origin = first["pos"]
    ground = min(l["foot"][1] for r in rows for l in r["legs"])
    views = [(r, side(r, origin, heading)) for r in rows]
    xs = [p[0] for _, v in views for l in v for p in (l["hip"], l["tip"], l["heel"])]
    x0, x1 = min(xs) - 30, max(xs) + 30
    tall = max(l["hip"][1] for _, v in views for l in v) - ground + 40
    width = 1500
    k = min(width / (x1 - x0), 6)
    top = 30
    h1 = tall * k
    kl = 4.0
    h2 = (tall + 10) * kl
    h3 = 260
    height = max(top + h1 + h2 + h3 + 40, width)
    o = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height:.0f}" font-family="Helvetica" font-size="13">',
         f'<rect width="{width}" height="{height:.0f}" fill="#ffffff"/>',
         f'<text x="8" y="18">ticks {rows[0]["tick"]}..{rows[-1]["tick"]}  speed {rows[0]["speed"]:.0f}..{rows[-1]["speed"]:.0f} units/s '
         f'({rows[-1]["speed"] * 0.36:.0f} km/h)  drawn every {every} ticks; thick: the foot stands</text>']

    def at(p):
        return (p[0] - x0) * k, top + h1 - (p[1] - ground) * k - 8

    y = at((0, ground))[1]
    o.append(f'<line x1="0" y1="{y:.1f}" x2="{width}" y2="{y:.1f}" stroke="#888"/>')
    for n, (row, view) in enumerate(views):
        if n % every:
            continue
        c = [(row["pos"][0] - origin[0]) * heading[0] + (row["pos"][2] - origin[2]) * heading[1], row["pos"][1]]
        p = math.radians(row["pitch"])
        a, b = at((c[0] - 14 * math.cos(p), c[1] - 14 * math.sin(p))), at((c[0] + 14 * math.cos(p), c[1] + 14 * math.sin(p)))
        o.append(f'<line x1="{a[0]:.1f}" y1="{a[1]:.1f}" x2="{b[0]:.1f}" y2="{b[1]:.1f}" stroke="#444" stroke-width="2"/>')
        o.append(f'<circle cx="{b[0]:.1f}" cy="{b[1]:.1f}" r="2.5" fill="#444"/>')
        for i, l in enumerate(view):
            w = 2.2 if l["planted"] else 0.8
            pts = " ".join(f"{x:.1f},{yy:.1f}" for x, yy in (at(l["hip"]), at(l["knee"]), at(l["ankle"])))
            o.append(f'<polyline points="{pts}" fill="none" stroke="{COLOURS[i % 4]}" stroke-width="{w}" stroke-opacity="0.8"/>')
            a, b = at(l["heel"]), at(l["tip"])
            o.append(f'<line x1="{a[0]:.1f}" y1="{a[1]:.1f}" x2="{b[0]:.1f}" y2="{b[1]:.1f}" stroke="{COLOURS[i % 4]}" stroke-width="{w + 0.6}"/>')

    # From the hip: every tick's leg faint, the ankle's path.
    legs = len(views[0][1])
    cell = width / max(legs, 2)
    for i in range(legs):
        cx, cy = cell * (i + 0.5), top + h1 + 30

        def rel(l, p):
            return cx + (p[0] - l["hip"][0]) * kl, cy - (p[1] - l["hip"][1]) * kl

        o.append(f'<text x="{cx - cell / 2 + 8:.0f}" y="{cy - 8:.0f}">leg {i} from its hip (heading right)</text>')
        o.append(f'<circle cx="{cx:.1f}" cy="{cy:.1f}" r="4" fill="#444"/>')
        path = []
        for n, (row, view) in enumerate(views):
            l = view[i]
            if n % every == 0:
                pts = " ".join(f"{x:.1f},{yy:.1f}" for x, yy in (rel(l, l["hip"]), rel(l, l["knee"]), rel(l, l["ankle"])))
                o.append(f'<polyline points="{pts}" fill="none" stroke="{COLOURS[i % 4]}" stroke-width="{1.6 if l["planted"] else 0.7}" stroke-opacity="0.45"/>')
                a, b = rel(l, l["heel"]), rel(l, l["tip"])
                o.append(f'<line x1="{a[0]:.1f}" y1="{a[1]:.1f}" x2="{b[0]:.1f}" y2="{b[1]:.1f}" stroke="{COLOURS[i % 4]}" stroke-width="1.5" stroke-opacity="0.6"/>')
            path.append(rel(l, l["ankle"]))
        o.append(f'<polyline points="{" ".join(f"{x:.1f},{yy:.1f}" for x, yy in path)}" fill="none" stroke="#000" stroke-width="1"/>')
        for x, yy in path:
            o.append(f'<circle cx="{x:.1f}" cy="{yy:.1f}" r="1.4" fill="#000"/>')

    # By tick: height, pitch, roll, the legs' stretch, which feet stand.
    y0 = top + h1 + h2 + 20
    t0, t1 = rows[0]["tick"], max(rows[-1]["tick"], rows[0]["tick"] + 1)

    def tx(t):
        return 60 + (t - t0) / (t1 - t0) * (width - 80)

    def curve(values, lo, hi, band, colour, label):
        yb = y0 + band * 60
        pts = " ".join(f"{tx(r['tick']):.1f},{yb + 50 - (v - lo) / max(hi - lo, 1e-6) * 46:.1f}" for r, v in zip(rows, values))
        o.append(f'<polyline points="{pts}" fill="none" stroke="{colour}" stroke-width="1.3"/>')
        o.append(f'<text x="4" y="{yb + 14:.0f}" fill="{colour}">{label}</text>')
        o.append(f'<text x="4" y="{yb + 30:.0f}" fill="{colour}" font-size="11">{lo:.1f}..{hi:.1f}</text>')

    ys = [r["pos"][1] - ground for r in rows]
    curve(ys, min(ys), max(ys), 0, "#444", "height")
    ps, rs = [r["pitch"] for r in rows], [r["roll"] for r in rows]
    lo, hi = min(ps + rs), max(ps + rs)
    curve(ps, lo, hi, 1, "#8a4fd0", "pitch")
    curve(rs, lo, hi, 1, "#1f9f6f", "    / roll")
    for i in range(legs):
        fs = [v[i]["far"] for _, v in views]
        curve(fs, min(0.6, min(fs)), max(1.0, max(fs)), 2, COLOURS[i % 4], "stretch" if i == 0 else "")
        yb = y0 + 3 * 60 + 8 + i * 12
        for r, v in views:
            if v[i]["planted"]:
                o.append(f'<rect x="{tx(r["tick"]):.1f}" y="{yb}" width="{(width - 80) / (t1 - t0) + 0.5:.1f}" height="9" fill="{COLOURS[i % 4]}"/>')
    o.append(f'<text x="4" y="{y0 + 3 * 60 + 18:.0f}">stands</text>')
    o.append("</svg>")
    with open(out + ".svg", "w") as f:
        f.write("\n".join(o))
    if shutil.which("qlmanage"):
        subprocess.run(["qlmanage", "-t", "-s", str(width), "-o", os.path.dirname(out) or ".", out + ".svg"], check=False, capture_output=True)
        if os.path.exists(out + ".svg.png"):
            os.replace(out + ".svg.png", out + ".png")
    elif shutil.which("magick"):
        subprocess.run(["magick", "-density", "96", out + ".svg", out + ".png"], check=False, capture_output=True)
    if os.path.exists(out + ".png"):
        os.remove(out + ".svg")


def main():
    args = sys.argv[1:]
    if len(args) < 2:
        sys.exit(__doc__)

    def option(name, default):
        return type(default)(args[args.index(name) + 1]) if name in args else default

    rows = read(args[0], option("--name", ""))
    start, count, every, window = option("--from", -1), option("--ticks", 0), option("--every", 3), option("--window", 60)
    rows = [r for r in rows if r["tick"] >= start]
    if count:
        rows = rows[:count]
    os.makedirs(args[1], exist_ok=True)
    for n in range(0, len(rows), window):
        chunk = rows[n:n + window]
        if len(chunk) > 1:
            draw(chunk, every, os.path.join(args[1], f"walk-{chunk[0]['tick']:06d}"))


if __name__ == "__main__":
    main()
