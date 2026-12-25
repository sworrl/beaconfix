#!/usr/bin/env python3
# SPDX-License-Identifier: Apache-2.0
"""
Synthesizes original Doom-style pixel-art HUD textures, icons, marine mugshot
frames, skull selector cursor, and retro FM/chiptune metal BGM + SFX for the
BeaconFix Android app. Zero external dependencies (pure Python stdlib).
"""
import math
import os
import random
import struct
import wave
import zlib

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DRAWABLE_DIR = os.path.join(ROOT, "android", "app", "src", "main", "res", "drawable-nodpi")
RAW_DIR = os.path.join(ROOT, "android", "app", "src", "main", "res", "raw")


def save_png(path, width, height, pixels):
    """pixels: list of (r, g, b, a) length width*height."""
    os.makedirs(os.path.dirname(path), exist_ok=True)
    raw = bytearray()
    for y in range(height):
        raw.append(0)
        row = pixels[y * width : (y + 1) * width]
        for r, g, b, a in row:
            raw.extend((max(0, min(255, int(r))), max(0, min(255, int(g))),
                        max(0, min(255, int(b))), max(0, min(255, int(a)))))

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def make_canvas(w, h, color=(0, 0, 0, 0)):
    return [color] * (w * h)


def px(buf, w, h, x, y, c):
    if 0 <= x < w and 0 <= y < h:
        buf[y * w + x] = c


def rect(buf, w, h, x0, y0, x1, y1, c):
    for y in range(y0, y1):
        for x in range(x0, x1):
            px(buf, w, h, x, y, c)


def circle(buf, w, h, cx, cy, r, c):
    r2 = r * r
    for y in range(int(cy - r), int(cy + r) + 1):
        for x in range(int(cx - r), int(cx + r) + 1):
            if (x - cx) ** 2 + (y - cy) ** 2 <= r2:
                px(buf, w, h, x, y, c)


def upscale(buf, w, h, factor):
    ow, oh = w * factor, h * factor
    out = [(0, 0, 0, 0)] * (ow * oh)
    for y in range(h):
        for x in range(w):
            c = buf[y * w + x]
            for dy in range(factor):
                row = (y * factor + dy) * ow
                for dx in range(factor):
                    out[row + x * factor + dx] = c
    return out, ow, oh


def gen_marble_bg():
    rng = random.Random(666)
    w, h = 128, 128
    buf = make_canvas(w, h, (20, 22, 19, 255))
    # Dark pitted green-slate marble blocks with beveled mortar and rivets
    bw, bh = 64, 64
    for y in range(h):
        for x in range(w):
            bx, by = x % bw, y % bh
            n = (rng.random() - 0.5) * 14
            vein = math.sin((x + math.sin(y * 0.14) * 7) * 0.18) * 5 + math.cos((y - x * 0.4) * 0.12) * 4
            r = 24 + n + vein * 0.5
            g = 28 + n + vein * 0.7
            b = 22 + n + vein * 0.4
            # Rust specks
            if rng.random() < 0.015:
                r += 32
                g += 10
                b -= 4
            # Block bevel
            if bx == 0 or by == 0:
                r += 16
                g += 16
                b += 14
            elif bx == bw - 1 or by == bh - 1:
                r -= 16
                g -= 16
                b -= 14
            # Corner iron rivets
            for rx, ry in ((5, 5), (bw - 6, 5), (5, bh - 6), (bw - 6, bh - 6)):
                d = math.hypot(bx - rx, by - ry)
                if d < 2.2:
                    r, g, b = (78, 70, 62) if bx < rx or by < ry else (36, 30, 26)
                elif d < 3.2:
                    r -= 12
                    g -= 12
                    b -= 12
            px(buf, w, h, x, y, (r, g, b, 255))
    save_png(os.path.join(DRAWABLE_DIR, "doom_bg_marble.png"), w, h, buf)


