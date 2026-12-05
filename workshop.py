#!/usr/bin/env python3
"""Publishes this mod to the Steam Workshop. Identical in every mod that is published: what differs is in workshop/.

    ./workshop.py description     Print the Workshop description (workshop/description.md as BBCode).
    ./workshop.py stage           Build the release and lay out the item's content in dist/workshop/, without uploading.
    ./workshop.py create          Create a new, empty Workshop item and write its id into workshop/workshop.json.
    ./workshop.py upload [note]   Build the release (the tests run first) and upload it with its title, description, tags and
                                  preview; "note" is the change note shown on the item's page.
    ./workshop.py page            Update the item's page only (title, description, tags, visibility, preview), not its content.

workshop/workshop.json: {"id": 0, "title": "...", "tags": ["Gameplay"], "visibility": 2}
    visibility: 0 public, 1 friends only, 2 hidden, 3 unlisted.
workshop/description.md: the item's page, in Markdown. workshop/preview.png: its picture (at most 1 MiB; without it the picture is left alone).

Needs the Steam client running under an account that owns Kenshi, and SteamUploader (https://github.com/SirDoggyJvla/SteamUploader),
its binary named by STEAM_UPLOADER.
"""
import datetime
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile

ROOT = os.path.dirname(os.path.abspath(__file__))
KENSHI_APP_ID = 233860
PREVIEW_LIMIT = 1024 * 1024
CONFIG = os.path.join(ROOT, "workshop", "workshop.json")
DESCRIPTION = os.path.join(ROOT, "workshop", "description.md")
PREVIEW = os.path.join(ROOT, "workshop", "preview.png")
STAGE = os.path.join(ROOT, "dist", "workshop")


def fail(message):
    print("error: " + message, file=sys.stderr)
    raise SystemExit(1)


def mod_name():
    mods = [f for f in os.listdir(os.path.join(ROOT, "mod")) if f.endswith(".mod")]
    if len(mods) != 1:
        fail("expected exactly one .mod file in mod/")
    return mods[0][:-len(".mod")]


def manifest():
    """mod/meitou.json without its comment lines."""
    with open(os.path.join(ROOT, "mod", "meitou.json"), encoding="utf-8") as f:
        return json.loads("".join(line for line in f if not line.lstrip().startswith("//")))


def config():
    if not os.path.isfile(CONFIG):
        fail("workshop/workshop.json is missing")
    with open(CONFIG, encoding="utf-8") as f:
        return json.load(f)


# Markdown to Steam's BBCode: headings, lists, quotes, rules, code blocks, emphasis and links.

def inline(text):
    text = re.sub(r"\*{3}(.+?)\*{3}", r"[b][i]\1[/i][/b]", text)
    text = re.sub(r"\*{2}(.+?)\*{2}", r"[b]\1[/b]", text)
    text = re.sub(r"(?<![\w*])\*(?!\s)(.+?)(?<!\s)\*(?![\w*])", r"[i]\1[/i]", text)
    text = re.sub(r"~~(.+?)~~", r"[strike]\1[/strike]", text)
    text = re.sub(r"`([^`]+)`", r"[b]\1[/b]", text)
    text = re.sub(r"\[([^\]]+)\]\(([^)]+)\)", r"[url=\2]\1[/url]", text)
    return re.sub(r"(?<![=\]])\bhttps?://[^\s\[\]]+", lambda m: f"[url]{m.group(0)}[/url]", text)


def bbcode(markdown):
    out, in_list, in_code = [], False, False

    def close_list():
        nonlocal in_list
        if in_list:
            out.append("[/list]")
            in_list = False

    for line in markdown.splitlines():
        if line.startswith("```"):
            close_list()
            out.append("[/code]" if in_code else "[code]")
            in_code = not in_code
        elif in_code:
            out.append(line)
        elif m := re.match(r"^(#{1,6})\s+(.*)", line):
            close_list()
            level = min(len(m.group(1)), 3)
            out.append(f"[h{level}]{inline(m.group(2).strip())}[/h{level}]")
        elif m := re.match(r"^>\s*(.*)", line):
            close_list()
            out.append(f"[quote]{inline(m.group(1).strip())}[/quote]")
        elif m := re.match(r"^[-*+]\s+(.*)", line):
            if not in_list:
                out.append("[list]")
                in_list = True
            out.append("[*]" + inline(m.group(1).strip()))
        elif re.match(r"^[-*_]{3,}\s*$", line):
            close_list()
            out.append("[hr][/hr]")
        else:
            close_list()
            out.append(inline(line))
    close_list()
    return "\n".join(out).strip() + "\n"


def description():
    if not os.path.isfile(DESCRIPTION):
        fail("workshop/description.md is missing")
    with open(DESCRIPTION, encoding="utf-8") as f:
        return bbcode(f.read())


