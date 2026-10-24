"""How chairs announce agenda items: with a registration number, with a title only, or with neither.

Usage: python -I -X utf8 research/spikes/agenda_announcements.py data/parlamint
"""
import glob
import re
import sys
from collections import Counter

from lxml import etree

T = "{http://www.tei-c.org/ns/1.0}"
TRANSITION = re.compile(
    r"(переходимо до (розгляду|наступного)|наступн\w* (питання|законопроект|проект)"
    r"|до розгляду (питання|проекту|законопроекту)|розглядаємо (питання|проект|законопроект)"
    r"|питання порядку денного)",
    re.I,
)
REG_NUMBER = re.compile(r"(?:реєстр\w*\s+(?:номер\w*\s*)?|№\s*)(\d{3,5}(?:-[\dа-яієґА-ЯІЄҐ]+)?)", re.I)
TITLE = re.compile(r"проект\w*\s+(Закону|Постанови)", re.I)

counts = Counter()
for path in sorted(glob.glob(sys.argv[1] + "/20*/*.xml")):
    root = etree.parse(path).getroot()
    counts["vocal"] += sum(1 for _ in root.iter(T + "vocal"))
    for u in root.iter(T + "u"):
        if u.get("ana") != "#chair":
            continue
        for seg in u.iter(T + "seg"):
            text = "".join(seg.itertext())
            if not TRANSITION.search(text):
                continue
            counts["transition"] += 1
            if REG_NUMBER.search(text):
                counts["with_reg_number"] += 1
            elif TITLE.search(text):
                counts["title_only"] += 1
            else:
                counts["neither"] += 1
print(counts)
