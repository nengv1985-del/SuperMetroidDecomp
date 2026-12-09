"""Writes into hd-editor.html which backgrounds each room layout is drawn over.

The assets folder does not say which picture lies behind a room: each room's scene does
(godot/game/rooms/<area>/<room>.tscn, its Backdrop and BandedBackdrop nodes). This reads every
room scene and puts a table into the editor, between the ROOM-BACKDROPS markers:
{ layout file: [ { picture, x, y, repeats, sometimes }, ... ] }, every backdrop of the scene for
every layout file it names. Run it from the repository's root after room scenes change:

    python tools/hd-editor/room_backdrops.py
"""
import glob
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
EDITOR = os.path.join(ROOT, "tools", "hd-editor", "hd-editor.html")
SCRIPTS = ("Backdrop.cs", "BandedBackdrop.cs")


def backdrops_of(scene):
    text = open(scene, encoding="utf-8").read()
    scripts = {m.group(2): m.group(1) for m in re.finditer(r'\[ext_resource type="Script" path="([^"]+)" id="([^"]+)"\]', text)}
    layouts = sorted(set(re.findall(r'^LayoutFile = "([^"]+)"', text, re.M)))
    found = []
    for node in re.split(r"\n(?=\[node )", text):
        script = re.search(r'^script = ExtResource\("([^"]+)"\)', node, re.M)
        if not script or not scripts.get(script.group(1), "").endswith(SCRIPTS):
            continue
        picture = re.search(r'^Picture = "([^"]*)"', node, re.M)
        if not picture or not picture.group(1):
            continue
        at = re.search(r"^position = Vector2\(([-\d.]+), ([-\d.]+)\)", node, re.M)
        found.append({
            "picture": picture.group(1),
            "x": float(at.group(1)) if at else 0.0,
            "y": float(at.group(2)) if at else 0.0,
            "repeats": not re.search(r"^Repeats = false", node, re.M),
            "sometimes": bool(re.search(r"^PresentWhen = ", node, re.M)),
        })
    return layouts, found


def main():
    table = {}
    for scene in sorted(glob.glob(os.path.join(ROOT, "godot", "game", "rooms", "**", "*.tscn"), recursive=True)):
        layouts, found = backdrops_of(scene)
        for layout in layouts:
            table.setdefault(layout, [])
            for backdrop in found:
                if backdrop not in table[layout]:
                    table[layout].append(backdrop)
    html = open(EDITOR, encoding="utf-8").read()
    start, end = "/*ROOM-BACKDROPS*/", "/*END-ROOM-BACKDROPS*/"
    if html.count(start) != 1 or html.count(end) != 1:
        sys.exit(f"{EDITOR} has no single {start} ... {end} block to fill.")
    before, rest = html.split(start)
    _, after = rest.split(end)
    data = json.dumps(table, separators=(",", ":"), sort_keys=True)
    open(EDITOR, "w", encoding="utf-8", newline="\n").write(before + start + data + end + after)
    print(f"{len(table)} room layouts, {sum(len(v) for v in table.values())} backgrounds written into {os.path.relpath(EDITOR, ROOT)}")


if __name__ == "__main__":
    main()
