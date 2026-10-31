"""Model labels (prompt drafts 1 and 2) against a reading of the same 30 speeches of 5599.

The reading (claude_reading.tsv) is a debugging aid, not a gold standard: one reader, and a model.
Usage: python -I -X utf8 research/spikes/m3_quick_test/compare.py ids30.txt claude_reading.tsv draft1.jsonl draft2.jsonl sample.json
"""
import csv, json, sys
from collections import Counter

ids = [l.strip() for l in open(sys.argv[1], encoding="utf-8") if l.strip()]
ref = {int(r["n"]): r for r in csv.DictReader((l for l in open(sys.argv[2], encoding="utf-8") if not l.startswith("#")), delimiter="\t")}
sample = {s["speech_id"]: s for s in json.load(open(sys.argv[5], encoding="utf-8"))}
def load(path):
    out = {}
    for l in open(path, encoding="utf-8"):
        r = json.loads(l)
        if r["run_no"] == 0 and r["valid"]:
            out[r["speech_id"]] = r
    return out
d1, d2 = load(sys.argv[3]), load(sys.argv[4])
coarse = lambda x: x if x in ("pro", "con") else "other"
stats = Counter()
rows = []
for n, sid in enumerate(ids, start=1):
    r = ref[n]
    if r["label"] == "data_error":
        continue
    stage = sample[sid]["stage"]
    for name, d in (("draft1", d1), ("draft2", d2)):
        if sid not in d:
            continue
        lab = d[sid]["output"]["stance"]["label"]
        stats[(name, "n")] += 1
        stats[(name, "exact")] += lab == r["label"] or (r["label"] == "unclear" and lab == "neutral")
        stats[(name, "coarse")] += coarse(lab) == coarse(r["label"])
        stats[(name, "pro_con_flip")] += {coarse(lab), coarse(r["label"])} == {"pro", "con"}
        stats[(name, stage, "n")] += 1
        stats[(name, stage, "coarse")] += coarse(lab) == coarse(r["label"])
    rows.append((n, stage, r["label"], d1.get(sid, {}).get("output", {}).get("stance", {}).get("label"),
                 d2.get(sid, {}).get("output", {}).get("stance", {}).get("label"), d2.get(sid, {}).get("output", {}).get("stance", {}).get("target")))
for name in ("draft1", "draft2"):
    n = stats[(name, "n")]
    print(f"{name}: {n} speeches; label match {stats[(name, 'exact')]}/{n} (unclear~neutral); pro/con/other match {stats[(name, 'coarse')]}/{n}; pro<->con flips {stats[(name, 'pro_con_flip')]}")
    print("   by stage: " + ", ".join(f"{st} {stats[(name, st, 'coarse')]}/{stats[(name, st, 'n')]}" for st in ("R1", "R2", "CANCEL", "OTHER") if stats[(name, st, 'n')]))
print("n stage ref draft1 draft2 target2")
for row in rows:
    print(*row)
for name, d in (("draft1", d1), ("draft2", d2)):
    vs = [r for sid, r in d.items() if sid in ids]
    q = Counter((x["verification"], x["reason"]) for r in vs for x in r["quotes"])
    args = [a for r in vs for a in r["output"]["arguments"]]
    print(f"{name}: quotes {dict(q)}; claims starting with 'Промовець' {sum(a['claim'].lower().startswith('промов') for a in args)}/{len(args)}; labels {dict(Counter(r['output']['stance']['label'] for r in vs))}")
