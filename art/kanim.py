"""Small independent Kanim reader and renderer for generated-resource validation.

Field layout checked against kanimal-SE 1.3.31's MIT-licensed format writer.
No third-party animation timelines or artwork are used by this module.
"""
from __future__ import annotations

import struct
from pathlib import Path


class Reader:
    def __init__(self, path: Path, magic: bytes):
        self.data = path.read_bytes()
        self.offset = 0
        if self.take(4) != magic:
            raise ValueError(f"{path}: expected {magic!r}")

    def take(self, size: int) -> bytes:
        value = self.data[self.offset:self.offset + size]
        if len(value) != size:
            raise ValueError("Truncated Kanim record")
        self.offset += size
        return value

    def unpack(self, fmt: str):
        return struct.unpack("<" + fmt, self.take(struct.calcsize("<" + fmt)))

    def integer(self) -> int:
        return self.unpack("i")[0]

    def string(self) -> str:
        size = self.integer()
        if not 0 <= size <= 100000:
            raise ValueError("Invalid Kanim string length")
        return self.take(size).decode("utf-8")

    def table(self) -> dict[int, str]:
        result = {}
        count = self.integer()
        if not 0 <= count <= 100000:
            raise ValueError("Invalid Kanim table size")
        for _ in range(count):
            key = self.integer()
            result[key] = self.string()
        return result

    def complete(self):
        if self.offset != len(self.data):
            raise ValueError(f"Trailing Kanim data: {len(self.data)-self.offset} bytes")


def read_build(path: Path) -> dict:
    r = Reader(path, b"BILD")
    version, symbol_count, frame_count = r.unpack("iii")
    if version not in (9, 10):
        raise ValueError(f"Unsupported build version {version}")
    result = {"version": version, "frame_count": frame_count, "name": r.string(), "symbols": {}}
    for _ in range(symbol_count):
        symbol = {"hash": r.integer()}
        if version > 9:
            symbol["path"] = r.integer()
        symbol["color"], symbol["flags"], count = r.unpack("iii")
        symbol["frames"] = []
        for _ in range(count):
            index, duration, atlas = r.unpack("iii")
            px, py, w, h, x1, y1, x2, y2 = r.unpack("8f")
            symbol["frames"].append({"index": index, "duration": duration, "atlas": atlas,
                "pivot": (px, py), "size": (w, h), "uv": (x1, y1, x2, y2)})
        result["symbols"][symbol["hash"]] = symbol
    names = r.table()
    for key, symbol in result["symbols"].items():
        symbol["name"] = names[key]
    result["names"] = names
    r.complete()
    return result


def read_anim(path: Path) -> dict:
    r = Reader(path, b"ANIM")
    version, elements, frames, count = r.unpack("iiii")
    if version != 5:
        raise ValueError(f"Unsupported animation version {version}")
    result = {"version": version, "element_count": elements, "frame_count": frames, "clips": {}}
    for _ in range(count):
        name = r.string()
        rate_offset = r.offset + 4
        key, rate, frame_count = r.unpack("ifi")
        clip = {"name": name, "hash": key, "rate": rate, "rate_offset": rate_offset, "frames": []}
        for _ in range(frame_count):
            offset = r.offset
            x, y, w, h, element_count = r.unpack("4fi")
            frame = {"bounds": (x, y, w, h), "offset": offset, "elements": []}
            for _ in range(element_count):
                symbol_hash, index, layer, flags = r.unpack("4i")
                a, b, g, red, m1, m2, m3, m4, m5, m6, order = r.unpack("11f")
                frame["elements"].append({"symbol": symbol_hash, "index": index, "layer": layer,
                    "flags": flags, "color": (red, g, b, a), "matrix": (m1,m2,m3,m4,m5,m6), "order": order})
            clip["frames"].append(frame)
        result["clips"][name] = clip
    result["max_visible"] = r.integer()
    result["names"] = r.table()
    r.complete()
    return result


def symbol_frame(build: dict, element: dict) -> dict:
    frames = build["symbols"][element["symbol"]]["frames"]
    for frame in frames:
        if frame["index"] <= element["index"] < frame["index"] + frame["duration"]:
            return frame
    raise ValueError("Animation references a nonexistent symbol frame")


def corners(build: dict, element: dict) -> list[tuple[float, float]]:
    frame = symbol_frame(build, element)
    px, py = frame["pivot"]
    w, h = frame["size"]
    a,b,c,d,tx,ty = element["matrix"]
    return [(a*x+c*y+tx,b*x+d*y+ty) for x,y in
            ((px-w/2,py-h/2),(px+w/2,py-h/2),(px+w/2,py+h/2),(px-w/2,py+h/2))]


def render_frame(build: dict, anim_frame: dict, atlas, viewport: tuple[float,float,float,float], size=(512,512)):
    """Render actual parsed Kanim matrices; output is for review, not gameplay."""
    from PIL import Image
    xmin,ymin,xmax,ymax=viewport
    scale=min(size[0]/(xmax-xmin),size[1]/(ymax-ymin))
    origin_x=(size[0]-(xmax-xmin)*scale)/2-xmin*scale
    origin_y=(size[1]-(ymax-ymin)*scale)/2-ymin*scale
    output=Image.new("RGBA",size,(0,0,0,0))
    # Kanim stores elements front-to-back (higher SCML z index first).
    for element in reversed(anim_frame["elements"]):
        frame=symbol_frame(build,element)
        x1,y1,x2,y2=frame["uv"]
        crop=(round(x1*atlas.width),round(y1*atlas.height),round(x2*atlas.width),round(y2*atlas.height))
        sprite=atlas.crop(crop).convert("RGBA")
        red,green,blue,alpha=element["color"]
        if alpha <= 0: continue
        if alpha < 1:
            sprite.putalpha(sprite.getchannel("A").point(lambda value:round(value*alpha)))
        px,py=frame["pivot"]
        w,h=frame["size"]
        a,b,c,d,tx,ty=element["matrix"]
        # Source pixel -> Kanim coordinate -> preview coordinate.
        aa,bb,cc,dd=2*a*scale,2*b*scale,2*c*scale,2*d*scale
        ox=(a*(px-w/2)+c*(py-h/2)+tx)*scale+origin_x
        oy=(b*(px-w/2)+d*(py-h/2)+ty)*scale+origin_y
        det=aa*dd-bb*cc
        if abs(det)<1e-10: continue
        coeff=(dd/det,-cc/det,(cc*oy-dd*ox)/det,-bb/det,aa/det,(bb*ox-aa*oy)/det)
        transformed=sprite.transform(size,Image.Transform.AFFINE,coeff,resample=Image.Resampling.BICUBIC)
        output.alpha_composite(transformed)
    return output
