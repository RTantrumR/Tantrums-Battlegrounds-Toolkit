"""Cuts the match effects' icons out of the game's own card art.

For each card id below: find its 512x512 portrait texture with the HS asset tool (hsa), export it,
trim a white margin if the texture has one, take the middle square, mask it round with a soft edge
and save a 128-pixel WebP to HsbgCardLookup/data/effects/<card id>.webp. The effects panel draws
these at once (Ui/EffectsPanel.cs); a card without one falls back to the art read at run time.

Run after a patch that brings an effect or an icon card the list lacks:
    python tools/effect-icons.py              (every card; deletes files no longer listed)
    python tools/effect-icons.py BG28_805     (only the cards named)
Needs Pillow and E:\\PYPY\\HS_CardExtractor\\tools\\asset-browser\\hsa.cmd (run `hsa index` first
after a client patch). Keep CARDS in step with the IconCard ids in Game/MatchEffects.cs; files
for ids no longer listed are deleted.
"""
import json, os, subprocess, sys, tempfile
from PIL import Image, ImageDraw

HSA = r"E:\PYPY\HS_CardExtractor\tools\asset-browser\hsa.cmd"
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "HsbgCardLookup", "data", "effects")
SIZE = 128          # drawn at 36 px x up to 3 scale
ZOOM = 0.84         # the middle 84% of the painting: its subject a little larger in the circle

CARDS = [                                               # one per effect: the card that IS its mechanic
    "BG28_168",                                         # Tavern spells' extra stats (Shiny Ring)
    "BG28_800",                                         # gold next turn (Careful Investment)
    "BG28_805",                                         # max gold above 10 (Strike Oil)
    "BG20_GEM",                                         # Blood Gem
    "BG25_011",                                         # Undead Attack (Nerubian Deathswarmer)
    "BG32_841",                                         # Elementals' extra stats (Sand Swirler; Timewarped Swirler has the same art)
    "BG28_707",                                         # Elementals in the Tavern (Living Azerite)
    "BG28_886",                                         # minions in the Tavern (Staff of Enrichment)
    "BG34_444",                                         # a random minion in the Tavern (Easterly Winds)
    "BG22_HERO_305t",                                   # Whelps (Onyxian Whelp)
    "BG34_689",                                         # Blood Gem Barrage
    "BGS_116",                                          # free refreshes (Refreshing Anomaly)
    "BG34_170t",                                        # Volumizers (Red Volumizer)
    "BG36_202",                                         # Tasty Lobster
    "BG28_603t",                                        # Beetles
    "BG35_150t",                                        # Demon Fodder
    "BGFYM_000", "BGFYM_011",                           # the Deities (the game has these two)
]


# Cards whose texture carries no card id in the game files: cut from our card render instead (the
# site's 512x672 picture, by its number), from the toolkit's art cache or the folder in
# EFFECT_ICON_RENDERS. The minion portrait window of the render, as OpponentBoardPanel.MinionArt.
RENDERS = {"BGS_116": "64042"}
RENDER_DIRS = [os.environ.get("EFFECT_ICON_RENDERS", ""),
               os.path.join(os.environ.get("APPDATA", ""), "TantrumsBattlegroundsToolkit", "art-cache")]
MINION_ART = (154, 71, 216, 264)


def hsa(*args):
    r = subprocess.run([HSA, "--json"] + list(args), capture_output=True, text=True, encoding="utf-8")
    if r.returncode != 0:
        raise RuntimeError(" ".join(args) + ": " + r.stderr.strip())
    return r.stdout


def texture_for(card):
    found = json.loads(hsa("search", card, "-t", "Texture2D", "-n", "40"))["items"]
    exact = [t for t in found if card in t["cards"].split(",") and t["w"] >= 256 and t["family"] == "cardtexture"]
    if not exact:
        exact = [t for t in found if card in t["cards"].split(",") and t["w"] >= 256]
    exact.sort(key=lambda t: (-t["w"], t["locale"] != "global"))
    return exact[0]["name"] if exact else None


def trim_white(img):
    px = img.convert("RGB").load()
    w, h = img.size
    def white(x, y):
        r, g, b = px[x, y]
        return r > 235 and g > 235 and b > 235
    def col_white(x): return sum(white(x, y) for y in range(0, h, 4)) > 0.9 * (h / 4)
    def row_white(y): return sum(white(x, y) for x in range(0, w, 4)) > 0.9 * (w / 4)
    l, r, t, b = 0, w - 1, 0, h - 1
    while l < r and col_white(l): l += 1
    while r > l and col_white(r): r -= 1
    while t < b and row_white(t): t += 1
    while b > t and row_white(b): b -= 1
    return img.crop((l, t, r + 1, b + 1))


def from_render(number):
    for d in RENDER_DIRS:
        path = os.path.join(d, number + "_full.webp") if d else ""
        if path and os.path.exists(path):
            img = Image.open(path).convert("RGB")
            sx, sy = img.width / 512.0, img.height / 672.0
            x, y, w, h = MINION_ART
            return img.crop((int(x * sx), int(y * sy), int((x + w) * sx), int((y + h) * sy)))
    return None


def cut(png, dest, img=None):
    img = img if img is not None else trim_white(Image.open(png).convert("RGB"))
    w, h = img.size
    side = int(min(w, h) * ZOOM)
    left, top = (w - side) // 2, (h - side) // 2
    img = img.crop((left, top, left + side, top + side)).resize((SIZE, SIZE), Image.LANCZOS)
    big = SIZE * 4                                       # a round mask drawn large and scaled down: a soft edge
    mask = Image.new("L", (big, big), 0)
    ImageDraw.Draw(mask).ellipse((0, 0, big - 1, big - 1), fill=255)
    mask = mask.resize((SIZE, SIZE), Image.LANCZOS)
    out = img.convert("RGBA")
    out.putalpha(mask)
    out.save(dest, "WEBP", quality=90, method=6)


def main():
    os.makedirs(OUT, exist_ok=True)
    tmp = tempfile.mkdtemp(prefix="effect-icons-")
    missing = []
    only = sys.argv[1:]
    for card in (only or CARDS):
        name = texture_for(card)
        if name is None and card in RENDERS:
            img = from_render(RENDERS[card])
            if img is not None:
                dest = os.path.join(OUT, card + ".webp")
                cut(None, dest, img)
                print(card, "render", RENDERS[card], os.path.getsize(dest), "bytes")
                continue
        if name is None:
            missing.append(card); print(card, "no texture"); continue
        hsa("export", name, "--out", tmp)
        png = os.path.join(tmp, "Texture2D", name + ".png")
        dest = os.path.join(OUT, card + ".webp")
        cut(png, dest)
        print(card, name, os.path.getsize(dest), "bytes")
    for f in ([] if only else os.listdir(OUT)):
        if f.endswith(".webp") and f[:-5] not in CARDS:
            os.remove(os.path.join(OUT, f)); print("removed", f)
    if missing:
        print("MISSING:", " ".join(missing)); sys.exit(1)


if __name__ == "__main__":
    main()
