"""Build the test fixtures from the real data in data/.

Two plenary days around bill 5599: 2021-07-01 (first reading) and 2021-09-23 (second reading),
both ParlaMint sittings of each day, the matching chronology days and the dictionary subsets they
reference. The layout mirrors data/, so the pipeline can run with `--data tests/fixtures`.

Usage (from the repo root): python -I -X utf8 tests/fixtures/make_fixtures.py data tests/fixtures
"""
import csv
import io
import json
import re
import shutil
import sys
from pathlib import Path

from lxml import etree

SRC, DST = Path(sys.argv[1]), Path(sys.argv[2])
DAYS = {"2021-07-01": "01072021", "2021-09-23": "23092021"}
FAMILY = "5599"
# Roll-call results are kept only for these votes: inclusion in the agenda and "за основу" (R1),
# one amendment and the final vote (R2). Other votes keep their tallies.
KEEP_RESULTS = {14271, 14273, 15527, 15540}

TEI = "{http://www.tei-c.org/ns/1.0}"
XML_ID = "{http://www.w3.org/XML/1998/namespace}id"


def load_json(path: Path):
    raw = path.read_bytes()
    try:
        return json.loads(raw.decode("utf-8-sig"))
    except UnicodeDecodeError:
        return json.loads(raw.decode("cp1251"))


def dump_json(obj, path: Path):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(obj, ensure_ascii=False, indent=1), encoding="utf-8")


def family_of(number) -> str:
    return re.match(r"\d+", str(number)).group(0) if re.match(r"\d+", str(number)) else ""


# ── ParlaMint: sittings as-is, listPerson / listOrg reduced to what they reference ──
speakers = set()
for day in DAYS:
    for sitting in sorted((SRC / "parlamint" / day[:4]).glob(f"ParlaMint-UA_{day}-m*.xml")):
        target = DST / "parlamint" / day[:4] / sitting.name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(sitting, target)
        for u in etree.parse(str(sitting)).getroot().iter(TEI + "u"):
            speakers.add((u.get("who") or "").lstrip("#"))

persons = etree.parse(str(SRC / "parlamint" / "ParlaMint-UA-listPerson.xml"))
orgs_used = {"ВРУ", "GOV.UA"}
for person in list(persons.getroot().iter(TEI + "person")):
    if person.get(XML_ID) not in speakers:
        person.getparent().remove(person)
    else:
        orgs_used |= {(a.get("ref") or "").lstrip("#") for a in person.iter(TEI + "affiliation")}
persons.write(str(DST / "parlamint" / "ParlaMint-UA-listPerson.xml"), encoding="UTF-8", xml_declaration=True)

orgs = etree.parse(str(SRC / "parlamint" / "ParlaMint-UA-listOrg.xml"))
for org in list(orgs.getroot().iter(TEI + "org")):
    if org.get(XML_ID) not in orgs_used:
        org.getparent().remove(org)
for relation in list(orgs.getroot().iter(TEI + "relation")):
    refs = " ".join(relation.get(a) or "" for a in ("mutual", "active", "passive")).replace("#", "").split()
    if not refs or any(r not in orgs_used for r in refs):
        relation.getparent().remove(relation)
orgs.write(str(DST / "parlamint" / "ParlaMint-UA-listOrg.xml"), encoding="UTF-8", xml_declaration=True)

# ── Rada: chronology days, roll-call results only for KEEP_RESULTS ──────────────
questions_seen = set()
for day, file_day in DAYS.items():
    chron = load_json(SRC / "rada" / "ppz" / "chron-json" / f"{file_day}.json")
    for question in chron["question"]:
        questions_seen.add(str(question["id_question"]))
        for event in question["event_question"]:
            for result in event.get("result_event", []):
                if result.get("id_event") not in KEEP_RESULTS:
                    result["result_by_name"] = []
    dump_json(chron, DST / "rada" / "ppz" / "chron-json" / f"{file_day}.json")

agenda = load_json(SRC / "rada" / "ppz" / "dict" / "agendas_9_skl-json" / "agendas_9_skl.json")
kept_days = []
numbers = set()
for agenda_day in agenda["agenda"]:
    questions = [
        q for q in agenda_day["question"]
        if str(q["id_question"]) in questions_seen or family_of(q["number_question"]) == FAMILY
    ]
    if questions:
        kept_days.append({**agenda_day, "question": questions})
        numbers |= {str(q["number_question"]) for q in questions}
dump_json({"agenda": kept_days}, DST / "rada" / "ppz" / "dict" / "agendas_9_skl-json" / "agendas_9_skl.json")

for name in ("factions.json", "mps.json"):
    target = DST / "rada" / "ppz" / "dict" / name
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(SRC / "rada" / "ppz" / "dict" / name, target)
mps09 = DST / "rada" / "mps" / "mps09-data-json" / "mps09-data.json"
mps09.parent.mkdir(parents=True, exist_ok=True)
shutil.copyfile(SRC / "rada" / "mps" / "mps09-data-json" / "mps09-data.json", mps09)
shutil.copyfile(SRC / "rada" / "mps" / "mps-trans_fr.csv", DST / "rada" / "mps" / "mps-trans_fr.csv")

bills = [
    b for b in load_json(SRC / "rada" / "zpr" / "bills_main-skl9-json" / "bills_main-skl9.json")
    if str(b["number"]) in numbers or family_of(b["number"]) == FAMILY
]
dump_json(bills, DST / "rada" / "zpr" / "bills_main-skl9-json" / "bills_main-skl9.json")

bill_ids = {str(b["bill_id"]) for b in bills}
passings_src = (SRC / "rada" / "zpr" / "bills_passings-skl9" / "bills_passings-skl9.csv").read_text(encoding="utf-8-sig")
reader = csv.DictReader(io.StringIO(passings_src))
out = io.StringIO()
writer = csv.DictWriter(out, fieldnames=reader.fieldnames, lineterminator="\n")
writer.writeheader()
writer.writerows(row for row in reader if row["bill_id"] in bill_ids)
passings = DST / "rada" / "zpr" / "bills_passings-skl9" / "bills_passings-skl9.csv"
passings.parent.mkdir(parents=True, exist_ok=True)
passings.write_text(out.getvalue(), encoding="utf-8")

print(f"speakers {len(speakers)}, orgs {len(orgs_used)}, agenda days {len(kept_days)}, bills {len(bills)}")
