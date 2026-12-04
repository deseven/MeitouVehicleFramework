#!/usr/bin/env python3
"""Pictures of the air vehicles from a VEHICLE_ROUTE_TRACE log (README.md "Debugging"): a flight is three-dimensional, so two views.

  flightplot.py <trace> <out dir> [--from tick] [--to tick] [--around tick [--span ticks]] [--name file]

Top: from above (+X right, +Z down, as the game's map): each one's track, a dot every second of game time and its rotor's sweep every
few, the tick beside it now and then; a thin line from a wedge's follower to its place; x: something tall its looks met.
Bottom: from the side, along the straight line from where the first one started to where it ended: each one's height (solid), the
height its pilot asks for (dotted), the ground under it (brown), the trees round it (green: their mean, light green: the tallest),
what its looks met as sticks up to their tops. Both: a red star where one lost health, a black cross where it began to fall, the
phase's name where it changes. One picture for the whole log or the ticks asked for; PNG with macOS Quick Look or ImageMagick, else SVG.
"""
import math, os, re, shutil, subprocess, sys

COLOURS = ["#1f77b4", "#d62728", "#2ca02c", "#9467bd", "#ff7f0e", "#17becf", "#8c564b", "#e377c2"]
FIELD = re.compile(r"(\w+)=(\([^)]*\)|\S+)")


def numbers(text):
    return [float(n) for n in text.strip("()").split(",")]


def read(path):
    """The flight lines by vehicle (each a list of samples in tick order) and what the looks met (tick, x, top, z)."""
    craft, seen = {}, []
    for line in open(path, errors="replace"):
        _, _, rest = line.rstrip("\n").partition(" ")
        if rest.startswith("flight-seen "):
            f = dict(FIELD.findall(rest))
            x, y, z = numbers(f["at"])
            seen.append((int(rest.split()[2]), x, y, z))
        elif rest.startswith("flight "):
            words = rest.split()
            f = dict(FIELD.findall(rest))
            x, y, z = numbers(f["at"])
            s = dict(tick=int(words[3]), phase=words[4], x=x, y=y, z=z, above=float(f["above"]), health=float(f["health"]),
                     ground=float(f.get("ground", y - float(f["above"]))), floor=float(f.get("floor", "nan")),
                     rotor=float(f.get("rotor", 50)), slot=numbers(f["slot"]) if "slot" in f else None,
                     trees=[float(n) for n in f["trees"].split("/")] if "trees" in f else None)
            craft.setdefault(words[1], []).append(s)
    return craft, seen