def gen_stbar_bg():
    rng = random.Random(1993)
    w, h = 128, 48
    buf = make_canvas(w, h, (56, 56, 58, 255))
    for y in range(h):
        for x in range(w):
            n = (rng.random() - 0.5) * 18
            base = 62 + n
            if y < 2:
                base += 42
            elif y < 4:
                base += 18
            elif y > h - 3:
                base -= 34
            # Vertical panel seam every 32px
            if x % 32 == 0:
                base -= 30
            elif x % 32 == 1:
                base += 20
            # Occasional pitting
            if rng.random() < 0.04:
                base -= 22
            px(buf, w, h, x, y, (base + 4, base + 2, base, 255))
    # Rivets along top/bottom of each 32px plate
    for x0 in range(0, w, 32):
        for rx, ry in ((x0 + 4, 6), (x0 + 27, 6), (x0 + 4, h - 7), (x0 + 27, h - 7)):
            circle(buf, w, h, rx, ry, 2, (28, 26, 26, 255))
            circle(buf, w, h, rx, ry, 1, (108, 102, 98, 255))
            px(buf, w, h, rx - 1, ry - 1, (150, 144, 138, 255))
    save_png(os.path.join(DRAWABLE_DIR, "doom_stbar_bg.png"), w, h, buf)


def draw_pixel_icon(kind):
    w = h = 16
    buf = make_canvas(w, h, (0, 0, 0, 0))
    if kind == "young":
        # Green marine armor helmet shield
        for y in range(2, 14):
            hw = 5 if y < 9 else max(1, 14 - y)
            for x in range(8 - hw, 8 + hw):
                edge = (x == 8 - hw or x == 7 + hw or y == 2 or y == 13)
                c = (20, 68, 28, 255) if edge else (64, 210, 92, 255) if x < 8 else (38, 148, 58, 255)
                px(buf, w, h, x, y, c)
        rect(buf, w, h, 5, 5, 11, 7, (210, 255, 220, 255))
        rect(buf, w, h, 7, 5, 9, 11, (210, 255, 220, 255))
    elif kind == "rough":
        # Cyan armored stimpack / energy cell
        rect(buf, w, h, 5, 1, 11, 3, (120, 135, 150, 255))
        rect(buf, w, h, 3, 3, 13, 14, (30, 52, 74, 255))
        rect(buf, w, h, 4, 4, 12, 13, (22, 165, 225, 255))
        rect(buf, w, h, 5, 5, 8, 12, (98, 236, 255, 255))
        # White bolt
        for (bx, by) in ((9, 5), (8, 6), (7, 7), (8, 8), (9, 8), (8, 9), (7, 10), (6, 11)):
            px(buf, w, h, bx, by, (245, 255, 255, 255))
    elif kind == "plenty":
        # Gold/amber shotgun shell / twin brass energy bars
        rect(buf, w, h, 3, 2, 13, 14, (58, 36, 12, 255))
        rect(buf, w, h, 4, 3, 12, 9, (220, 48, 32, 255))
        rect(buf, w, h, 5, 3, 7, 9, (255, 110, 82, 255))
        rect(buf, w, h, 4, 9, 12, 13, (235, 180, 48, 255))
        rect(buf, w, h, 5, 9, 7, 13, (255, 230, 120, 255))
        rect(buf, w, h, 4, 8, 12, 9, (90, 22, 12, 255))
    elif kind == "violence":
        # Fiery orange plasma flame
        for y in range(1, 15):
            for x in range(1, 15):
                d = math.hypot((x - 7.5) * 1.15, (y - 9.5) * 0.9)
                flick = math.sin(x * 0.9 + y * 0.7) * 0.8
                if y >= 5 and d + flick < 5.6:
                    px(buf, w, h, x, y, (220, 52, 12, 255))
                if y >= 7 and d + flick < 4.1:
                    px(buf, w, h, x, y, (255, 140, 24, 255))
                if y >= 9 and d < 2.5:
                    px(buf, w, h, x, y, (255, 236, 110, 255))
        # Flame tip
        for (tx, ty) in ((7, 2), (8, 3), (7, 4), (8, 4), (6, 5), (9, 5), (10, 4)):
            px(buf, w, h, tx, ty, (255, 95, 18, 255))
    else:
        # Crimson horned skull for Nightmare
        circle(buf, w, h, 8, 7, 4.6, (215, 210, 200, 255))
        rect(buf, w, h, 5, 9, 11, 14, (195, 188, 176, 255))
        # Horns
        for (hx, hy) in ((2, 2), (3, 3), (4, 4), (13, 2), (12, 3), (11, 4)):
            px(buf, w, h, hx, hy, (205, 50, 45, 255))
            px(buf, w, h, hx, hy + 1, (140, 20, 20, 255))
        # Burning red eye sockets
        rect(buf, w, h, 5, 6, 7, 8, (255, 16, 28, 255))
        rect(buf, w, h, 9, 6, 11, 8, (255, 16, 28, 255))
        px(buf, w, h, 6, 6, (255, 210, 80, 255))
        px(buf, w, h, 10, 6, (255, 210, 80, 255))
        # Nose + teeth
        px(buf, w, h, 7, 9, (25, 10, 12, 255))
        px(buf, w, h, 8, 9, (25, 10, 12, 255))
        for tx in (6, 8, 10):
            px(buf, w, h, tx, 12, (35, 18, 18, 255))
    out, ow, oh = upscale(buf, w, h, 4)
    return out, ow, oh


