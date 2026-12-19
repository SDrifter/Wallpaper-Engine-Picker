"""Regression checks for no-model import, run with the installed import-runtime Python."""
import io
import json
import runpy
import struct
import tempfile
from pathlib import Path

import cv2
import numpy as np
from PIL import Image

worker = runpy.run_path(str(Path(__file__).resolve().parents[1] / "wallpaper-picker" / "import_art.py"))
cv2.setNumThreads(2)


def package(assets):
    def string(s):
        return struct.pack("<I", len(s)) + s.encode()

    table, body = bytearray(), bytearray()
    for key, value in assets.items():
        table.extend(string(key) + struct.pack("<II", len(body), len(value)))
        body.extend(value)
    return string("PKGV0022") + struct.pack("<I", len(assets)) + table + body


def png(texture):
    stream = io.BytesIO()
    Image.fromarray(texture).save(stream, format="PNG")
    return stream.getvalue()


def iou(mask, expected):
    return 0 if mask is None else (mask & expected).sum() / (mask | expected).sum()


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
assets = {"scene.json": json.dumps({"objects": [{"image": "models/subject.json"}]}).encode(),
          "materials/subject.tex": png(texture)}
with tempfile.TemporaryDirectory() as folder:
    pkg = Path(folder) / "scene.pkg"
    pkg.write_bytes(package(assets))
    mask = worker["layer_mask"](frame, pkg)
    expected = np.zeros((540, 960), bool)
    expected[212:368, 375:605] = True
    assert iou(mask, expected) > .94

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
assert iou(narrow, expected) > .75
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
assert not worker["same_subject"](still, figure, Image.new("RGB", still.size, "white"), figure)
print("Attached silhouettes and moving subjects passed.")

# The larger terrain layer occupies two thirds of the image. The intended
# subject has an aliased material, unequal X/Y scale and an interior opening.
rng = np.random.default_rng(42)
texture = np.zeros((300, 470, 4), np.uint8)
texture[:, :, :3] = rng.integers(0, 240, (300, 470, 3), dtype=np.uint8)
alpha = np.zeros(texture.shape[:2], np.uint8)
cv2.fillPoly(alpha, [np.int32([(80, 22), (420, 25), (445, 179), (354, 270), (85, 232), (24, 106)])], 255)
cv2.circle(alpha, (126, 114), 40, 0, -1)
texture[:, :, 3] = alpha
texture[alpha == 0] = 0
terrain = np.zeros((540, 960, 4), np.uint8)
terrain[180:, :, :3] = rng.integers(0, 195, (360, 960, 3), dtype=np.uint8)
terrain[180:, :, 3] = 255
assets = {"scene.json": b'{"objects":[{"image":"models/terrain.json"},{"image":"models/panel.json"}]}',
          "models/panel.json": b'{"material":"materials/paint.json"}',
          "materials/paint.json": b'{"passes":[{"textures":["variant"]}]}',
          "materials/variant.tex": png(texture), "materials/terrain.tex": png(terrain)}
with tempfile.TemporaryDirectory() as folder:
    pkg = Path(folder) / "scene.pkg"
    pkg.write_bytes(package(assets))
    warped = cv2.warpAffine(texture, np.float32([[1.12, .03, 190], [-.01, .85, 100]]), (960, 540))
    frame = Image.new("RGB", (960, 540), "white")
    for layer in (Image.fromarray(terrain), Image.fromarray(warped)):
        frame.paste(layer, (0, 0), layer)
    matched = worker["cutout"](frame, pkg)
    overlap = iou(matched, warped[:, :, 3] > 127)
    assert overlap > .97, overlap
    print(f"Transformed layer against competing terrain passed with {overlap:.2%} mask IoU.")

# Uneven margins, a noisy sky and several stripes crossing behind a flat subject.
# Its round opening should stay transparent while the dark decoration stays inside.
h, w = 720, 1280
y, x = np.ogrid[:h, :w]
scene = np.empty((h, w, 3), np.float32)
scene[:] = [30, 66, 95]
scene += x[:, :, None] / w * [40, 104, 66]
scene[y + x*.035 > 440] = [64, 158, 123]
scene[y + x*.035 > 510] = [39, 89, 81]
scene[y + x*.035 > 530] = [53, 72, 68]
scene += rng.normal(0, 8, (h, w, 1))
expected = np.zeros((h, w), np.uint8)
shape = [(160, 313), (315, 184), (546, 182), (712, 340), (838, 365), (816, 532), (189, 538)]
cv2.fillPoly(expected, [np.int32(shape)], 1)
cv2.circle(expected, (319, 324), 75, 0, -1)
board = np.uint8(np.clip(scene, 0, 255))
board[expected != 0] = (183, 77, 101)
board[447:493, 270:760] = (24, 39, 53)
photo = Image.fromarray(board)
found = worker["cutout"](photo)
overlap = iou(found, expected)
assert overlap > .98, overlap
atlas = np.asarray(worker["reveal_map"](photo, found))
boundary = cv2.morphologyEx(expected, cv2.MORPH_GRADIENT, np.ones((3, 3), np.uint8))
assert (atlas[:, :, 2][boundary != 0] > 0).mean() > .97
assert (atlas[:, :, 1][atlas[:, :, 2] > 0] > 0).all()
assert atlas[324, 319, 0] > atlas[465, 319, 0]
print(f"Flat subject and inner contour passed with {overlap:.3%} mask IoU.")

# Clipped edges, pinholes and scattered specks should not generate fake lines.
clipped = np.zeros((360, 640), np.uint8)
clipped[100:, 210:330] = 1
clipped[150:154, 275:279] = 0
edge = np.asarray(worker["reveal_map"](blank, clipped))[:, :, 2]
assert not edge[-1, 220:320].any() and not edge[144:164, 265:290].any()
assert edge[250, 210] > 100
specks = np.zeros_like(clipped)
specks[::12, ::12] = 1
assert np.array_equal(worker["reveal_map"](blank, specks), worker["reveal_map"](blank, None))
print("Clipped edges, pinhole filtering, and fragment fallback passed.")

# Reuse an ambiguous v3 poster offline and keep the pixel transition on resave.
prepare = worker["prepare"]
with tempfile.TemporaryDirectory() as folder:
    previous_root = prepare.__globals__["ROOT"]
    prepare.__globals__["ROOT"] = Path(folder)
    try:
        project = Path(folder) / "project.json"
        project.write_text('{"type":"video"}', encoding="utf-8")
        try:
            prepare("", project)
        except RuntimeError as error:
            assert "Open Wallpaper Engine" in str(error)
        else:
            raise AssertionError("Attempted an uncached render with the engine closed")
        cache, = (Path(folder) / "imports-v4").iterdir()
        prior = cache / "outline-frame-v3.jpg"
        blank.save(prior)
        result = prepare("", project)
        poster, atlas = Path(result["poster"]), Path(result["atlas"])
        assert poster.name == "outline-frame-v4.jpg" and atlas.name == "outline-v4.png"
        assert prior.exists()
        with Image.open(atlas) as fallback:
            assert not np.asarray(fallback)[:, :, 2].any()
        modified = atlas.stat().st_mtime_ns
        assert prepare("", project) == result and atlas.stat().st_mtime_ns == modified
        prior.unlink()
        atlas.unlink()
        assert prepare("", project) == result and atlas.exists()
    finally:
        prepare.__globals__["ROOT"] = previous_root
print("Offline cache migration, fallback reuse and partial cache recovery passed.")
