"""Colour-vision-deficiency simulation of UI screenshots, and a numeric check of the verdict colours.

Machado, Oliveira & Fernandes (2009), severity 1.0 matrices for protanopia, deuteranopia and tritanopia, applied in linear
RGB. Writes <name>_<type>.png next to a contact sheet, and prints how far apart the verdict stamps stay in each simulation.

    python -I analysis/cvd_simulate.py docs/screenshots docs/screenshots/cvd ui_ledger ui_hud ui_vote_cards ui_dossier
"""
import os
import sys

import numpy as np
from PIL import Image

MATRICES = {
    "protanopia": [[0.152286, 1.052583, -0.204868], [0.114503, 0.786281, 0.099216], [-0.003882, -0.048116, 1.051998]],
    "deuteranopia": [[0.367322, 0.860646, -0.227968], [0.280085, 0.672501, 0.047413], [-0.011820, 0.042940, 0.968881]],
    "tritanopia": [[1.255528, -0.076749, -0.178779], [-0.078411, 0.930809, 0.147602], [0.004733, 0.691367, 0.303900]],
}

# The theme's verdict colours (UITheme) on cream.
PAPER = "#EDE3CC"
VERDICTS = {"KEPT": "#1F5C4A", "BROKEN": "#6B1E24", "EXPIRED": "#6E4300", "ACTIVE": "#1D2A55", "WAITING": "#4A4436"}


def to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def to_srgb(c):
    c = np.clip(c, 0.0, 1.0)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - 0.055)


def simulate(rgb, kind):
    return to_srgb(to_linear(rgb) @ np.array(MATRICES[kind]).T)


def hex_rgb(h):
    return np.array([int(h[i:i + 2], 16) / 255.0 for i in (1, 3, 5)])


def contrast(a, b):
    def lum(c):
        return float(np.dot(to_linear(c), [0.2126, 0.7152, 0.0722]))
    la, lb = lum(a), lum(b)
    return (max(la, lb) + 0.05) / (min(la, lb) + 0.05)


def main():
    src, out, names = sys.argv[1], sys.argv[2], sys.argv[3:]
    os.makedirs(out, exist_ok=True)
    for name in names:
        image = np.asarray(Image.open(os.path.join(src, name + ".png")).convert("RGB"), dtype=np.float64) / 255.0
        for kind in MATRICES:
            result = simulate(image, kind)
            Image.fromarray((result * 255 + 0.5).astype(np.uint8)).save(os.path.join(out, f"{name}_{kind}.png"))
    print("contrast of each verdict's ink on paper, as simulated (needs >= 4.5):")
    print("%-9s %8s %8s %8s %8s" % ("", "normal", "protan", "deutan", "tritan"))
    lowest = 99.0
    for word, colour in VERDICTS.items():
        row = [contrast(hex_rgb(colour), hex_rgb(PAPER))]
        for kind in MATRICES:
            row.append(contrast(simulate(hex_rgb(colour), kind), simulate(hex_rgb(PAPER), kind)))
        lowest = min(lowest, *row)
        print("%-9s %8.1f %8.1f %8.1f %8.1f" % (word, *row))
    print("lowest: %.1f" % lowest)


if __name__ == "__main__":
    main()