def picture(craft, seen, lo, hi, out):
    craft = {k: [s for s in v if lo <= s["tick"] <= hi] for k, v in craft.items()}
    craft = {k: v for k, v in craft.items() if v}
    if not craft:
        sys.exit("no flight lines in those ticks")

    seen = [o for o in seen if lo <= o[0] <= hi]
    seen = seen[::max(1, len(seen) // 2500)]   # a long flight over a forest meets tens of thousands
    everything = [s for v in craft.values() for s in v]
    first = min(craft.values(), key=lambda v: v[0]["tick"])
    ax, az, bx, bz = first[0]["x"], first[0]["z"], first[-1]["x"], first[-1]["z"]
    length = math.hypot(bx - ax, bz - az) or 1
    ux, uz = (bx - ax) / length, (bz - az) / length
    along = lambda x, z: (x - ax) * ux + (z - az) * uz
    beside = lambda x, z: -(x - ax) * uz + (z - az) * ux

    W, PAD = 1800, 70
    # Top view: its scale from the box of the tracks.
    x0, x1 = min(s["x"] for s in everything), max(s["x"] for s in everything)
    z0, z1 = min(s["z"] for s in everything), max(s["z"] for s in everything)
    margin = 0.06 * max(x1 - x0, z1 - z0) + 150
    x0, x1, z0, z1 = x0 - margin, x1 + margin, z0 - margin, z1 + margin
    k = (W - 2 * PAD) / (x1 - x0)
    top_h = min(1100, max(420, (z1 - z0) * k))
    k = min(k, top_h / (z1 - z0))
    tx = lambda x: PAD + (x - x0) * k
    tz = lambda z: PAD + (z - z0) * k

    # Side view.
    a0, a1 = min(along(s["x"], s["z"]) for s in everything), max(along(s["x"], s["z"]) for s in everything)
    a0, a1 = a0 - 100, a1 + 100
    tops = [s["y"] for s in everything] + [o[2] for o in seen] + [s["trees"][1] for s in everything if s["trees"]]
    y0, y1 = min(s["ground"] for s in everything) - 40, max(tops) + 60
    side_top, side_h = PAD + top_h + 90, 620
    sx = lambda a: PAD + (a - a0) * (W - 2 * PAD) / (a1 - a0)
    sy = lambda y: side_top + side_h - (y - y0) * side_h / (y1 - y0)
    H = side_top + side_h + PAD

    svg = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H:.0f}" font-family="Helvetica" font-size="13">',
           f'<rect width="{W}" height="{H:.0f}" fill="#f6f3ea"/>',
           f'<rect x="{PAD}" y="{PAD}" width="{W - 2 * PAD}" height="{top_h:.0f}" fill="#fffdf6" stroke="#888"/>',
           f'<rect x="{PAD}" y="{side_top}" width="{W - 2 * PAD}" height="{side_h}" fill="#fffdf6" stroke="#888"/>',
           f'<text x="{PAD}" y="{PAD - 28}" font-size="17">ticks {lo}..{hi}: from above (+X right, +Z down), {1 / k:.1f} units a pixel; '
           f'grid {grid(x1 - x0):.0f} units</text>',
           f'<text x="{PAD}" y="{side_top - 28}" font-size="17">from the side along the leg ({length / 10:.0f} m): height, the height '
           f'asked (dotted), ground (brown), trees round it (green mean, light tallest)</text>']

    step = grid(x1 - x0)
    g = math.ceil(x0 / step) * step
    while g < x1:
        svg.append(f'<line x1="{tx(g):.1f}" y1="{PAD}" x2="{tx(g):.1f}" y2="{PAD + top_h:.0f}" stroke="#e4e0d2"/>')
        svg.append(f'<text x="{tx(g) + 3:.1f}" y="{PAD + top_h - 5:.0f}" fill="#999">{g:.0f}</text>')
        g += step
    g = math.ceil(z0 / step) * step
    while g < z1 and tz(g) < PAD + top_h:
        svg.append(f'<line x1="{PAD}" y1="{tz(g):.1f}" x2="{W - PAD}" y2="{tz(g):.1f}" stroke="#e4e0d2"/>')
        svg.append(f'<text x="{PAD + 3}" y="{tz(g) - 3:.1f}" fill="#999">{g:.0f}</text>')
        g += step
    hstep = grid(y1 - y0)
    g = math.ceil(y0 / hstep) * hstep
    while g < y1:
        svg.append(f'<line x1="{PAD}" y1="{sy(g):.1f}" x2="{W - PAD}" y2="{sy(g):.1f}" stroke="#e4e0d2"/>')
        svg.append(f'<text x="{PAD - 8}" y="{sy(g) + 4:.1f}" fill="#777" text-anchor="end">{g / 10:.0f} m</text>')
        g += hstep
    astep = grid(a1 - a0)
    g = math.ceil(a0 / astep) * astep
    while g < a1:
        svg.append(f'<line x1="{sx(g):.1f}" y1="{side_top}" x2="{sx(g):.1f}" y2="{side_top + side_h}" stroke="#e4e0d2"/>')
        svg.append(f'<text x="{sx(g):.1f}" y="{side_top + side_h + 18}" fill="#777" text-anchor="middle">{g / 10:.0f} m</text>')
        g += astep

    for _, x, y, z in seen:
        if PAD <= tz(z) <= PAD + top_h:
            svg.append(f'<path d="M{tx(x) - 4:.1f},{tz(z) - 4:.1f} l8,8 m-8,0 l8,-8" stroke="#555" fill="none"/>')
        ground = min(everything, key=lambda s: (s["x"] - x) ** 2 + (s["z"] - z) ** 2)["ground"]
        svg.append(f'<line x1="{sx(along(x, z)):.1f}" y1="{sy(ground):.1f}" x2="{sx(along(x, z)):.1f}" y2="{sy(y):.1f}" stroke="#555" '
                   f'stroke-opacity="0.45"/>')

    span = hi - lo
    dot = max(30, round(span / 240 / 30) * 30)
    ring = max(dot, round(span / 14 / dot) * dot)
    for n, (name, track) in enumerate(sorted(craft.items())):
        colour = COLOURS[n % len(COLOURS)]
        label = name.split("-")[-1]
        line = lambda pts, extra: svg.append(f'<polyline points="{" ".join(f"{a:.1f},{b:.1f}" for a, b in pts)}" fill="none" {extra}/>')
        line([(tx(s["x"]), tz(s["z"])) for s in track], f'stroke="{colour}" stroke-width="2"')
        side = [(sx(along(s["x"], s["z"])), s) for s in track]
        line([(a, sy(s["ground"])) for a, s in side], 'stroke="#8a5a2b" stroke-width="1.5"')
        if any(s["trees"] for s in track):
            for pick, shade in ((0, "#2e8b3a"), (1, "#9bd49f")):
                run = []
                for a, s in side + [(0, dict(trees=None))]:
                    if s["trees"]:
                        run.append((a, sy(s["trees"][pick])))
                    elif run:
                        line(run, f'stroke="{shade}" stroke-width="1.5"')
                        run = []
        line([(a, sy(s["floor"])) for a, s in side if s["floor"] == s["floor"] and y0 < s["floor"] < y1],
             f'stroke="{colour}" stroke-dasharray="2 4"')
        line([(a, sy(s["y"])) for a, s in side], f'stroke="{colour}" stroke-width="2.5"')

        phase, health = None, track[0]["health"]
        for s in track:
            px, pz, pa, py = tx(s["x"]), tz(s["z"]), sx(along(s["x"], s["z"])), sy(s["y"])
            if s["tick"] % dot == 0:
                svg.append(f'<circle cx="{px:.1f}" cy="{pz:.1f}" r="2.5" fill="{colour}"/>')
            if s["tick"] % ring == 0:
                svg.append(f'<circle cx="{px:.1f}" cy="{pz:.1f}" r="{max(3, s["rotor"] * k):.1f}" fill="{colour}" fill-opacity="0.12" '
                           f'stroke="{colour}"/>')
                svg.append(f'<text x="{px + 6:.1f}" y="{pz - 6:.1f}" fill="{colour}">{s["tick"]}</text>')
                svg.append(f'<circle cx="{pa:.1f}" cy="{py:.1f}" r="3.5" fill="{colour}"/>')
                svg.append(f'<text x="{pa + 5:.1f}" y="{py - 6:.1f}" fill="{colour}">{s["tick"]}</text>')
                if s["slot"]:
                    svg.append(f'<line x1="{px:.1f}" y1="{pz:.1f}" x2="{tx(s["slot"][0]):.1f}" y2="{tz(s["slot"][1]):.1f}" stroke="{colour}" '
                               f'stroke-dasharray="3 3"/>')
            if s["phase"] != phase:
                phase = s["phase"]
                mark = f'<path d="M{{0:.1f}},{{1:.1f}} m-7,-7 l14,14 m-14,0 l14,-14" stroke="#000" stroke-width="3" fill="none"/>'
                if phase == "Falling":
                    svg.extend([mark.format(px, pz), mark.format(pa, py)])
                svg.append(f'<text x="{pa + 6:.1f}" y="{py + 16:.1f}" fill="{colour}" font-size="12">{label} {phase}</text>')
            if s["health"] < health - 0.005:
                for cx, cy in ((px, pz), (pa, py)):
                    svg.append(f'<text x="{cx:.1f}" y="{cy + 8:.1f}" fill="#e00000" font-size="26" text-anchor="middle">&#9733;</text>')
                svg.append(f'<text x="{px + 12:.1f}" y="{pz + 18:.1f}" fill="#e00000">{label} {health:.2f} to {s["health"]:.2f} at {s["tick"]}</text>')
            health = s["health"]

        svg.append(f'<rect x="{W - PAD - 190}" y="{PAD + 10 + 22 * n}" width="14" height="14" fill="{colour}"/>')
        svg.append(f'<text x="{W - PAD - 170}" y="{PAD + 22 + 22 * n}">{name}</text>')

    svg.append("</svg>")
    with open(out + ".svg", "w") as f:
        f.write("\n".join(svg))

    quick, magick, svg_file = shutil.which("qlmanage"), shutil.which("magick"), out + ".svg"
    folder = os.path.dirname(svg_file) or "."
    if quick and subprocess.run([quick, "-t", "-s", str(W), "-o", folder, svg_file], capture_output=True).returncode == 0 \
            and os.path.exists(svg_file + ".png"):
        os.replace(svg_file + ".png", out + ".png")
        os.remove(svg_file)
        return out + ".png"

    if magick and subprocess.run([magick, svg_file, out + ".png"], capture_output=True).returncode == 0:
        os.remove(svg_file)
        return out + ".png"

    return out + ".svg"


def grid(span):
    """A round step that gives about eight lines over span."""
    step = 10 ** math.floor(math.log10(max(span, 1) / 8))
    return next(step * m for m in (1, 2, 5, 10) if span / (step * m) <= 10)


def main():
    args = sys.argv[1:]
    if len(args) < 2:
        sys.exit(__doc__)

    take = lambda flag, default: type(default)(args[args.index(flag) + 1]) if flag in args else default
    craft, seen = read(args[0])
    if not craft:
        sys.exit("no flight lines in the log")

    ticks = [s["tick"] for v in craft.values() for s in v]
    lo, hi = take("--from", min(ticks)), take("--to", max(ticks))
    if "--around" in args:
        lo, hi = take("--around", 0) - take("--span", 300), take("--around", 0) + take("--span", 300)

    os.makedirs(args[1], exist_ok=True)
    print(picture(craft, seen, lo, hi, os.path.join(args[1], take("--name", f"flight-{lo}-{hi}"))))


main()
