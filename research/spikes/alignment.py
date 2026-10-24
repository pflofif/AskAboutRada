"""Spike: verify that ParlaMint-UA can be stitched to Rada open data deterministically.

Checks, for the overlap period of both sources:
  1. ParlaMint person <-> Rada deputy (rada_id) via photo id and full name + birth date
  2. transcript utterance <-> chronology speech event (time + "Surname I.P." key) -> agenda question
  3. "За-NNN" tallies in the transcript <-> chronology vote events
  4. end-to-end trace for bill 5599
  5. LLM workload (speech units) and 6. vote title taxonomy

Usage: python -I -X utf8 research/spikes/alignment.py data   (data/ contains parlamint/ and rada/)
"""
import bisect
import glob
import json
import os
import re
import sys
from collections import Counter, defaultdict
from datetime import datetime

from lxml import etree

DATA = sys.argv[1]
PM = os.path.join(DATA, "parlamint")
RD = os.path.join(DATA, "rada")
T = "{http://www.tei-c.org/ns/1.0}"
X = "{http://www.w3.org/XML/1998/namespace}id"
FIRST_DAY, LAST_DAY = "2019-08-29", "2023-11-10"


def norm(s: str) -> str:
    s = (s or "").lower().replace("’", "'").replace("ʼ", "'").replace("`", "'")
    return re.sub(r"[^a-zа-яіїєґ'\-]", "", s)


def short_key(surname: str, forename: str, patronym: str) -> str:
    return norm(surname) + "|" + norm(forename)[:1] + norm(patronym)[:1]


def key_from_short(name: str) -> str | None:
    # "Разумков Д.О." / "Климпуш-Цинцадзе І.О." / "Разумков Д. О."
    m = re.match(r"^\s*([^\s]+)\s+([^\s.]+)\.?\s*([^\s.]*)\.?\s*$", name or "")
    if not m:
        return None
    return norm(m.group(1)) + "|" + norm(m.group(2))[:1] + norm(m.group(3))[:1]


def load_json(path):
    raw = open(path, "rb").read()
    try:
        return json.loads(raw.decode("utf-8-sig"))
    except UnicodeDecodeError:
        return json.loads(raw.decode("cp1251"))


# ── 1. Persons: ParlaMint listPerson ↔ Rada mps09 ───────────────────────────
lp = etree.parse(os.path.join(PM, "ParlaMint-UA-listPerson.xml")).getroot()
pm_person = {}
for p in lp.iter(T + "person"):
    pid = p.get(X)
    pn = next((n for n in p.findall(T + "persName") if n.get("{http://www.w3.org/XML/1998/namespace}lang") != "uk-Latn"), None)
    fore = pat = sur = ""
    if pn is not None:
        fore = (pn.findtext(T + "forename") or "").strip()
        for s in pn.findall(T + "surname"):
            if s.get("type") == "patronym":
                pat = (s.text or "").strip()
            else:
                sur = (s.text or "").strip()
    birth = p.find(T + "birth")
    photos = [g.get("url") for g in p.iter(T + "graphic") if g.get("url")]
    pm_person[pid] = {
        "full": f"{sur} {fore} {pat}".strip(),
        "short_key": short_key(sur, fore, pat),
        "birth": birth.get("when")[:10] if birth is not None and birth.get("when") else None,
        "photo_ids9": {m.group(1) for u in photos if (m := re.search(r"dep_img9/([^/.]+)\.", u))},
    }

mps = load_json(os.path.join(RD, "mps/mps09-data-json/mps09-data.json"))
by_photo = {m["photo_id"]: m for m in mps if m.get("photo_id")}
by_name_birth = {(norm(m["full_name"]), m.get("birthday")): m for m in mps}
link = {}  # parlamint id -> (rada_id, method)
conflicts = 0
for pid, p in pm_person.items():
    via_photo = {by_photo[x]["rada_id"] for x in p["photo_ids9"] if x in by_photo}
    nb = by_name_birth.get((norm(p["full"]), p["birth"]))
    via_nb = {nb["rada_id"]} if nb else set()
    if via_photo and via_nb and via_photo != via_nb:
        conflicts += 1
    if via_photo or via_nb:
        rid = next(iter(via_photo or via_nb))
        method = "photo+name_birth" if via_photo and via_nb else ("photo" if via_photo else "name_birth")
        link[pid] = (rid, method)
