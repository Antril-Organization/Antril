"""Draws the icon of Antril's files (.ant) as SVG, as Larva draws the icons of its own files: a white page with its
corner folded, and on its lower left a tile in Antril's crimson with the ant drawn in fine white lines.

    python -I tools/file-icon.py

Writes src/Antril/ant-file.svg (the page) and vscode-antril/images/ant-file.svg (the tile alone: what 16 to 24 pixels
show), then src/Antril/ant-file.ico and .icns with Larva's tools/icons.py. Larva's working copy is next to this one
(../Larva), as tools/publish-pack.ps1 expects too.
"""
import importlib.util
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
LARVA_TOOLS = os.path.join(os.path.dirname(ROOT), "Larva", "tools")

spec = importlib.util.spec_from_file_location("larva_file_icons", os.path.join(LARVA_TOOLS, "file-icons.py"))
icons = importlib.util.module_from_spec(spec)
spec.loader.exec_module(icons)

CRIMSON = ("#E8294F", "#A80F2C")


def mark_ant(small=False):
    # The ant from above: the head with its elbowed antennae, the thorax, the narrow waist, the abdomen, and three
    # jointed legs a side (forward, out, back). The body is filled: at a file icon's size an outline would close up.
    # Legs and antennae in a finer line than the other marks' (they are many, and close).
    width = 7 if small else 5.5
    return (f'<g stroke-width="{width}">'
            '<path d="M46 15 L40 8 L31 7 M54 15 L60 8 L69 7"/>'
            '<path d="M46 35 L37 28 L33 18 M45 40 L31 40 L18 46 M46 45 L35 56 L28 74"/>'
            '<path d="M54 35 L63 28 L67 18 M55 40 L69 40 L82 46 M54 45 L65 56 L72 74"/>'
            '</g>'
            '<ellipse cx="50" cy="21" rx="6.5" ry="6" class="fill"/>'
            '<ellipse cx="50" cy="39" rx="4.5" ry="8" class="fill"/>'
            '<circle cx="50" cy="51" r="2.2" class="fill"/>'
            '<ellipse cx="50" cy="69" rx="9.5" ry="14" class="fill"/>')


def main():
    page = icons.page(CRIMSON, "#FFFFFF", mark_ant, None)
    small = icons.alone(CRIMSON, "#FFFFFF", mark_ant, None)
    targets = {
        os.path.join(ROOT, "src", "Antril", "ant-file.svg"): page,
        os.path.join(ROOT, "src", "Antril", "ant-file-small.svg"): small,
        os.path.join(ROOT, "vscode-antril", "images", "ant-file.svg"): small,
    }
    for path, text in targets.items():
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
    tool = os.path.join(LARVA_TOOLS, "icons.py")
    svg, small_svg = os.path.join(ROOT, "src", "Antril", "ant-file.svg"), os.path.join(ROOT, "src", "Antril", "ant-file-small.svg")
    subprocess.run([sys.executable, "-I", tool, "ico", os.path.join(ROOT, "src", "Antril", "ant-file.ico"), svg, small_svg], check=True)
    subprocess.run([sys.executable, "-I", tool, "icns", os.path.join(ROOT, "src", "Antril", "ant-file.icns"), svg], check=True)


if __name__ == "__main__":
    main()
