"""Compile and verify the original Super Geotuner station sprite and motion."""
from __future__ import annotations

import argparse
import hashlib
import json
import math
import os
import struct
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

from kanim import corners, read_anim, read_build, render_frame

ART = Path(__file__).resolve().parent
REPO = ART.parent
LEGACY_TOOLS = REPO.parent / "oni-geyser-migration" / "original-art" / "tools"
KEY = "oni_super_geotuner"
FPS = 30
INTERVAL_MS = 33
SOURCE = ART / "sources" / "station_sheet.png"
RECEIPT = ART / "assets.json"
ASSETS = REPO / "anim" / "assets" / KEY
ASSET_FILES = (f"{KEY}.png", f"{KEY}_build.bytes", f"{KEY}_anim.bytes")
CLIPS = {
    "off": 4,
    "on": 4,
    "broadcasting": 30,
    "place": 5,
    "ui": 4,
    "working_pre": 64,
    "working_loop": 150,
    "working_pst": 62,
}
# Reviewed source-sheet rectangles. The SCML uses one frame for each distinct
# sprite and independently animates positions and alpha on the packed atlas.
REGIONS = {
    "body": (0, 0, 1150, 1024),
    "amber": (1170, 180, 1460, 391),
    "cyan": (1170, 403, 1460, 579),
    "sheen": (1170, 590, 1460, 820),
}
ICON_PIXELS = 192
LAYERS = (("body", "body"), ("console", "amber"), ("coil", "cyan"), ("lens", "sheen"))


