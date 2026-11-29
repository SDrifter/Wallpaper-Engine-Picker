"""Prepare a full-frame poster and matching subject reveal once per imported wallpaper."""
import ctypes
import hashlib
import json
import struct
import subprocess
import tempfile
import sys
import time
import uuid
from pathlib import Path

import cv2
import numpy as np
import win32gui
import win32ui
from PIL import Image, ImageOps

ROOT = Path(__file__).resolve().parent
SIZE = (1920, 1080)


def render(engine, project, clip=None):
    title = "Wallpaper Engine Picker preview " + uuid.uuid4().hex
    user32 = ctypes.windll.user32
    user32.SetProcessDPIAware()

    def control(*args):
        subprocess.run([engine, "-control", *args], check=True, timeout=12,
                       creationflags=subprocess.CREATE_NO_WINDOW)

    try:
        control("openWallpaper", "-file", project, "-playInWindow", title,
                "-width", "1920", "-height", "1080", "-borderless", "-x",
                str(user32.GetSystemMetrics(76) + user32.GetSystemMetrics(78) + 16), "-y", "0")
        for _ in range(80):
            hwnd = win32gui.FindWindow("WPEOverlappedWallpaper", title)
            if hwnd:
                break
            time.sleep(.1)
        else:
            raise RuntimeError("Wallpaper Engine did not open the preview.")
        time.sleep(2)
        _, _, width, height = win32gui.GetClientRect(hwnd)
        dc = win32gui.GetDC(hwnd)
        source = win32ui.CreateDCFromHandle(dc)
        target = source.CreateCompatibleDC()
        bitmap = win32ui.CreateBitmap()
        try:
            bitmap.CreateCompatibleBitmap(source, width, height)
            target.SelectObject(bitmap)

            def grab():
                if not user32.PrintWindow(hwnd, target.GetSafeHdc(), 3):
                    raise RuntimeError("Wallpaper Engine could not capture its preview window.")
                return bitmap.GetBitmapBits(True)

            for _ in range(5):
                raw = grab()
                image = Image.frombytes("RGB", (width, height), raw, "raw", "BGRX")
                if any(high - low > 4 for low, high in image.getextrema()):
                    if clip:
                        record_clip(grab, raw, width, height, clip)
                    return ImageOps.fit(image, SIZE, method=Image.Resampling.LANCZOS)
                time.sleep(.5)
        finally:
            target.DeleteDC()
            win32gui.DeleteObject(bitmap.GetHandle())
            del source
            win32gui.ReleaseDC(hwnd, dc)
        raise RuntimeError("Wallpaper Engine returned an empty frame.")
    finally:
        control("closeWallpaper", "-location", title)


def record_clip(grab, first, width, height, destination):
    from imageio_ffmpeg import get_ffmpeg_exe

    fps = 30
    frames = fps * 4
    command = [get_ffmpeg_exe(), "-nostdin", "-loglevel", "error", "-y", "-f", "rawvideo",
               "-pixel_format", "bgra", "-video_size", f"{width}x{height}", "-framerate", str(fps),
               "-i", "pipe:0", "-an", "-vf", "scale=1920:1080:force_original_aspect_ratio=increase:flags=lanczos,crop=1920:1080,setsar=1",
               "-c:v", "libx264", "-threads", "3", "-preset", "veryfast", "-crf", "16",
               "-pix_fmt", "yuv420p", "-movflags", "+faststart", str(destination)]
    with subprocess.Popen(command, stdin=subprocess.PIPE, creationflags=subprocess.CREATE_NO_WINDOW) as encoder:
        try:
            start = time.monotonic()
            frame = first
            written = 0
            while written < frames:
                # Hold a late frame briefly, then sample again even on a slower encoder.
                copies = min(frames - written, max(1, min(3, round((time.monotonic() - start) * fps) - written)))
                for _ in range(copies):
                    encoder.stdin.write(frame)
                written += copies
                if written < frames:
                    time.sleep(max(0, start + written / fps - time.monotonic()))
                    frame = grab()
            encoder.stdin.close()
            if encoder.wait(timeout=12):
                raise RuntimeError("Could not encode the wallpaper preview.")
        finally:
            if encoder.poll() is None:
                encoder.kill()


