"""The itch.io GIF of the betrayal cascade: frames from Tests/PlayMode/CascadeGifCapture.cs (LIFTPACT_GIF=1), with a panel that shows each
character's trust in the player and whether they saw or heard that a promise was broken. Every number comes from frames.json.

    python -I analysis/make_cascade_gif.py <capture folder> <output.gif>
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

MIDNIGHT, PANEL, BRASS, CREAM, MUTED, RED, BLUE = (15, 17, 25), (23, 26, 36), (219, 179, 63), (237, 227, 204), (184, 173, 148), (212, 82, 63), (98, 153, 214)
FONTS = Path(__file__).resolve().parent.parent / "LiftPact" / "Assets" / "ThirdParty" / "Fonts"


def font(name, size):
    try:
        return ImageFont.truetype(str(FONTS / name), size)
    except OSError:
        return ImageFont.load_default()


NAMES = {"npc_marco": "Marco", "npc_iris": "Iris", "npc_vivian": "Vivian", "npc_tomas": "Tomas", "npc_kade": "Kade", "elevator_fuse": "the fuse"}


def plain(text):
    """The script's step line in words: ids become names; promise ids stay out."""
    for k, v in NAMES.items():
        text = text.replace(k, v)
    if text.startswith("give:"):
        return "The player hands over " + text[5:].strip().replace(" to ", " to ", 1)
    if text.startswith("pact:"):
        return "A promise is made"
    if text.startswith("pair:") or text.startswith("waitSplit"):
        return ""
    return text


def main():
    src, out = Path(sys.argv[1]), Path(sys.argv[2])
    frames = json.loads((src / "frames.json").read_text(encoding="utf-8"))["frames"]
    title, body, small = font("Limelight-Regular.ttf", 22), font("LiftPactBody-Regular.ttf", 17), font("LiftPactBody-Regular.ttf", 14)
    images = []
    for f in frames:
        shot = Image.open(src / f["file"]).convert("RGB")
        canvas = Image.new("RGB", (shot.width + 300, shot.height + 46), MIDNIGHT)
        canvas.paste(shot, (0, 0))
        d = ImageDraw.Draw(canvas)
        x0 = shot.width
        d.rectangle([x0, 0, canvas.width, shot.height], fill=PANEL)
        d.text((x0 + 16, 14), "THE BETRAYAL CASCADE", font=title, fill=BRASS)
        t = f["t"]
        d.text((x0 + 16, 46), "before the betrayal" if t < 0 else f"{t:.0f} s after the betrayal", font=small, fill=MUTED)
        y = 80
        for r in f["rows"]:
            d.text((x0 + 16, y), r["npc"], font=body, fill=CREAM)
            trust = max(-100, min(100, r["trust"]))
            mid = x0 + 150
            d.rectangle([x0 + 100, y + 26, x0 + 200, y + 34], outline=MUTED)
            w = int(abs(trust) / 2)
            if trust >= 0:
                d.rectangle([mid, y + 27, mid + w, y + 33], fill=BLUE)
            else:
                d.rectangle([mid - w, y + 27, mid, y + 33], fill=RED)
            d.text((x0 + 16, y + 22), f"trust {trust:+d}", font=small, fill=MUTED)
            # E >= 0.6: believes the promise was broken (saw it, or found out). 0.3-0.6: a rumour, discounted by trust in the teller.
            if r["how"]:
                d.text((x0 + 210, y + 22), "saw it" if r["how"] == "saw it" else "found out", font=small, fill=BRASS if r["how"] == "saw it" else CREAM)
            elif r["broke"] >= 0.3:
                d.text((x0 + 210, y + 22), f"rumour {r['broke']:.2f}", font=small, fill=MUTED)
            y += 58
        caption = plain(f["caption"].split("] ", 1)[-1]) if f["caption"] else ""
        d.text((14, shot.height + 13), "LIFTPACT  ·  Five AI strangers. Three seats. Every promise matters.", font=small, fill=BRASS)
        if caption:
            d.text((canvas.width - 14, shot.height + 13), caption[:60], font=small, fill=MUTED, anchor="ra")
        images.append(canvas.quantize(colors=96, method=Image.Quantize.MEDIANCUT))
    images[0].save(out, save_all=True, append_images=images[1:], duration=420, loop=0, optimize=True)
    print(f"{len(images)} frames -> {out} ({out.stat().st_size / 1e6:.1f} MB)")


if __name__ == "__main__":
    main()