def gen_skull_cursor():
    w = h = 16
    buf = make_canvas(w, h, (0, 0, 0, 0))
    # Side-facing pixel skull pointing right with glowing eyes
    circle(buf, w, h, 7, 7, 4.8, (220, 214, 198, 255))
    rect(buf, w, h, 5, 9, 11, 13, (205, 198, 182, 255))
    # Dark outline hints
    for (ox, oy) in ((7, 2), (6, 2), (8, 2), (11, 5), (12, 7), (12, 8)):
        px(buf, w, h, ox, oy, (80, 72, 64, 255))
    # Glowing red eyes
    rect(buf, w, h, 6, 6, 8, 8, (255, 20, 20, 255))
    rect(buf, w, h, 9, 6, 11, 8, (255, 20, 20, 255))
    px(buf, w, h, 10, 6, (255, 220, 100, 255))
    # Jaw teeth
    for tx in (6, 8, 10):
        px(buf, w, h, tx, 12, (40, 22, 18, 255))
    # Crimson pointer flame trailing left
    for (fx, fy, c) in ((1, 7, (255, 80, 20, 255)), (2, 6, (255, 140, 20, 255)), (2, 8, (255, 120, 20, 255)), (3, 7, (255, 220, 90, 255))):
        px(buf, w, h, fx, fy, c)
    out, ow, oh = upscale(buf, w, h, 4)
    save_png(os.path.join(DRAWABLE_DIR, "doom_cursor_skull.png"), ow, oh, out)