def stage(cfg):
    """Builds the release and lays the item out as Kenshi's own uploader does: the mod's files, _<Name>.info and _<Name>.img."""
    name, version = mod_name(), manifest().get("version", "0.0.0")
    subprocess.run([os.path.join(ROOT, "build.sh"), "release"], check=True)
    archive = os.path.join(ROOT, "dist", f"{name}-{version}.zip")
    shutil.rmtree(STAGE, ignore_errors=True)
    os.makedirs(STAGE)
    with zipfile.ZipFile(archive) as z:
        z.extractall(STAGE)
    content = os.path.join(STAGE, name)

    tags = "".join(f"\n    <string>{t}</string>" for t in cfg.get("tags", []))
    now = datetime.datetime.now().astimezone().isoformat()
    with open(os.path.join(content, f"_{name}.info"), "w", encoding="utf-8") as f:
        f.write('<?xml version="1.0"?>\n'
                '<ModData xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">\n'
                f"  <id>{cfg.get('id', 0)}</id>\n  <mod>{name}</mod>\n  <title>{cfg['title']}</title>\n  <tags>{tags}\n  </tags>\n"
                f"  <visibility>{cfg.get('visibility', 2)}</visibility>\n  <lastUpdate>{now}</lastUpdate>\n</ModData>")
    if os.path.isfile(PREVIEW):
        shutil.copyfile(PREVIEW, os.path.join(content, f"_{name}.img"))

    size = sum(os.path.getsize(os.path.join(d, f)) for d, _, files in os.walk(content) for f in files)
    print(f"==> staged {content} ({size / 1048576:.1f} MB)")
    return content


def uploader(arguments):
    """Runs SteamUploader as Kenshi: Steam takes the app from steam_appid.txt in the working directory."""
    binary = os.environ.get("STEAM_UPLOADER", "")
    if not os.path.isfile(binary):
        fail("set STEAM_UPLOADER to the SteamUploader binary")
    with tempfile.TemporaryDirectory() as cwd:
        with open(os.path.join(cwd, "steam_appid.txt"), "w") as f:
            f.write(str(KENSHI_APP_ID))
        env = dict(os.environ, SteamAppId=str(KENSHI_APP_ID), SteamGameId=str(KENSHI_APP_ID))
        command = [binary, "-a", str(KENSHI_APP_ID)] + arguments
        print("==> " + " ".join(command))
        result = subprocess.run(command, cwd=cwd, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        print(result.stdout, end="")
        if result.returncode != 0:
            fail(f"SteamUploader exited with {result.returncode}")
        return result.stdout


def create():
    cfg = config()
    if cfg.get("id"):
        fail(f"workshop/workshop.json already names item {cfg['id']}")
    output = uploader(["--new", "-t", cfg["title"], "-v", "2"])
    found = re.search(r"created successfully at workshop (\d+)", output)
    if not found:
        fail("the item's id was not found in the output: put it into workshop/workshop.json by hand")
    cfg["id"] = int(found.group(1))
    with open(CONFIG, "w", encoding="utf-8") as f:
        json.dump(cfg, f, indent=2)
        f.write("\n")
    print(f"==> created https://steamcommunity.com/sharedfiles/filedetails/?id={cfg['id']} (hidden), id saved")


def upload(note, content_too=True):
    cfg = config()
    if not cfg.get("id"):
        fail("no item yet: run ./workshop.py create first")
    picture = os.path.isfile(PREVIEW)
    if not picture:
        print("warning: no workshop/preview.png: the item's picture is left as it is")
    elif os.path.getsize(PREVIEW) > PREVIEW_LIMIT:
        fail("workshop/preview.png is over 1 MiB")
    text = description()
    content = stage(cfg) if content_too else None
    with tempfile.TemporaryDirectory() as temp:
        description_file, note_file = os.path.join(temp, "description.txt"), os.path.join(temp, "note.txt")
        with open(description_file, "w", encoding="utf-8") as f:
            f.write(text)
        with open(note_file, "w", encoding="utf-8") as f:
            f.write(note or f"Version {manifest().get('version', '')}")
        uploader(["-w", str(cfg["id"]), "-t", cfg["title"], "-d", description_file,
                  "-T", ",".join(cfg.get("tags", [])), "-v", str(cfg.get("visibility", 2))]
                 + (["-c", content, "-P", note_file] if content else []) + (["-p", PREVIEW] if picture else []))
    print(f"==> uploaded https://steamcommunity.com/sharedfiles/filedetails/?id={cfg['id']}")


if __name__ == "__main__":
    mode = sys.argv[1] if len(sys.argv) > 1 else ""
    if mode == "description":
        print(description(), end="")
    elif mode == "stage":
        stage(config())
    elif mode == "create":
        create()
    elif mode == "upload":
        upload(" ".join(sys.argv[2:]))
    elif mode == "page":
        upload("", content_too=False)
    else:
        print(__doc__)
        raise SystemExit(2)