def digest(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def extract(folder: Path, pillow_dir: Path) -> tuple[dict, tuple[int, int, int, int]]:
    if pillow_dir.is_dir():
        sys.path.insert(0, str(pillow_dir))
    from PIL import Image

    image = Image.open(SOURCE).convert("RGBA")
    if image.size != (1536, 1024):
        raise ValueError(f"Unexpected source dimensions: {image.size}")
    parts = {}
    body_bounds = None
    for name, region in REGIONS.items():
        crop = image.crop(region)
        alpha = crop.getchannel("A")
        # Ignore distant low-opacity generation haze when locating the artwork.
        # Keep the actual antialiasing and glow inside the padded crop.
        visible = alpha.point(lambda value: 255 if value >= 16 else 0).getbbox()
        if visible is None or any(s == 0 for s in visible[:2]) or visible[2] == crop.width or visible[3] == crop.height:
            raise ValueError(f"{name} cannot be safely separated from the source sheet")
        left, top, right, bottom = visible
        margin = 3 if name == "body" else 10
        bounds = (max(0, left - margin), max(0, top - margin),
                  min(crop.width, right + margin), min(crop.height, bottom + margin))
        parts[name] = crop.crop(bounds)
        parts[name].save(folder / f"{name}_0.png")
        if name == "body":
            body_bounds = bounds
    # The game's menu extracts frame zero of the BILD symbol named ui.
    parts["ui"] = parts["body"].copy()
    parts["ui"].thumbnail((ICON_PIXELS, ICON_PIXELS), Image.Resampling.LANCZOS)
    parts["ui"].save(folder / "ui_0.png")
    return parts, body_bounds


def pose(clip: str, ratio: float) -> tuple[float, float, float, float]:
    """Return console, coil, lens alpha and lens's small horizontal shift."""
    pulse = (1 - math.cos(math.tau * ratio)) / 2
    if clip == "broadcasting":
        return 0.26, 0.31 + 0.21 * pulse, 0.20 + 0.19 * pulse, 20 * math.sin(math.tau * ratio)
    if clip == "working_pre":
        return 0.10 + 0.68 * ratio, 0.10 * ratio, 0.14 * ratio, -24 + 24 * ratio
    if clip == "working_loop":
        return 0.51 + 0.30 * pulse, 0.12 + 0.13 * pulse, 0.13 + 0.14 * pulse, 23 * math.sin(math.tau * ratio)
    if clip == "working_pst":
        return 0.56 * (1 - ratio), 0.19 * (1 - ratio), 0.18 * (1 - ratio), 24 * ratio
    if clip == "on":
        return 0.10, 0, 0, 0
    return 0, 0, 0, 0


def write_scml(folder: Path, parts: dict, body_bounds: tuple[int, int, int, int]) -> Path:
    root = ET.Element("spriter_data", scml_version="1.0", generator="OniSuperGeotuner station art")
    source_folder = ET.SubElement(root, "folder", id="0")
    ids = {name: index for index, name in enumerate(parts)}
    for name, sprite in parts.items():
        ET.SubElement(source_folder, "file", id=str(ids[name]), name=f"{name}_0.png",
                      width=str(sprite.width), height=str(sprite.height), pivot_x="0.5",
                      pivot_y="0" if name in ("body", "ui") else "0.5")
    entity = ET.SubElement(root, "entity", id="0", name=KEY)
    left, top, right, bottom = body_bounds
    # 100 SCML pixels per world cell. Preserve the authored aspect ratio.
    scale = min(420 / (right - left), 321 / (bottom - top))
    center_x = (left + right) / 2
    floor = -16

    def placement(x, y, width, sprite):
        size = width * scale / parts[sprite].width
        return ((x - center_x) * scale + 7, (bottom - y) * scale + floor, size)

    amber_x, amber_y, amber_scale = placement(277, 546, 88, "amber")
    coil_x, coil_y, coil_scale = placement(910, 244, 149, "cyan")
    lens_x, lens_y, lens_scale = placement(609, 578, 126, "sheen")
    for clip_index, (name, count) in enumerate(CLIPS.items()):
        loop = name in ("off", "on", "broadcasting", "working_loop")
        animation = ET.SubElement(entity, "animation", id=str(clip_index), name=name,
                                  length=str(count * INTERVAL_MS), interval=str(INTERVAL_MS),
                                  looping=str(loop).lower())
        mainline = ET.SubElement(animation, "mainline")
        active_layers = LAYERS[:1] if name in ("off", "place") else LAYERS
        if name == "ui":
            active_layers = (("ui", "ui"),)
        timelines = [
            ET.SubElement(animation, "timeline", id=str(i), name=f"{layer}_0", object_type="sprite")
            for i, (layer, _) in enumerate(active_layers)
        ]
        for frame in range(count):
            time = str(frame * INTERVAL_MS)
            key = ET.SubElement(mainline, "key", id=str(frame), time=time)
            ratio = frame / (count if loop else count - 1)
            amber, coil, lens, lens_shift = pose(name, ratio)
            transforms = (
                (7, floor, scale, 0, 1),
                (amber_x, amber_y, amber_scale, 0, amber),
                (coil_x, coil_y, coil_scale, 44, coil),
                (lens_x + lens_shift * scale, lens_y, lens_scale, 0, lens),
            )
            for index, (_, sprite) in enumerate(active_layers):
                x, y, factor, angle, opacity = transforms[index]
                scale_x = scale_y = factor
                if sprite == "ui":
                    scale_x *= parts["body"].width / parts["ui"].width
                    scale_y *= parts["body"].height / parts["ui"].height
                ET.SubElement(key, "object_ref", id=str(index), timeline=str(index),
                              key=str(frame), z_index=str(index), a=f"{opacity:.6f}")
                timeline_key = ET.SubElement(timelines[index], "key", id=str(frame), time=time, spin="1")
                ET.SubElement(timeline_key, "object", folder="0", file=str(ids[sprite]),
                              x=f"{x:.8f}", y=f"{y:.8f}", scale_x=f"{scale_x:.8f}", scale_y=f"{scale_y:.8f}",
                              angle=str(angle))
    ET.indent(root, space="  ")
    scml = folder / f"{KEY}.scml"
    ET.ElementTree(root).write(scml, encoding="utf-8", xml_declaration=True)
    return scml


def bounds(build: dict, frame: dict) -> tuple[float, float, float, float]:
    points = [point for element in frame["elements"] if element["color"][3] > 0
              for point in corners(build, element)]
    if not points:
        raise ValueError("Station animation frame has no geometry")
    left, top = min(x for x, _ in points), min(y for _, y in points)
    right, bottom = max(x for x, _ in points), max(y for _, y in points)
    return left, top, right, bottom


def normalize(build: dict, path: Path) -> None:
    anim = read_anim(path)
    data = bytearray(path.read_bytes())
    frames = [frame for clip in anim["clips"].values() for frame in clip["frames"]]
    struct.pack_into("<ii", data, 8, sum(len(frame["elements"]) for frame in frames), len(frames))
    for clip in anim["clips"].values():
        # SCML integer milliseconds require 33 ms keys. KAnim supports the
        # exact stock 30 fps duration, including synced Duplicant work clips.
        struct.pack_into("<f", data, clip["rate_offset"], FPS)
        for frame in clip["frames"]:
            left, top, right, bottom = bounds(build, frame)
            struct.pack_into("<4f", data, frame["offset"], (left + right) / 2,
                             (top + bottom) / 2, right - left, bottom - top)
    path.write_bytes(data)


def validate_assets(folder: Path) -> dict:
    if set(path.name for path in folder.iterdir()) != set(ASSET_FILES):
        raise ValueError("Unexpected station runtime files")
    atlas_header = (folder / ASSET_FILES[0]).read_bytes()[:26]
    if len(atlas_header) != 26 or not atlas_header.startswith(b"\x89PNG\r\n\x1a\n") or atlas_header[25] != 6:
        raise ValueError("Station atlas must be RGBA PNG")
    atlas_width, atlas_height = struct.unpack_from(">II", atlas_header, 16)
    build = read_build(folder / ASSET_FILES[1])
    anim = read_anim(folder / ASSET_FILES[2])
    symbols = {symbol["name"]: symbol for symbol in build["symbols"].values()}
    if build["name"] != KEY or symbols.keys() != set(REGIONS) | {"ui"} or build["frame_count"] != len(symbols):
        raise ValueError("Unexpected station build identity or symbols")
    for symbol in symbols.values():
        if len(symbol["frames"]) != 1:
            raise ValueError("Expected one atlas sprite per station part")
        part = symbol["frames"][0]
        if part["atlas"] != 0 or part["duration"] < 1:
            raise ValueError("Station sprites must fit in one atlas")
        x1, y1, x2, y2 = part["uv"]
        width, height = part["size"]
        if not (0 <= x1 < x2 <= 1 and 0 <= y1 < y2 <= 1 and width > 0 and height > 0):
            raise ValueError("Invalid station sprite extent")
        if abs((x2 - x1) * atlas_width - width / 2) > 0.1 or abs((y2 - y1) * atlas_height - height / 2) > 0.1:
            raise ValueError("Station sprite UVs disagree with its geometry")
    icon = symbols["ui"]["frames"][0]
    icon_pixels = [round(size / 2) for size in icon["size"]]
    if icon["index"] != 0 or max(icon_pixels) != ICON_PIXELS or min(icon_pixels) <= 0:
        raise ValueError("Station build-menu icon must be available as ui frame zero")
    if set(anim["clips"]) != set(CLIPS):
        raise ValueError("Unexpected station clip names")
    element_count = 0
    footprint = None
    for name, clip in anim["clips"].items():
        main_symbol = "ui" if name == "ui" else "body"
        if clip["rate"] != FPS or len(clip["frames"]) != CLIPS[name]:
            raise ValueError(f"Unexpected timing for station clip {name}")
        for frame in clip["frames"]:
            element_count += len(frame["elements"])
            if not 0 < len(frame["elements"]) <= anim["max_visible"]:
                raise ValueError(f"Invalid atlas batches in {name}")
            if any(not all(math.isfinite(value) for value in (*part["matrix"], *part["color"]))
                   or not all(0 <= value <= 1 for value in part["color"])
                   for part in frame["elements"]):
                raise ValueError(f"Invalid sprite transform in {name}")
            if sum(part["symbol"] == symbols[main_symbol]["hash"] for part in frame["elements"]) != 1:
                raise ValueError(f"Station symbol {main_symbol} is missing or duplicated in {name}")
            left, top, right, bottom = bounds(build, frame)
            cx, cy, width, height = frame["bounds"]
            if any(abs(a - b) > 0.001 for a, b in zip(
                (cx - width / 2, cy - height / 2, cx + width / 2, cy + height / 2),
                (left, top, right, bottom),
            )):
                raise ValueError(f"Incorrect compiled culling bounds in {name}")
            if not (-2.21 <= left / 200 < right / 200 <= 2.21
                    and -0.18 <= -bottom / 200 < -top / 200 <= 3.08):
                raise ValueError(f"Compiled station exceeds its visible mounting area in {name}")
            if name == "off":
                footprint = [round(x, 4) for x in (left / 200, -bottom / 200, right / 200, -top / 200)]
    if element_count != anim["element_count"] or sum(CLIPS.values()) != anim["frame_count"]:
        raise ValueError("Incorrect station frame or element totals")
    for name in ("broadcasting", "working_pre", "working_loop", "working_pst"):
        frames = anim["clips"][name]["frames"]
        if len({frame["elements"][0]["color"][3] for frame in frames}) < 2:
            raise ValueError(f"Station detail is static in {name}")
    return {"clips": CLIPS, "fps": FPS, "body_bounds_cells": footprint, "ui_symbol_pixels": icon_pixels,
            "atlas": [atlas_width, atlas_height]}


def receipt(folder: Path) -> dict:
    return {"source_sha256": digest(SOURCE),
            "authoring": {name: digest(ART / name) for name in ("build_station.py", "kanim.py")},
            "runtime": {name: digest(folder / name) for name in ASSET_FILES},
            **validate_assets(folder)}


def verify() -> dict:
    record = receipt(ASSETS)
    if record != json.loads(RECEIPT.read_text(encoding="utf-8")):
        raise ValueError("Station art inputs or compiled runtime files differ from art/assets.json")
    return record


def preview(folder: Path) -> None:
    from PIL import Image

    build = read_build(ASSETS / ASSET_FILES[1])
    anim = read_anim(ASSETS / ASSET_FILES[2])
    atlas = Image.open(ASSETS / ASSET_FILES[0]).convert("RGBA")
    panel = Image.new("RGB", (352 * 3, 288), "#aa978a")
    for i, clip_name in enumerate(("off", "working_loop", "broadcasting")):
        frames = anim["clips"][clip_name]["frames"]
        frame = frames[len(frames) // 2]
        # 64 px/cell, camera locked to identical world bounds for all stations.
        rendered = render_frame(build, frame, atlas, (-550, -700, 550, 200), (352, 288))
        panel.paste(rendered, (i * 352, 0), rendered)
    panel.save(folder / "station-preview.png")


def build() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=("build", "verify"))
    parser.add_argument("--converter", type=Path, default=LEGACY_TOOLS / "kanimal-SE-1.3.31" / (
        "kanimal-cli.exe" if os.name == "nt" else "kanimal-cli"))
    parser.add_argument("--pillow-dir", type=Path, default=LEGACY_TOOLS / "python-packages")
    args = parser.parse_args()
    if args.command == "build":
        work = ART / "build"
        project = work / "scml"
        project.mkdir(parents=True, exist_ok=True)
        parts, body_bounds = extract(project, args.pillow_dir)
        scml = write_scml(project, parts, body_bounds)
        staged = work / "runtime"
        staged.mkdir(exist_ok=True)
        subprocess.run([str(args.converter.resolve()), "kanim", str(scml), "--output", str(staged), "--strict"],
                       cwd=project, check=True)
        normalize(read_build(staged / ASSET_FILES[1]), staged / ASSET_FILES[2])
        record = receipt(staged)
        ASSETS.mkdir(parents=True, exist_ok=True)
        for name in ASSET_FILES:
            (ASSETS / name).write_bytes((staged / name).read_bytes())
        RECEIPT.write_text(json.dumps(record, indent=2) + "\n", encoding="utf-8")
        preview(work)
    result = verify()
    print(f"PASS: original station atlas and {len(result['clips'])} compiled 30 fps clips verified.")


if __name__ == "__main__":
    build()