def gen_marine_face(name, dmg_level, eye_mode="normal"):
    """Original 24x24 pixel marine mugshot upscaled to 96x96."""
    rng = random.Random(hash(name) & 0xFFFF)
    w = h = 24
    buf = make_canvas(w, h, (26, 26, 28, 255))
    # Beveled inner background
    for y in range(h):
        for x in range(w):
            v = 26 + (rng.random() - 0.5) * 8
            if x == 0 or y == 0:
                v = 12
            elif x == w - 1 or y == h - 1:
                v = 72
            px(buf, w, h, x, y, (v, v, v + 3, 255))
    # Olive armor shoulders
    rect(buf, w, h, 2, 19, 22, 23, (62, 74, 52, 255))
    rect(buf, w, h, 6, 19, 18, 23, (46, 54, 38, 255))
    # Neck
    rect(buf, w, h, 9, 17, 15, 20, (175, 128, 98, 255))
    # Head shape
    rect(buf, w, h, 6, 5, 18, 17, (206, 158, 124, 255))
    rect(buf, w, h, 7, 15, 17, 18, (192, 142, 110, 255))
    rect(buf, w, h, 6, 5, 9, 16, (186, 138, 106, 255))
    # Short buzzed brown hair
    rect(buf, w, h, 6, 3, 18, 6, (78, 52, 34, 255))
    rect(buf, w, h, 5, 5, 7, 9, (68, 44, 28, 255))
    rect(buf, w, h, 17, 5, 19, 9, (68, 44, 28, 255))
    # Heavy brow
    rect(buf, w, h, 7, 8, 11, 9, (74, 48, 30, 255))
    rect(buf, w, h, 13, 8, 17, 9, (74, 48, 30, 255))
    # Eyes
    if eye_mode == "god":
        rect(buf, w, h, 7, 9, 10, 11, (255, 230, 80, 255))
        rect(buf, w, h, 14, 9, 17, 11, (255, 230, 80, 255))
    elif eye_mode == "nightmare":
        rect(buf, w, h, 7, 9, 10, 11, (255, 28, 32, 255))
        rect(buf, w, h, 14, 9, 17, 11, (255, 28, 32, 255))
        px(buf, w, h, 8, 9, (255, 220, 110, 255))
        px(buf, w, h, 15, 9, (255, 220, 110, 255))
    else:
        rect(buf, w, h, 7, 9, 10, 11, (238, 240, 245, 255))
        rect(buf, w, h, 14, 9, 17, 11, (238, 240, 245, 255))
        px(buf, w, h, 8, 10, (35, 145, 210, 255))
        px(buf, w, h, 15, 10, (35, 145, 210, 255))
    # Nose
    rect(buf, w, h, 11, 10, 13, 13, (168, 120, 90, 255))
    # Mouth (grit teeth more as battery drops)
    if dmg_level == 0:
        rect(buf, w, h, 9, 14, 15, 15, (118, 62, 54, 255))
    elif dmg_level == 1:
        rect(buf, w, h, 9, 14, 15, 16, (105, 42, 42, 255))
        rect(buf, w, h, 10, 14, 14, 15, (232, 226, 216, 255))
    else:
        rect(buf, w, h, 8, 14, 16, 16, (95, 22, 26, 255))
        for tx in (9, 11, 13, 15):
            px(buf, w, h, tx, 14, (235, 228, 218, 255))
    # Damage scratches / dark red smudges as battery drops
    if dmg_level >= 1:
        for (bx, by) in ((7, 12), (8, 13), (16, 11)):
            px(buf, w, h, bx, by, (148, 28, 30, 255))
    if dmg_level >= 2:
        for (bx, by) in ((6, 11), (7, 13), (15, 12), (16, 13), (14, 16)):
            px(buf, w, h, bx, by, (175, 22, 26, 255))
    if dmg_level >= 3:
        for (bx, by) in ((8, 6), (9, 7), (10, 16), (11, 17), (16, 14), (17, 12)):
            px(buf, w, h, bx, by, (190, 16, 22, 255))
    out, ow, oh = upscale(buf, w, h, 4)
    save_png(os.path.join(DRAWABLE_DIR, f"{name}.png"), ow, oh, out)