linked_rada = {v[0] for v in link.values()}
print("=== 1. PERSON LINKING (ParlaMint ↔ mps09)")
print(f"mps09 deputies: {len(mps)}; linked to a ParlaMint person: {len(linked_rada)}; conflicts photo vs name+birth: {conflicts}")
print("methods:", Counter(m for _, m in link.values()))
unlinked = [m["full_name"] for m in mps if m["rada_id"] not in linked_rada]
print("unlinked mps09 sample:", unlinked[:10])

# ── Rada chronology and agenda ──────────────────────────────────────────────
agenda_q = {}
for day in load_json(os.path.join(RD, "ppz/dict/agendas_9_skl-json/agendas_9_skl.json"))["agenda"]:
    for q in day["question"]:
        agenda_q[str(q["id_question"])] = q

chron_speech = defaultdict(list)   # date -> [(dt, key, id_question)]
chron_votes = defaultdict(list)    # date -> [(dt, for, id_event, id_question, name)]
vote_detail = {}                   # id_event -> event dict
for path in glob.glob(os.path.join(RD, "ppz/chron-json/*.json")):
    d = load_json(path)
    date = datetime.strptime(d["date_agenda"], "%d.%m.%Y").date().isoformat()
    if not (FIRST_DAY <= date <= LAST_DAY):
        continue
    for q in d.get("question", []):
        for ev in q.get("event_question", []):
            dt = datetime.strptime(ev["date_event"], "%d.%m.%Y %H:%M:%S")
            if ev["type_event"] == 8:
                chron_speech[date].append((dt, key_from_short(ev["name_event"]), str(q["id_question"]), ev["name_event"]))
            elif ev["type_event"] == 0:
                for r in ev.get("result_event", []):
                    if r.get("id_event") != "":
                        chron_votes[date].append((dt, r.get("for"), r["id_event"], str(q["id_question"]), ev["name_event"]))
                        vote_detail[r["id_event"]] = {**r, "name": ev["name_event"], "dt": dt, "id_question": str(q["id_question"])}
for v in chron_speech.values():
    v.sort()
for v in chron_votes.values():
    v.sort()

# ── 2./3. Walk ParlaMint transcripts in the overlap period ──────────────────
TALLY = re.compile(r"^\s*За\s*[-–—]\s*(\d+)")
stats = Counter()
deltas = []
utt_rows = []  # (date, file, u id, who, ana, id_question, matched directly)
words_by_u = Counter()
for f in sorted(glob.glob(os.path.join(PM, "20*", "*.xml"))):
    date = re.search(r"(\d{4}-\d{2}-\d{2})", f).group(1)
    if not (FIRST_DAY <= date <= LAST_DAY):
        continue
    stats["files"] += 1
    speeches = chron_speech.get(date, [])
    votes = chron_votes.get(date, [])
    if not speeches:
        stats["files_without_chronology"] += 1
    last_time = None
    current_q = None
    for el in etree.parse(f).getroot().iter(T + "time", T + "u", T + "seg"):
        if el.tag == T + "time":
            last_time = datetime.fromisoformat(el.get("when"))
            continue
        if el.tag == T + "seg":
            words_by_u[el.getparent().get(X)] += len("".join(el.itertext()).split())
            m = TALLY.match("".join(el.itertext()))
            if m:
                stats["tally_segs"] += 1
                n = int(m.group(1))
                cands = [v for v in votes if v[1] == n and last_time and abs((v[0] - last_time).total_seconds()) <= 300]
                if len(cands) == 1:
                    stats["tally_unique_match"] += 1
                elif len(cands) > 1:
                    stats["tally_multi_match"] += 1
                else:
                    stats["tally_no_match"] += 1
            continue
        # <u>
        who = (el.get("who") or "").lstrip("#")
        ana = el.get("ana")
        stats["u"] += 1
        stats["u_" + ana] += 1
        p = pm_person.get(who)
        key = p["short_key"] if p else None
        matched = None
        if last_time and key and speeches:
            times = [s[0] for s in speeches]
            i = bisect.bisect_left(times, last_time)
            window = [s for s in speeches[max(0, i - 40): i + 40] if s[1] == key and abs((s[0] - last_time).total_seconds()) <= 180]
            if window:
                matched = min(window, key=lambda s: abs((s[0] - last_time).total_seconds()))
                deltas.append((matched[0] - last_time).total_seconds())
        if matched:
            stats["u_matched_" + ana] += 1
            current_q = matched[2]
        if current_q:
            stats["u_assigned_" + ana] += 1
        utt_rows.append((date, f, el.get(X), who, ana, current_q, bool(matched)))

