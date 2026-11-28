"""Regression checks for no-model import, run with the installed import-runtime Python."""
import io
import json
import runpy
import struct
import tempfile
from pathlib import Path

import numpy as np
from PIL import Image

worker = runpy.run_path(str(Path(__file__).resolve().parents[1] / "wallpaper-picker" / "import_art.py"))
rng = np.random.default_rng(12)
texture = np.zeros((180, 260, 4), np.uint8)
texture[12:168, 15:245, :3] = rng.integers(0, 220, (156, 230, 3))
texture[12:168, 15:245, 3] = 255
source = Image.fromarray(texture)
frame = Image.new("RGB", (960, 540), "white")
frame.paste(source, (360, 200), source)
stream = io.BytesIO()
source.save(stream, format="PNG")
assets = {"scene.json": json.dumps({"objects": [{"image": "models/subject.json"}]}).encode(),
          "materials/subject.tex": stream.getvalue()}
def string(s):
    return struct.pack("<I", len(s)) + s.encode()
with tempfile.TemporaryDirectory() as folder:
    pkg = Path(folder) / "scene.pkg"
    table, body = bytearray(), bytearray()
    for key, value in assets.items():
        table.extend(string(key) + struct.pack("<II", len(body), len(value)))
        body.extend(value)
    pkg.write_bytes(string("PKGV0022") + struct.pack("<I", len(assets)) + table + body)
    mask = worker["layer_mask"](frame, pkg)
    expected = np.zeros((540, 960), bool)
    expected[212:368, 375:605] = True
    assert mask is not None and (mask & expected).sum() / (mask | expected).sum() > .94

flat = frame.resize((1920, 1080))
mask = worker["cutout"](flat)
assert mask is not None and mask[540, 960] and not mask[50, 50]
blank = Image.new("RGB", (640, 360), "gray")
assert worker["cutout"](blank) is None
atlas = np.asarray(worker["reveal_map"](flat, mask))
assert (atlas[:, :, 2] > 100).sum() > 500 and np.unique(atlas[:, :, 1]).size > 80
assert not np.asarray(worker["reveal_map"](blank, None))[:, :, 2].any()
print("Layer alignment, flat-art silhouette, outline phases, and pixel fallback passed.")
