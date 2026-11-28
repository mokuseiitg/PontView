"""PontView のアプリのアイコン（F42）を作るスクリプト.

使い方:
    python tools/make_icon.py                       # src/PontView/PontView.ico を作り直す
    python tools/make_icon.py --preview out.png     # 全サイズを並べた確認用の画像も書く

必要なもの: Python 3.12、Pillow

図柄は案 F4（二つの峰と太陽、地色 #5A7DFF）。先斗（ponta＝先端・ponto＝点）にちなみ、
尖った峰が ponta、太陽の丸が ponto。図柄の正本はこのスクリプトで、.ico は生成物としてコミットする。
座標は 256×256 の格子で書き、サイズごとに倍率をかけて描く。
"""

import argparse
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
ICO_PATH = ROOT / "src" / "PontView" / "PontView.ico"

SIZES = [16, 20, 24, 32, 40, 48, 64, 256]  # 20・24・40・48 は高 DPI（125%・150%）用
SUPERSAMPLE = 8  # 8 倍で描いて縮め、縁のギザギザを抑える

BLUE = (0x5A, 0x7D, 0xFF, 255)
WHITE = (255, 255, 255, 255)
LIGHT = (0xDE, 0xE5, 0xFF, 255)  # 白 70% を地の青に重ねた色（奥の峰）

# 図柄の部品（256 の格子）。三角形は (頂点の列, 角を丸める線幅, 色)。描く順に並べる
TILE = (8, 8, 248, 248)
TILE_RADIUS = 48
PEAKS = [
    ([(172, 132), (228, 212), (128, 212)], 14, LIGHT),  # 奥の小さい峰
    ([(104, 52), (188, 212), (24, 212)], 18, WHITE),  # 手前の峰
]
SUN = ((192, 72), 26)


def draw_round_triangle(draw, points, width, color, scale):
    """角を丸めた三角形を描く。塗りの多角形に、辺の太線と頂点の円を重ねる."""
    pts = [(x * scale, y * scale) for x, y in points]
    r = width * scale / 2
    draw.polygon(pts, fill=color)
    for i, (x, y) in enumerate(pts):
        draw.line([pts[i], pts[(i + 1) % len(pts)]], fill=color, width=round(width * scale))
        draw.ellipse([x - r, y - r, x + r, y + r], fill=color)


def render(size):
    """1 サイズ分の画像を描く（8 倍で描いてから縮める）."""
    scale = size * SUPERSAMPLE / 256
    big = Image.new("RGBA", (size * SUPERSAMPLE,) * 2, (0, 0, 0, 0))
    draw = ImageDraw.Draw(big)

    # 地の角丸の正方形
    draw.rounded_rectangle([v * scale for v in TILE], radius=TILE_RADIUS * scale, fill=BLUE)

    # 峰（奥から手前の順）と太陽
    for points, width, color in PEAKS:
        draw_round_triangle(draw, points, width, color, scale)
    (cx, cy), r = SUN
    draw.ellipse([(cx - r) * scale, (cy - r) * scale, (cx + r) * scale, (cy + r) * scale], fill=WHITE)

    return big.resize((size, size), Image.LANCZOS)


def write_preview(images, path):
    """全サイズを明るい背景と暗い背景に並べた確認用の画像を書く."""
    gap = 12
    width = sum(im.width for im in images) + gap * (len(images) + 1)
    height = max(im.height for im in images) + gap * 2
    sheet = Image.new("RGBA", (width, height * 2), (0, 0, 0, 255))
    sheet.paste((243, 243, 243, 255), (0, 0, width, height))  # 上段: ライト
    sheet.paste((32, 32, 32, 255), (0, height, width, height * 2))  # 下段: ダーク
    for row in range(2):
        x = gap
        for im in images:
            sheet.paste(im, (x, row * height + height - gap - im.height), im)
            x += im.width + gap
    sheet.save(path)


def main():
    parser = argparse.ArgumentParser(description="PontView のアイコンを作る")
    parser.add_argument("--preview", type=Path, help="全サイズを並べた確認用の PNG を書く")
    args = parser.parse_args()

    # サイズごとに個別に描いた画像を、そのまま .ico に入れる（256 を縮めた 1 枚にしない）
    images = [render(size) for size in SIZES]
    images[-1].save(ICO_PATH, format="ICO", sizes=[(s, s) for s in SIZES], append_images=images[:-1])
    print(f"書いた: {ICO_PATH}")

    if args.preview:
        write_preview(images, args.preview)
        print(f"書いた: {args.preview}")


if __name__ == "__main__":
    main()