print("\n=== 2. TRANSCRIPT ↔ CHRONOLOGY SPEECH EVENTS")
print(f"ParlaMint files in overlap: {stats['files']}, without chronology day: {stats['files_without_chronology']}")
for a in ("#regular", "#chair", "#guest"):
    tot = stats["u_" + a]
    print(f"  {a}: {tot} utterances, matched directly {stats['u_matched_' + a]} ({stats['u_matched_' + a] / max(tot, 1):.1%}), "
          f"assigned to a question after forward-fill {stats['u_assigned_' + a]} ({stats['u_assigned_' + a] / max(tot, 1):.1%})")
if deltas:
    ad = sorted(abs(x) for x in deltas)
    print(f"  |time delta| seconds: median {ad[len(ad) // 2]:.0f}, p90 {ad[int(len(ad) * .9)]:.0f}, max {ad[-1]:.0f}")

print("\n=== 3. TALLY 'За-NNN' ↔ CHRONOLOGY VOTE EVENTS (same day, ±300 s, same 'for')")
t = stats["tally_segs"]
print(f"  tally segments {t}: unique match {stats['tally_unique_match']} ({stats['tally_unique_match'] / max(t, 1):.1%}), "
      f"ambiguous {stats['tally_multi_match']}, no match {stats['tally_no_match']}")

# ── 4. End-to-end trace for bill 5599 ───────────────────────────────────────
print("\n=== 4. BILL 5599 TRACE")
qs = {qid: q for qid, q in agenda_q.items() if str(q.get("number_question", "")).startswith("5599")}
rada_name = {m["rada_id"]: m["full_name"] for m in mps}
pm_by_rada = {rid: pid for pid, (rid, _) in link.items()}
for qid, q in sorted(qs.items()):
    print(f"\n-- question {qid} №{q['number_question']} init={q['init_question']}: {q['name_question'][:110]}")
    for r in q.get("reporter_question", []):
        print(f"   reporter {r['type_reporter']}: {r['name_reporter'].strip()} ({r['who_reporter']})")
    speakers = Counter((r[3], r[4]) for r in utt_rows if r[5] == qid)
    regular = [(w, a, n) for (w, a), n in speakers.items() if a == "#regular"]
    print(f"   transcript utterances assigned: {sum(speakers.values())}; distinct regular speakers: {len(regular)}")
    for w, a, n in sorted(regular, key=lambda x: -x[2])[:12]:
        print(f"     {pm_person.get(w, {}).get('full', w)} ({n} utt.)")
    for ev in sorted((v for v in vote_detail.values() if v["id_question"] == qid), key=lambda v: v["dt"]):
        print(f"   VOTE {ev['dt']:%Y-%m-%d %H:%M} id={ev['id_event']} for={ev['for']} against={ev['against']} :: {ev['name'][:120]}")

# ── 5. Workload and vote taxonomy ───────────────────────────────────────────
print("\n=== 5. WORKLOAD (overlap period)")
units = defaultdict(int)
for date, f, uid, who, ana, q, m in utt_rows:
    if ana == "#regular" and q:
        units[(q, who)] += words_by_u[uid]
bill_units = {k: v for k, v in units.items() if str(agenda_q.get(k[0], {}).get("number_question", "0")) not in ("0", "")}
ws = sorted(units.values())
print(f"speech units (question x regular speaker): {len(units)}; on questions with a bill number: {len(bill_units)}")
print(f"words per unit: median {ws[len(ws)//2]}, p90 {ws[int(len(ws)*.9)]}, total {sum(ws)}")
qs_overlap = {q for (q, _) in units}
print(f"questions with >=1 regular speaker: {len(qs_overlap)}; with bill number: {len({k[0] for k in bill_units})}")
print("\n=== 6. VOTE EVENT TITLES (overlap period)")
pat = Counter()
for v in vote_detail.values():
    t = re.sub(r"^Поіменне голосування\s+(про|щодо)\s+", "", v["name"]).lower()
    t = re.sub(r"\s+", " ", t)
    pat[" ".join(t.split()[:5])] += 1
print("vote events:", len(vote_detail))
for k, n in pat.most_common(45):
    print(f"  {n:6d}  {k}")
