"""Model labels (prompt drafts) against a reading of the same 30 speeches of 5599.

The reading (claude_reading.tsv) is a debugging aid, not a gold standard: one reader, and a model.
A file with several runs per speech counts by majority (a tie is unclear), as StanceTally will.
"rule" applies the code rule of the design: a target other than bill gives no stance on the subject (unclear).
Usage: python -I -X utf8 research/spikes/m3_quick_test/compare.py ids30.txt claude_reading.tsv a.jsonl [b.jsonl ...] sample.json
"""
import csv, json, os, sys
from collections import Counter

ids = [l.strip() for l in open(sys.argv[1], encoding="utf-8") if l.strip()]
ref = {int(r["n"]): r for r in csv.DictReader((l for l in open(sys.argv[2], encoding="utf-8") if not l.startswith("#")), delimiter="\t")}
sample = {s["speech_id"]: s for s in json.load(open(sys.argv[-1], encoding="utf-8"))}
paths = sys.argv[3:-1]
names = [os.path.splitext(os.path.basename(p))[0] for p in paths]


def load(path):
    """speech_id -> {label, target, agreement, runs, outputs}."""
    runs = {}
    for l in open(path, encoding="utf-8"):
        r = json.loads(l)
        if r["valid"]:
            runs.setdefault(r["speech_id"], []).append(r)
    out = {}
    for sid, rs in runs.items():
        rs.sort(key=lambda r: r["run_no"])
        counts = Counter(r["output"]["stance"]["label"] for r in rs).most_common()
        tie = len(counts) > 1 and counts[0][1] == counts[1][1]
        label = "unclear" if tie else counts[0][0]
        rep = next((r for r in rs if r["output"]["stance"]["label"] == label), rs[0])
        out[sid] = {"label": label, "target": rep["output"]["stance"]["target"], "agreement": f"{counts[0][1]}/{len(rs)}",
                    "runs": rs, "labels": "".join(r["output"]["stance"]["label"][:2] for r in rs)}
    return out


coarse = lambda x: x if x in ("pro", "con") else "other"
ruled = lambda d: d["label"] if d["target"] == "bill" else "unclear"
data = [load(p) for p in paths]
stats = Counter()
rows = []
for n, sid in enumerate(ids, start=1):
    r = ref[n]
    if r["label"] == "data_error":
        continue
    stage = sample[sid]["stage"]
    for name, d in zip(names, data):
        if sid not in d:
            continue
        x = d[sid]
        for kind, lab in (("", x["label"]), ("rule_", ruled(x))):
            stats[(name, kind + "n")] += 1
            stats[(name, kind + "exact")] += lab == r["label"] or (r["label"] == "unclear" and lab == "neutral")
            stats[(name, kind + "coarse")] += coarse(lab) == coarse(r["label"])
            stats[(name, kind + "flip")] += {coarse(lab), coarse(r["label"])} == {"pro", "con"}
        stats[(name, stage, "n")] += 1
        stats[(name, stage, "coarse")] += coarse(x["label"]) == coarse(r["label"])
        is_proc = r["target"] == "procedure"
        stats[(name, "proc_ref")] += is_proc
        stats[(name, "proc_hit")] += is_proc and x["target"] == "procedure"
        stats[(name, "proc_false")] += not is_proc and x["target"] == "procedure"
    rows.append([n, stage, r["label"], r["target"]] + [
        (f"{d[sid]['label']}/{d[sid]['target']}" + (f" {d[sid]['labels']}" if len(d[sid]["runs"]) > 1 else "")) if sid in d else "-"
        for d in data])
for name in names:
    n = stats[(name, "n")]
    print(f"{name}: {n} speeches; label {stats[(name, 'exact')]}/{n} (unclear~neutral); pro/con/other {stats[(name, 'coarse')]}/{n}; "
          f"pro<->con flips {stats[(name, 'flip')]}")
    print(f"   with the rule target!=bill -> unclear: label {stats[(name, 'rule_exact')]}/{n}; pro/con/other {stats[(name, 'rule_coarse')]}/{n}; "
          f"flips {stats[(name, 'rule_flip')]}")
    print(f"   procedure: {stats[(name, 'proc_hit')]}/{stats[(name, 'proc_ref')]} of the reading's procedural speeches, "
          f"{stats[(name, 'proc_false')]} other speeches marked procedure")
    print("   by stage (pro/con/other): " + ", ".join(f"{st} {stats[(name, st, 'coarse')]}/{stats[(name, st, 'n')]}"
                                                    for st in ("R1", "R2", "CANCEL", "OTHER") if stats[(name, st, 'n')]))
print("n stage ref target " + " ".join(names))
for row in rows:
    print(*row)
for name, d in zip(names, data):
    vs = [r for sid, x in d.items() if sid in ids for r in x["runs"]]
    q = Counter((x["verification"], x["reason"]) for r in vs for x in r["quotes"])
    args = [a for r in vs for a in r["output"]["arguments"]]
    personal = sum(a["claim"].lower().startswith(("промов", "депутат", "автор", "доповідач")) or "вважає" in a["claim"].lower() for a in args)
    print(f"{name}: {len(vs)} runs; quotes {dict(q)}; personal claims (Промовець…, вважає) {personal}/{len(args)}; "
          f"targets {dict(Counter(r['output']['stance']['target'] for r in vs))}; labels {dict(Counter(r['output']['stance']['label'] for r in vs))}")
