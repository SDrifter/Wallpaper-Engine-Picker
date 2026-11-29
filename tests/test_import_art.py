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
# Two DXT5 blocks with opposite alpha, wrapped in the scene's compressed texture format.
blocks = b"".join(bytes([alpha, 255 - alpha]) + bytes(6) + struct.pack("<HHI", 65535, 0, 0)
                  for alpha in (255, 0))
packed = bytes([0xf0, len(blocks) - 15]) + blocks
tex = (b"TEXV0005\0TEXI0001\0" + struct.pack("<7I", 4, 2, 8, 4, 8, 4, 0) +
       b"TEXB0003\0" + struct.pack("<3I", 1, 0xffffffff, 1) +
       struct.pack("<5I", 8, 4, 1, len(blocks), len(packed)) + packed)
alpha = np.asarray(worker["layer_texture"](tex))[:, :, 3]
assert (alpha[:, :4] == 255).all() and (alpha[:, 4:] == 0).all()
assert worker["lz4_pixels"](b"\x11A\x01\x00", 6) == b"AAAAAA"
for invalid in (b"\x00\x00\x00", b"\xf0\xff"):
    try:
        worker["lz4_pixels"](invalid, 4)
    except ValueError:
        continue
    raise AssertionError("Malformed texture block was accepted")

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
# A narrow object enters a busy background. It occupies less than 2.5% of the frame.
thin = np.full((360, 640, 3), 10, np.uint8)
waves = rng.integers(5, 65, (160, 640), dtype=np.uint8)
thin[200:, :, 0] = waves
thin[200:, :, 2] = waves
thin[32:264, 414:422] = (100, 85, 155)
thin[38:258, 415:420] = (48, 30, 78)
photo = Image.fromarray(thin)
narrow = worker["cutout"](photo)
expected = np.zeros(thin.shape[:2], bool)
expected[32:264, 414:422] = True
assert narrow is not None and (expected & narrow).sum() / (expected | narrow).sum() > .75
outline = np.asarray(worker["reveal_map"](photo, narrow))
assert np.unique(outline[:, :, 1]).size > 60 and outline[:, :, 2].max() == 255
print("Off-center narrow subject retained a progressive outline on textured artwork.")
# Equally prominent objects should not win a subject outline by iteration order.
ambiguous = np.full((360, 640, 3), 28, np.uint8)
ambiguous[80:270,70:170] = (190,70,85)
ambiguous[80:270,470:570] = (190,70,85)
assert worker["cutout"](Image.fromarray(ambiguous)) is None
print("Equal competing subjects select the pixel transition.")
# A blank opening frame must not erase a subject that persists in the recording.
import cv2
with tempfile.TemporaryDirectory() as folder:
    movie = Path(folder) / "sample.avi"
    writer = cv2.VideoWriter(str(movie), cv2.VideoWriter_fourcc(*"MJPG"), 12, photo.size)
    assert writer.isOpened()
    for _ in range(12):
        writer.write(cv2.cvtColor(np.asarray(photo), cv2.COLOR_RGB2BGR))
    writer.release()
    sample, tracked = worker["scan_clip"](blank, None, movie)
    assert tracked is not None and tracked[110, 417] and sample.size == photo.size
print("Repeated subject recovered after a blank opening frame.")

# A backlit figure merges into dark ground at its feet.
background = np.full((360, 640, 3), 180, np.uint8)
background[235:] = 12
figure = np.zeros(background.shape[:2], np.uint8)
cv2.circle(figure, (218, 137), 14, 1, -1)
cv2.ellipse(figure, (218, 195), (26, 48), 0, 0, 360, 1, -1)
cv2.line(figure, (177, 96), (209, 181), 1, 5)
background[figure != 0] = 12
for scene in (background, 255 - background):
    found = worker["silhouette_mask"](scene)
    assert found is not None and found[137, 218] and found[108, 182] and not found[275, 218]

still = Image.fromarray(background)
shifted = np.roll(figure, 90, axis=1)
moved = Image.fromarray(np.roll(background, 90, axis=1))
assert worker["same_subject"](still, figure, moved, shifted)
assert not worker["same_subject"](still, figure, Image.new("RGB", still.size, "white"), shifted)
print("Attached silhouettes and moving subjects passed.")