def lz4_pixels(data, expected):
    # TEX stores independent LZ4 blocks without a frame header.
    out = bytearray()
    index = 0

    def length(value):
        nonlocal index
        if value == 15:
            while index < len(data):
                extra = data[index]
                index += 1
                value += extra
                if extra != 255:
                    break
            else:
                raise ValueError("Incomplete texture length")
        return value

    while index < len(data):
        token = data[index]
        index += 1
        literals = length(token >> 4)
        if index + literals > len(data) or len(out) + literals > expected:
            raise ValueError("Invalid texture literal")
        out.extend(data[index:index + literals])
        index += literals
        if index == len(data):
            break
        if index + 2 > len(data):
            raise ValueError("Incomplete texture offset")
        offset = int.from_bytes(data[index:index + 2], "little")
        index += 2
        count = length(token & 15) + 4
        if not 0 < offset <= len(out) or len(out) + count > expected:
            raise ValueError("Invalid texture match")
        start = len(out) - offset
        chunk = out[start:start + min(count, offset)]
        out.extend((chunk * ((count + len(chunk) - 1) // len(chunk)))[:count])
    if len(out) != expected:
        raise ValueError("Incomplete texture block")
    return bytes(out)


def layer_texture(data):
    import io
    png = data.find(b"\x89PNG\r\n\x1a\n", 0, 160)
    if png >= 0:
        return Image.open(io.BytesIO(data[png:]))
    if len(data) < 87 or data[46:55] != b"TEXB0003\0":
        return None
    fmt, _, full_w, full_h, art_w, art_h = struct.unpack_from("<6I", data, 18)
    frames, encoding, levels = struct.unpack_from("<3I", data, 55)
    if fmt != 4 or frames != 1 or encoding != 0xffffffff or not 1 <= levels <= 18:
        return None
    pos = 67
    for level in range(levels):
        w, h, compressed, unpacked, size = struct.unpack_from("<5I", data, pos)
        pos += 20
        if not (0 < w <= 32768 and 0 < h <= 32768 and pos + size <= len(data)):
            return None
        if max(w, h) <= 1024 or level == levels - 1:
            expected = ((w + 3) // 4) * ((h + 3) // 4) * 16
            if expected > 4_194_304 or not (0 < art_w <= full_w and 0 < art_h <= full_h):
                return None
            raw = data[pos:pos + size]
            if compressed == 1 and unpacked == expected:
                raw = lz4_pixels(raw, expected)
            elif compressed or len(raw) != expected:
                return None
            texture = Image.frombytes("RGBA", (w, h), raw, "bcn", (3, "DXT5"))
            return texture.crop((0, 0, max(1, round(w * art_w / full_w)), max(1, round(h * art_h / full_h))))
        pos += size
    return None


def layer_mask(image, package):
    """Align a transparent scene texture to the actual render using ORB corner matches."""
    if not package or not package.is_file():
        return None
    with package.open("rb") as source:
        def number():
            return struct.unpack("<I", source.read(4))[0]

        def name():
            size = number()
            if not 0 < size < 2048:
                raise ValueError("Unsupported package index")
            return source.read(size).decode()

        if not name().startswith("PKGV"):
            return None
        count = number()
        if count > 30000:
            return None
        entries = {name(): (number(), number()) for _ in range(count)}
        base = source.tell()

        def read(key, limit):
            offset, size = entries.get(key, (0, 0))
            if not 0 < size <= limit:
                return b""
            source.seek(base + offset)
            return source.read(size)

        scene = json.loads(read("scene.json", 5_000_000))
        if not isinstance(scene, dict) or not isinstance(scene.get("objects"), list):
            return None
        detector = cv2.ORB_create(nfeatures=2500)
        frame = cv2.cvtColor(np.asarray(image.resize((960, 540))), cv2.COLOR_RGB2GRAY)
        dst, descriptors = detector.detectAndCompute(frame, None)
        if descriptors is None:
            return None
        best, best_score = None, 0
        seen = set()
        for obj in reversed(scene.get("objects", [])):
            if not isinstance(obj, dict):
                continue
            model = obj.get("image")
            if not isinstance(model, str) or obj.get("visible") is False or model in seen:
                continue
            seen.add(model)
            if len(seen) > 32:
                break
            # Both embedded PNG and BC3 textures can retain the original silhouette.
            key = "materials/" + Path(model).stem + ".tex"
            if key not in entries:
                continue
            offset, length = entries[key]
            source.seek(base + offset)
            header = source.read(min(160, length))
            if b"\x89PNG\r\n\x1a\n" not in header and not (len(header) >= 87 and header[18] == 4):
                continue
            try:
                texture = layer_texture(read(key, 32_000_000))
            except (ValueError, OSError, struct.error, Image.DecompressionBombError):
                continue
            if texture is None:
                continue
            with texture:
                if texture.mode != "RGBA" or texture.width * texture.height > 20_000_000:
                    continue
                texture.thumbnail((960, 540), Image.Resampling.LANCZOS)
                alpha = np.uint8(np.asarray(texture.getchannel("A")) > 128)
                if not .03 < alpha.mean() < .97:
                    continue
                gray = np.asarray(texture.convert("L"))
            points, desc = detector.detectAndCompute(gray, alpha * 255)
            if desc is None or len(desc) < 10:
                continue
            pairs = cv2.BFMatcher(cv2.NORM_HAMMING).knnMatch(desc, descriptors, k=2)
            good = [pair[0] for pair in pairs if len(pair) == 2 and pair[0].distance < .75 * pair[1].distance]
            if len(good) < 10:
                continue
            src = np.float32([points[m.queryIdx].pt for m in good])
            tgt = np.float32([dst[m.trainIdx].pt for m in good])
            transform, keep = cv2.estimateAffinePartial2D(src, tgt, ransacReprojThreshold=2.5)
            if transform is None or keep.sum() < max(9, len(good) * .35):
                continue
            mask = cv2.warpAffine(alpha, transform, (960, 540), flags=cv2.INTER_NEAREST)
            area = mask.mean()
            score = area * min(1, keep.sum() / 40)
            if .001 < area < .75 and score > best_score:
                best, best_score = mask, score
        return best


def reflection_bottom(rgb, bounds):
    """Locate a weaker reflected copy of a wide foreground object on a horizontal surface."""
    x, y, w, h = bounds
    if w < 1.35 * h or h < 30:
        return None
    gray = cv2.cvtColor(rgb[y:y+h, x:x+w], cv2.COLOR_RGB2GRAY).astype(np.float32)
    detail = cv2.GaussianBlur(gray, (0, 0), 2) - cv2.GaussianBlur(gray, (0, 0), 9)
    best_score, seam = .70, None
    for row in range(int(h * .38), int(h * .74)):
        extent = min(row, h - row)
        gap = max(1, int(extent * .12))
        top = detail[row-extent:row-gap]
        lower = detail[row+gap:row+extent]
        if lower.std() >= top.std() * .92:
            continue
        a, b = top.mean(axis=0), lower.mean(axis=0)
        a -= a.mean()
        b -= b.mean()
        score = np.dot(a, b) / max(1., np.linalg.norm(a) * np.linalg.norm(b))
        if score > best_score:
            best_score, seam = score, y + row
    return None if seam is None else seam + max(2, round(h * .055))


def contrast_mask(rgb):
    """Look for a dominant region that differs from both its neighborhood and the background."""
    h, w = rgb.shape[:2]
    lab = cv2.cvtColor(rgb, cv2.COLOR_RGB2LAB).astype(np.float32)
    color = cv2.GaussianBlur(lab, (0, 0), 4)
    weights = np.float32([1, 1.6, 1.6])
    rows = np.linalg.norm((color - np.median(color, axis=1)[:, None]) * weights, axis=2)
    surround = np.linalg.norm((color - cv2.GaussianBlur(color, (0, 0), 22)) * weights, axis=2)
    y, x = np.ogrid[:h, :w]
    saliency = cv2.GaussianBlur(rows * surround, (0, 0), 4)
    saliency *= np.exp(-1.7 * ((x / w - .5) ** 2 + (y / h - .5) ** 2))
    seed = np.uint8(saliency > max(100, np.percentile(saliency, 95)))
    seed = cv2.morphologyEx(seed, cv2.MORPH_CLOSE, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (21, 13)))
    contours, _ = cv2.findContours(seed, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    ranked = []
    for contour in contours:
        x, y, width, height = cv2.boundingRect(contour)
        if cv2.contourArea(contour) < .007 * h * w or max(width/w, height/h) < .13:
            continue
        if x == 0 or y == 0 or x + width == w or y + height == h:
            continue
        score = float(saliency[y:y+height, x:x+width].sum())
        ranked.append((score, (x, y, width, height)))
    ranked.sort(reverse=True)
    if not ranked or (len(ranked) > 1 and ranked[1][0] > .60 * ranked[0][0]):
        return None
    x, y, width, height = ranked[0][1]
    left, top = max(1, x-10), max(1, y-12)
    right, bottom = min(w-1, x+width+10), min(h-1, y+height+12)
    labels = np.zeros((h, w), np.uint8)
    cv2.grabCut(rgb, labels, (left, top, right-left, bottom-top), np.zeros((1,65)), np.zeros((1,65)), 4, cv2.GC_INIT_WITH_RECT)
    regions, _ = cv2.findContours(labels % 2, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    if not regions:
        return None
    contour = max(regions, key=cv2.contourArea)
    if cv2.contourArea(contour) < .14 * width * height:
        return None
    floor = reflection_bottom(rgb, cv2.boundingRect(contour))
    if floor is not None and floor > top:
        cv2.grabCut(rgb, labels, (left, top, right-left, floor-top), np.zeros((1,65)), np.zeros((1,65)), 3, cv2.GC_INIT_WITH_RECT)
        regions, _ = cv2.findContours(labels % 2, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
        if regions:
            contour = max(regions, key=cv2.contourArea)
    mask = np.zeros_like(labels)
    cv2.drawContours(mask, [contour], 0, 1, -1)
    edges = cv2.Canny(rgb, 35, 80) > 0
    ring = (cv2.dilate(mask, np.ones((35, 35), np.uint8)) - mask) > 0
    if ring.any() and edges[ring].mean() > .15 and edges[mask > 0].mean() < edges[ring].mean() * 1.30:
        return None
    return mask


def focal_mask(rgb):
    """Find coherent boundaries that stand out from the texture on the same rows."""
    lab = cv2.cvtColor(rgb, cv2.COLOR_RGB2LAB)
    edges = np.maximum.reduce([cv2.Canny(channel, 16, 48) for channel in cv2.split(lab)])
    strength = cv2.GaussianBlur(edges.astype(np.float32) / 255, (0, 0), 4)
    baseline = np.percentile(strength, 75, axis=1)[:, None]
    standout = np.uint8(strength > baseline + .085)
    contours, _ = cv2.findContours(standout, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    height, width = standout.shape
    candidates = []
    for contour in sorted(contours, key=cv2.contourArea, reverse=True)[:8]:
        x, y, w, h = cv2.boundingRect(contour)
        if max(w / width, h / height) < .16 or w * h > .76 * width * height:
            continue
        # Extend beyond the distinctive part when a subject crosses a textured background.
        pad_x, pad_y = max(10, int(w * .38)), max(10, int(h * .55))
        left, top = max(1, x - pad_x), max(1, y - pad_y)
        right, bottom = min(width - 1, x + w + pad_x), min(height - 1, y + h + pad_y)
        labels = np.zeros((height, width), np.uint8)
        labels[top:bottom, left:right] = cv2.GC_PR_BGD
        cv2.drawContours(labels, [contour], 0, cv2.GC_PR_FGD, -1)
        cv2.grabCut(rgb, labels, None, np.zeros((1, 65)), np.zeros((1, 65)), 3, cv2.GC_INIT_WITH_MASK)
        regions, _ = cv2.findContours(labels % 2, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
        for region in regions:
            area = cv2.contourArea(region)
            if not .001 < area / labels.size < .80:
                continue
            mask = np.zeros_like(labels)
            cv2.drawContours(mask, [region], 0, 1, -1)
            score = np.sum(mask * np.maximum(0, strength - baseline)) / np.sqrt(area)
            # Small patches in an equally detailed scene are usually clothing, text or foliage.
            around = cv2.dilate(mask, np.ones((33, 33), np.uint8)) - mask
            nearby = np.mean(strength[around > 0]) if around.any() else 0
            rx, ry, rw, rh = cv2.boundingRect(region)
            slender = max(rw, rh) > 5 * min(rw, rh)
            if area / labels.size < .035 and not slender and nearby > .06:
                continue
            if rw > width * .93 or rh > height * .96 or score < .65:
                continue
            candidates.append((score, mask))
    if not candidates:
        return None
    candidates.sort(key=lambda pair: pair[0], reverse=True)
    score, best = candidates[0]
    for other_score, other in candidates[1:]:
        if other_score < .82 * score:
            break
        if np.count_nonzero(best & other) < .25 * min(best.sum(), other.sum()):
            return None
    return best


def smooth_mask(mask, size):
    # Interpolate coverage before tracing at the poster resolution to avoid staircase edges.
    coverage = cv2.GaussianBlur(mask.astype(np.float32), (3, 3), .65)
    return np.uint8(cv2.resize(coverage, size, interpolation=cv2.INTER_CUBIC) >= .5)


def silhouette_mask(rgb):
    """Find a bounded dark or light silhouette against a textured background."""
    height, width = rgb.shape[:2]
    light = cv2.GaussianBlur(cv2.cvtColor(rgb, cv2.COLOR_RGB2LAB)[:, :, 0], (3, 3), 0)
    span = np.ones((1, max(3, width // 7 | 1)), np.uint8)
    candidates = []
    for polarity in (cv2.MORPH_BLACKHAT, cv2.MORPH_TOPHAT):
        contrast = cv2.morphologyEx(light, polarity, span)
        seeds = np.uint8(contrast > max(28, np.percentile(contrast, 87)))
        seeds = cv2.morphologyEx(seeds, cv2.MORPH_CLOSE, np.ones((5, 5), np.uint8))
        contours, _ = cv2.findContours(seeds, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
        for contour in contours:
            x, y, w, h = cv2.boundingRect(contour)
            if not (.19 * height < h < .8 * height and .035 * width < w < .42 * width):
                continue
            if min(x, y, width-x-w, height-y-h) < 5:
                continue
            area = cv2.contourArea(contour)
            if area < .20 * w * h:
                continue
            mask = np.zeros_like(seeds)
            cv2.drawContours(mask, [contour], 0, 1, -1)
            # A silhouette has a consistent interior tone; bright gaps in foliage often do not.
            low, tone, high = np.percentile(light[mask != 0], (25, 50, 75))
            if high - low > 32 or (tone > 65 if polarity == cv2.MORPH_BLACKHAT else tone < 190):
                continue
            score = np.sqrt(area / seeds.size) * np.percentile(contrast[mask != 0], 75)
            candidates.append((score, mask))
    candidates.sort(key=lambda candidate: -candidate[0])
    if not candidates or candidates[0][0] < 8:
        return None
    if len(candidates) > 1 and candidates[1][0] > .60 * candidates[0][0]:
        return None
    return candidates[0][1]


def cutout(image, package=None):
    cv2.setRNGSeed(793)
    try:
        mask = layer_mask(image, package)
    except (OSError, ValueError, KeyError, TypeError, struct.error, Image.DecompressionBombError, cv2.error):
        mask = None
    if mask is not None:
        return smooth_mask(mask, image.size)

    rgb = np.asarray(image.resize((640, 360)))
    # A pillarboxed group's black bars are not its background colors.
    col = np.percentile(rgb.max(axis=2), 95, axis=0)
    active = np.flatnonzero(col > 12)
    left, right = 0, rgb.shape[1]
    if len(active) and active[0] > 8 and active[-1] < right - 9 and len(active) > right * .45:
        left, right = int(active[0]), int(active[-1]) + 1
    crop = np.ascontiguousarray(rgb[:, left:right])
    mask = margin_mask(crop)
    if mask is None:
        mask = focal_mask(crop)
        color = contrast_mask(crop)
        if mask is None:
            mask = color
        elif color is not None and np.count_nonzero(mask & color) > .8 * color.sum() and color.sum() < .85 * mask.sum():
            # Prefer the nested contour if it ends where the larger one becomes a reflection.
            floor = reflection_bottom(crop, cv2.boundingRect(mask))
            _, y, _, h = cv2.boundingRect(color)
            if floor is not None and abs(y + h - floor) < .12 * h:
                mask = color
        elif color is not None and np.count_nonzero(mask & color) < .15 * min(mask.sum(), color.sum()):
            # Prefer an isolated, central color subject over unrelated peripheral texture.
            cy, cx = np.array(crop.shape[:2]) / 2
            def eccentricity(region):
                y, x = np.nonzero(region)
                return np.hypot((x.mean() - cx) / cx, (y.mean() - cy) / cy)
            if eccentricity(color) + .30 < eccentricity(mask):
                mask = color
    if mask is None:
        mask = silhouette_mask(crop)
        if mask is None:
            return None
    full = np.zeros(rgb.shape[:2], np.uint8)
    full[:, left:right] = mask
    return smooth_mask(full, image.size)


def margin_mask(rgb):
    # For flattened artwork, estimate background color from its margins.
    lab = cv2.cvtColor(rgb, cv2.COLOR_RGB2LAB).astype(np.float32)
    margins = np.concatenate((lab[:, :16], lab[:, -16:]), axis=1)
    backdrop = np.median(margins, axis=1)[:, None]
    distance = np.linalg.norm(lab - backdrop, axis=2)
    noise = np.percentile(np.linalg.norm(margins - backdrop, axis=2), 80)
    seed = np.uint8(distance > max(28, 2 * noise))
    seed = cv2.morphologyEx(seed, cv2.MORPH_CLOSE, np.ones((7, 7), np.uint8))
    contours, _ = cv2.findContours(seed, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    if not contours:
        return None
    contours = sorted(contours, key=cv2.contourArea, reverse=True)
    contour = contours[0]
    if len(contours) > 1 and cv2.contourArea(contours[1]) >= .82 * cv2.contourArea(contour):
        return None
    area = cv2.contourArea(contour) / seed.size
    x, y, w, h = cv2.boundingRect(contour)
    if not .025 < area < .72 or (w > seed.shape[1] * .95 or h > seed.shape[0] * .95) or cv2.contourArea(contour) < .40 * w * h:
        return None
    mask = np.zeros_like(seed)
    cv2.drawContours(mask, [contour], 0, 1, -1)
    labels = np.where(mask, cv2.GC_PR_FGD, cv2.GC_BGD).astype(np.uint8)
    labels[(cv2.dilate(mask, np.ones((13, 13), np.uint8)) != 0) & (mask == 0)] = cv2.GC_PR_BGD
    cv2.grabCut(rgb, labels, None, np.zeros((1, 65)), np.zeros((1, 65)), 3, cv2.GC_INIT_WITH_MASK)
    refined = labels % 2
    if not .025 < refined.mean() < .80:
        return None
    return refined


def reveal_map(image,mask):
    w,h=image.size
    rng=np.random.default_rng(793)
    def noise(nx,ny):
        field=rng.random((ny,nx),dtype=np.float32)
        return cv2.resize(field,(w,h),interpolation=cv2.INTER_CUBIC)-.5
    phase=np.zeros((h,w),np.uint8)
    edge=phase.copy()
    if mask is None or not .001<mask.mean()<.86:
        seeds=np.ones((h,w),np.uint8)
        seeds[rng.integers(0,h,90),rng.integers(0,w,90)]=0
        field=cv2.distanceTransform(seeds,cv2.DIST_L2,5)+37*noise(26,15)+13*noise(93,52)
        # Quantize the growth front into little blocks, leaving the actual art sharp.
        field=cv2.resize(cv2.resize(field,(w//5,h//5)),(w,h),interpolation=cv2.INTER_NEAREST)
        reveal=.015+.965*cv2.normalize(field,None,0,1,cv2.NORM_MINMAX)
    else:
        contours,_=cv2.findContours(mask,cv2.RETR_EXTERNAL,cv2.CHAIN_APPROX_NONE)
        mask=np.zeros_like(mask)
        for contour in contours:
            if cv2.contourArea(contour)<w*h*.001: continue
            cv2.drawContours(mask,[contour],0,1,-1)
            pts=contour[:,0,:]
            pts=np.roll(pts,-int(np.argmin(pts[:,1])),axis=0)
            for index in range(128):
                segment=pts[index*len(pts)//128:(index+1)*len(pts)//128+1]
                if len(segment)>1: cv2.polylines(phase,[segment],False,1+2*index,3)
            cv2.drawContours(edge,[contour],0,255,2,cv2.LINE_AA)
        inside=cv2.distanceTransform(mask,cv2.DIST_L2,5)
        outside=cv2.distanceTransform(1-mask,cv2.DIST_L2,5)
        irregular=.085*noise(18,10)+.026*noise(74,42)
        reveal=np.where(mask,.27+.19*inside/max(1,inside.max())+irregular*.22,
                        .47+.49*outside/max(1,outside.max())+irregular)
    return Image.fromarray(np.dstack((np.uint8(np.clip(reveal,0,1)*255),phase,edge)))


def same_subject(previous, outline, frame, mask):
    overlap = np.count_nonzero(outline & mask)
    if overlap > .52 * np.count_nonzero(outline | mask):
        return True
    # A panning wallpaper can move an intact subject out of its previous footprint.
    x, y, w, h = cv2.boundingRect(outline)
    u, v, a, b = cv2.boundingRect(mask)
    if (not .8 < a/w < 1.25 or not .8 < b/h < 1.25 or
            abs(x-u) > frame.width * .25 or abs(y-v) > frame.height * .25):
        return False
    size = (64, 64)
    left = cv2.resize(outline[y:y+h, x:x+w], size, interpolation=cv2.INTER_NEAREST)
    right = cv2.resize(mask[v:v+b, u:u+a], size, interpolation=cv2.INTER_NEAREST)
    common = (left & right) != 0
    if common.sum() <= .80 * np.count_nonzero(left | right):
        return False
    first = np.asarray(previous.crop((x,y,x+w,y+h)).resize(size), dtype=np.int16)
    second = np.asarray(frame.crop((u,v,u+a,v+b)).resize(size), dtype=np.int16)
    return np.abs(first[common] - second[common]).mean() < 16


def scan_clip(image, package, clip):
    first = cutout(image, package)
    if clip is None:
        return image, first
    candidates = []
    if first is not None:
        candidates.append((image, first))
    video = cv2.VideoCapture(str(clip))
    try:
        total = video.get(cv2.CAP_PROP_FRAME_COUNT)
        sampled = False
        for fraction in (.23, .56, .82):
            video.set(cv2.CAP_PROP_POS_FRAMES, int(total * fraction))
            ok, bgr = video.read()
            if not ok:
                continue
            sampled = True
            frame = ImageOps.fit(Image.fromarray(cv2.cvtColor(bgr, cv2.COLOR_BGR2RGB)), image.size)
            mask = cutout(frame, package)
            if mask is None:
                continue
            for previous, outline in candidates:
                if same_subject(previous, outline, frame, mask):
                    return previous, outline
            candidates.append((frame, mask))
        return image, None if sampled else first
    finally:
        video.release()


def prepare(engine, project):
    project = Path(project).resolve(strict=True)
    if project.name.lower() != "project.json":
        raise ValueError("Select a Wallpaper Engine project.")
    meta = json.loads(project.read_text("utf-8-sig"))

    def asset(name):
        path = (project.parent / name).resolve()
        return path if path.is_relative_to(project.parent) and path.is_file() else None

    preview = asset(meta.get("preview") or "")
    inputs = [project, preview, asset(meta.get("file") or ""), asset("scene.pkg")]
    stamp = [(str(p).casefold(), p.stat().st_mtime_ns) for p in inputs if p]
    key = hashlib.sha256(json.dumps(stamp).encode()).hexdigest()[:32]
    cache = ROOT / "imports-v4" / key
    cache.mkdir(parents=True, exist_ok=True)
    kind = str(meta.get("type", "")).lower()
    poster, atlas = cache / "outline-frame-v3.jpg", cache / "outline-v3.png"
    clip = cache / "hover.mp4" if kind in {"scene", "web"} else None
    if not (poster.exists() and atlas.exists() and (clip is None or clip.exists())):
        with tempfile.TemporaryDirectory(dir=cache) as temp:
            pending = Path(temp)
            prior = next((cache / name for name in ("outline-frame.jpg", "scan-frame.jpg", "frame.jpg")
                          if (cache / name).exists()), None)
            if prior and (clip is None or clip.exists()):
                with Image.open(prior) as source:
                    image = source.convert("RGB")
            elif kind in {"scene", "web", "video"}:
                image = render(engine, project, pending / clip.name if clip else None)
            elif preview:
                with Image.open(preview) as source:
                    image = ImageOps.pad(source.convert("RGB"), SIZE, method=Image.Resampling.LANCZOS)
            else:
                raise ValueError("This wallpaper has no supported preview.")
            cv2.setNumThreads(2)
            sample = (pending / clip.name if (pending / clip.name).exists() else clip) if clip else None
            if kind == "video":
                sample = asset(meta.get("file") or "")
            image, mask = scan_clip(image, asset("scene.pkg") if kind == "scene" else None, sample)
            image.save(pending / poster.name, quality=97, subsampling=0)
            reveal_map(image, mask).save(pending / atlas.name)
            for output in (poster, atlas, clip):
                if output and (pending / output.name).exists():
                    (pending / output.name).replace(output)
    motion = clip or (asset(meta.get("file") or "") if kind == "video" else None)
    return dict(poster=str(poster), atlas=str(atlas), motion=str(motion) if motion else None)


if __name__ == "__main__":
    try:
        print(json.dumps(prepare(*sys.argv[1:]), ensure_ascii=True))
    except Exception as error:
        sys.exit(str(error))
