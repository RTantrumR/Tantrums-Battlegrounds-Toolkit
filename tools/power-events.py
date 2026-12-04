r"""Prints a recorded game's power history in order, one event per line, as JSON lines.

The combat simulator's rule checks read fights from this: inside one packet the server's order of
blocks (attacks, triggers, deaths) and tag changes is kept, which the state streams
(replay-states.py) fold away.

  py tools/power-events.py <recording.jsonl> [--out events.jsonl] [--hsserver E:\PYPY\Test_HS_Server]
Each line: {"ms", "k": kind, ...}. Kinds: "start" (block: type, src, tgt), "end", "tag" (e, tag, v),
"full"/"show"/"change" (e, card, tags), "hide" (e), "meta" (type, info, data).
"""
import argparse, json, sys
from pathlib import Path

ap = argparse.ArgumentParser()
ap.add_argument("recording")
ap.add_argument("--out")
ap.add_argument("--hsserver", default=r"E:\PYPY\Test_HS_Server")
args = ap.parse_args()
sys.path.insert(0, args.hsserver)
from hsserver.recording import load                     # noqa: E402
from hsserver.catalog import POWER_HISTORY              # noqa: E402
from hsserver.proto import decode                       # noqa: E402

rec = load(Path(args.recording))
out = open(args.out, "w", encoding="utf-8") if args.out else sys.stdout
def w(o): out.write(json.dumps(o, separators=(",", ":")) + "\n")
def tags_of(ent): return {str(t.get("Name", 0)): t.get("Value", 0) for t in ent.get("Tags", [])}
for p in rec.packets:
    if p.dir != "S2C" or p.type != POWER_HISTORY:
        continue
    ph = decode("PegasusGame.PowerHistory", p.body)
    for d in ph.get("List", []):
        if "PowerStart" in d:
            s = d["PowerStart"]; w({"ms": p.ms, "k": "start", "type": s.get("Type"), "src": s.get("Source"), "tgt": s.get("Target"), "idx": s.get("Index")})
        elif "PowerEnd" in d:
            w({"ms": p.ms, "k": "end"})
        elif "TagChange" in d:
            t = d["TagChange"]; w({"ms": p.ms, "k": "tag", "e": t.get("Entity"), "tag": t.get("Tag"), "v": t.get("Value")})
        elif "FullEntity" in d or "ShowEntity" in d or "ChangeEntity" in d:
            k = "full" if "FullEntity" in d else "show" if "ShowEntity" in d else "change"
            e = d.get("FullEntity") or d.get("ShowEntity") or d.get("ChangeEntity")
            w({"ms": p.ms, "k": k, "e": e.get("Entity"), "card": e.get("Name"), "tags": tags_of(e)})
        elif "HideEntity" in d:
            w({"ms": p.ms, "k": "hide", "e": d["HideEntity"].get("Entity")})
        elif "MetaData" in d:
            m = d["MetaData"]; w({"ms": p.ms, "k": "meta", "type": m.get("Type"), "info": m.get("Info"), "data": m.get("Data")})
        elif "CreateGame" in d:
            w({"ms": p.ms, "k": "create"})
        else:
            w({"ms": p.ms, "k": "other", "keys": list(d.keys())})
