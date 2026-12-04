"""Each recorded fight's real attacks, in order, for the combat simulator's guided replay (--sim-guide).

  py tools/fight-attacks.py <power-events dump> <fight file .json.gz> --out <attacks.json>
The dump is tools/power-events.py's output for the same game the fight file was captured from (same entity ids).
Output: {"<round>": [{"side": "me"|"them", "att": card, "attAtk", "attHp", "def": card, "defAtk", "defHp", "defPos": its board position}, ...]}, and
beside it <out minus .json>.summons.json: {"<round>": {"me": [cards summoned in the fight], "them": [...]}}, for the
guided replay's random summons.
Sides come from the fight file: our seat is the controller of its "me" minions. Round n's fight is game turn 2n.
A hero's attack (the fight's end) is not listed.
"""
import argparse, gzip, json

ap = argparse.ArgumentParser()
ap.add_argument("dump"); ap.add_argument("fights"); ap.add_argument("--out", required=True)
a = ap.parse_args()
fights = json.load(gzip.open(a.fights, "rt", encoding="utf-8"))
me_ctrl = {}
for f in fights["fights"]:
    c = next((m["tags"].get("50") for m in f["me"]["minions"]), None)
    if c is not None: me_ctrl[f["n"]] = int(c)
CT, ZONE, CTRL, ATK, HP, DMG = 202, 49, 50, 47, 45, 44
E, card = {}, {}
game, turn, out, cur, pending = None, 0, {}, None, None
summons, started = {}, set()

def stats(e):
    t = E.get(e, {}); return t.get(ATK, 0), t.get(HP, 0) - t.get(DMG, 0)

for line in open(a.dump, encoding="utf-8"):
    o = json.loads(line); k = o["k"]
    if k in ("full", "show", "change"):
        e = o["e"]; card[e] = o.get("card") or card.get(e); t = E.setdefault(e, {})
        if k == "full": t.clear()
        t.update({int(x): v for x, v in o.get("tags", {}).items()})
        if cur is not None and cur and t.get(CT) == 4 and t.get(ZONE) == 1 and e not in started and k in ("full", "show"):
            started.add(e); r = summons.setdefault(str(turn // 2), {"me": [], "them": []})
            r["me" if t.get(CTRL) == me_ctrl.get(turn // 2) else "them"].append(card.get(e))
    elif k == "tag":
        e = o["e"]; tag = int(o["tag"]); v = o["v"]
        if pending is not None and e == game and tag == 37:
            att = pending; pending = None
            if E.get(att, {}).get(CT) == 4 and cur is not None:
                aa, ah = stats(att); da, dh = stats(v)
                cur.append({"side": "me" if E[att].get(CTRL) == me_ctrl.get(turn // 2) else "them",
                            "att": card.get(att), "attAtk": aa, "attHp": ah, "def": card.get(v), "defAtk": da, "defHp": dh,
                            "defPos": E.get(v, {}).get(263, 0)})
        E.setdefault(e, {})[tag] = v
        if tag == 20 and game is None: game = e
        if tag == ZONE and v == 1 and cur and E.get(e, {}).get(CT) == 4 and e not in started:
            started.add(e); r = summons.setdefault(str(turn // 2), {"me": [], "them": []})
            r["me" if E[e].get(CTRL) == me_ctrl.get(turn // 2) else "them"].append(card.get(e))
        if e == game and tag == 20:
            turn = v; cur = None; started = set(x for x, t2 in E.items() if t2.get(ZONE) == 1)
            if turn % 2 == 0 and turn // 2 in me_ctrl: cur = out.setdefault(str(turn // 2), [])
    elif k == "start" and o.get("type") == 1:
        pending = o.get("src")
json.dump(out, open(a.out, "w", encoding="utf-8"))
json.dump(summons, open(a.out[:-5] + ".summons.json" if a.out.endswith(".json") else a.out + ".summons.json", "w", encoding="utf-8"))
print(a.out, {r: len(v) for r, v in out.items()})