def save_wav(path, sr, samples):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with wave.open(path, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(sr)
        frames = bytearray()
        for s in samples:
            v = int(max(-1.0, min(1.0, s)) * 32767)
            frames.extend(struct.pack("<h", v))
        wf.writeframes(bytes(frames))


def midi_to_hz(note):
    return 440.0 * (2.0 ** ((note - 69.0) / 12.0))


def gen_bgm_loop():
    """Original 12.0s looping E-Phrygian thrash/industrial metal synth loop (22050 Hz)."""
    sr = 22050
    bpm = 140.0
    step_s = (60.0 / bpm) / 2.0  # eighth notes
    # 56 eighth-note steps (~12.0s exact loop)
    n_steps = 56
    total = int(n_steps * step_s * sr)
    samples = [0.0] * total
    rng = random.Random(1994)

    # Original E-Phrygian riff (MIDI notes): E1=28, F1=29, G1=31, A1=33, Bb1=34, B1=35
    bass_riff = [
        28, 28, 40, 28, 28, 39, 28, 28,
        38, 28, 28, 36, 28, 28, 35, 34,
        28, 28, 40, 28, 28, 39, 28, 28,
        38, 28, 28, 36, 29, 29, 31, 35,
        33, 33, 45, 33, 33, 44, 33, 33,
        43, 33, 33, 41, 33, 33, 40, 39,
        28, 28, 40, 28, 29, 29, 31, 34,
    ]
    lead_notes = {
        0: 64, 4: 67, 8: 65, 12: 64, 14: 63,
        16: 64, 20: 69, 24: 67, 28: 65, 30: 67,
        32: 69, 36: 72, 40: 71, 44: 69, 46: 67,
        48: 64, 52: 65, 54: 64,
    }

    for step in range(n_steps):
        t0 = int(step * step_s * sr)
        t_len = int(step_s * sr)
        bf = midi_to_hz(bass_riff[step])
        lf = midi_to_hz(lead_notes[step]) if step in lead_notes else None
        is_kick = (step % 4 == 0) or (step % 8 == 6)
        is_snare = (step % 8 == 2) or (step % 8 == 6)

        for i in range(t_len):
            idx = t0 + i
            if idx >= total:
                break
            lt = i / sr
            prog = i / max(1, t_len)
            # Palm-muted distorted saw bass
            ph = (bf * lt) % 1.0
            saw = 2.0 * ph - 1.0
            env = math.exp(-prog * 3.8)
            bass = math.tanh(saw * 3.2) * env * 0.42

            # High square/FM harmony lead
            lead = 0.0
            if lf is not None:
                lph = 2.0 * math.pi * lf * lt
                fm = math.sin(lph + 1.4 * math.sin(lph * 2.0))
                lead = fm * math.exp(-prog * 1.4) * 0.16

            # Kick drum
            kick = 0.0
            if is_kick and lt < 0.14:
                kf = 130.0 * math.exp(-lt * 26.0) + 42.0
                kick = math.sin(2.0 * math.pi * kf * lt) * math.exp(-lt * 18.0) * 0.55

            # Noise snare
            snare = 0.0
            if is_snare and lt < 0.11:
                snare = (rng.random() * 2.0 - 1.0) * math.exp(-lt * 32.0) * 0.24

            samples[idx] = max(-0.95, min(0.95, bass + lead + kick + snare))

    save_wav(os.path.join(RAW_DIR, "doom_bgm_loop.wav"), sr, samples)


def gen_sfx():
    sr = 22050
    rng = random.Random(42)

    # Select: crisp retro metallic click
    n = int(0.09 * sr)
    sel = []
    for i in range(n):
        t = i / sr
        tone = math.sin(2.0 * math.pi * (880.0 - 420.0 * (i / n)) * t)
        nz = (rng.random() * 2.0 - 1.0) * math.exp(-t * 95.0) * 0.4
        sel.append((tone * 0.55 + nz) * math.exp(-t * 36.0))
    save_wav(os.path.join(RAW_DIR, "doom_sfx_select.wav"), sr, sel)

    # Confirm: punchy low metallic clack
    n2 = int(0.24 * sr)
    conf = []
    for i in range(n2):
        t = i / sr
        chunk = math.sin(2.0 * math.pi * (220.0 * math.exp(-t * 9.0) + 60.0) * t)
        click = (rng.random() * 2.0 - 1.0) * (0.6 if t < 0.025 else 0.15) * math.exp(-t * 22.0)
        conf.append(math.tanh((chunk * 0.7 + click) * 2.0) * math.exp(-t * 10.0) * 0.75)
    save_wav(os.path.join(RAW_DIR, "doom_sfx_confirm.wav"), sr, conf)

    # Nightmare: demonic low E1 + Bb1 tritone power chord
    n3 = int(0.55 * sr)
    nm = []
    f1, f2 = midi_to_hz(28), midi_to_hz(34)
    for i in range(n3):
        t = i / sr
        s = math.sin(2 * math.pi * f1 * t) + 0.8 * math.sin(2 * math.pi * f2 * t)
        s += 0.35 * (rng.random() * 2.0 - 1.0) * math.exp(-t * 8.0)
        nm.append(math.tanh(s * 2.6) * math.exp(-t * 4.5) * 0.78)
    save_wav(os.path.join(RAW_DIR, "doom_sfx_nightmare.wav"), sr, nm)


def main():
    gen_marble_bg()
    gen_stbar_bg()
    for name in ("young", "rough", "plenty", "violence", "nightmare"):
        pixels, ow, oh = draw_pixel_icon(name)
        save_png(os.path.join(DRAWABLE_DIR, f"doom_icon_{name}.png"), ow, oh, pixels)
    gen_skull_cursor()
    gen_marine_face("doom_face_100", 0)
    gen_marine_face("doom_face_80", 0)
    gen_marine_face("doom_face_60", 1)
    gen_marine_face("doom_face_40", 2)
    gen_marine_face("doom_face_20", 3)
    gen_marine_face("doom_face_god", 0, eye_mode="god")
    gen_marine_face("doom_face_nightmare", 1, eye_mode="nightmare")
    gen_bgm_loop()
    gen_sfx()
    print("Generated Doom assets into res/drawable-nodpi and res/raw")


if __name__ == "__main__":
    main()
