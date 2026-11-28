"""Spike: how a local model reads speeches before Rada.Analysis exists (M3 planning).

For a sample of speeches exported from the database (JSON, see m3_sample.sql) it:
  1. masks the speaker's own name and faction names (map back to the original offsets);
  2. asks a local Ollama model for stance + up to 3 arguments with verbatim quotes (prompt drafts 1 to 8;
     prompt v1 is draft 6: draft 1 with the claim, procedure and irony edits; draft 7 adds the quote edit;
     draft 8 is draft 6 with a claim edit that does not tie the claim to the quoted paragraph),
     with a JSON schema as structured output and one repair attempt on invalid output;
  3. verifies every quote as docs/en/algorithms.md §8: exact / snapped (word-level Smith-Waterman >= 0.90,
     length ratio 0.8-1.25) / rejected;
  4. writes one JSON line per call and prints throughput, validity, labels and quote statistics.

Standard library only: Ollama over HTTP on localhost.

Usage: python -I -X utf8 research/spikes/m3_local_llm.py sample.json out.jsonl
         [--prompt draft1|…|draft8] [--model qwen3:8b] [--runs 1] [--temperature 0] [--think]
         [--limit N] [--group family-5599] [--ids ids.txt]
       python -I -X utf8 research/spikes/m3_local_llm.py --summary out.jsonl
"""
import argparse
import hashlib
import json
import re
import sys
import time
import unicodedata
import urllib.request
from collections import Counter

OLLAMA = "http://localhost:11434/api/chat"
PROMPT_VERSION = "1.0.0-draft"

SYSTEM = """Ти читаєш одну промову у Верховній Раді України і відповідаєш JSON за заданою схемою.

Завдання: виписати до трьох головних аргументів промовця з дослівними цитатами і визначити його позицію щодо предмета розгляду.

Правила:
1. Спирайся лише на текст промови. Не використовуй знань про людей, партії чи подальшу долю законопроєкту. Ім'я промовця і назви фракцій приховано позначками [ПРОМОВЕЦЬ] і [ФРАКЦІЯ].
2. Аргументи (arguments) — від 0 до 3 найважливіших тверджень промовця по суті предмета розгляду:
   - claim: до 200 символів, українською, своїми словами, нейтрально, без оцінок промовця;
   - polarity: pro — на користь ухвалення предмета розгляду, con — проти, neutral — ні те, ні інше;
   - quote.paragraph: номер абзацу, з якого цитата (p1, p2, …);
   - quote.text: ДОСЛІВНИЙ фрагмент цього абзацу від 4 до 40 слів — скопіюй символ у символ, без змін, перекладу, скорочень і без «…» всередині.
   Якщо аргументів по суті немає (подяка, процедура, запитання) — поверни порожній список.
3. Позиція (stance) — щодо предмета розгляду, названого нижче:
   - rationale: до 300 символів, українською, лише з того, що сказано;
   - evidence: номери абзаців, на яких ґрунтується позиція;
   - target: bill — промова про предмет розгляду; procedure — лише про процедуру чи регламент; other_bill — по суті про інший законопроєкт чи іншу тему;
   - label: pro — закликає підтримати; con — закликає не підтримувати, відхилити, повернути; conditional — підтримує за умови (наприклад, «за основу, якщо до другого читання…»); neutral — пояснює чи інформує без підтримки чи заперечення; unclear — з тексту не визначити.
   Якщо сумніваєшся — unclear. Не вгадуй.
4. Не приписуй промовцю мотивів і не оцінюй його."""

SCHEMA = {
    "type": "object",
    "properties": {
        "arguments": {
            "type": "array",
            "maxItems": 3,
            "items": {
                "type": "object",
                "properties": {
                    "claim": {"type": "string"},
                    "polarity": {"type": "string", "enum": ["pro", "con", "neutral"]},
                    "quote": {
                        "type": "object",
                        "properties": {"paragraph": {"type": "string"}, "text": {"type": "string"}},
                        "required": ["paragraph", "text"],
                    },
                },
                "required": ["claim", "polarity", "quote"],
            },
        },
        "stance": {
            "type": "object",
            "properties": {
                "rationale": {"type": "string"},
                "evidence": {"type": "array", "items": {"type": "string"}},
                "target": {"type": "string", "enum": ["bill", "procedure", "other_bill"]},
                "label": {"type": "string", "enum": ["pro", "con", "conditional", "neutral", "unclear"]},
            },
            "required": ["rationale", "evidence", "target", "label"],
        },
    },
    "required": ["arguments", "stance"],
}

# Draft 2: the fixes the first measurement asked for (docs/en/plans/m3-speech-analysis.md, section 1): the stance
# is about a named "предмет позиції" (for a cancelling resolution, the law itself), claims are impersonal and
# only what was said, irony is not a demand, and unclear is a normal answer.
SYSTEM_DRAFT2 = """Ти читаєш одну промову у Верховній Раді України і відповідаєш JSON за заданою схемою.

Завдання: виписати до трьох головних аргументів промовця з дослівними цитатами і визначити його позицію щодо предмета позиції, названого в запиті.

Правила:
1. Спирайся лише на текст промови. Не використовуй знань про людей, партії чи подальшу долю законопроєкту. Ім'я промовця і назви фракцій приховано позначками [ПРОМОВЕЦЬ] і [ФРАКЦІЯ].
2. Аргументи (arguments) — від 0 до 3 найважливіших тверджень промовця по суті:
   - claim: до 200 символів, українською, безособово — саме твердження, без слів «промовець», «депутат», «вважає», без оцінок; лише те, що сказано в абзаці з цитатою, нічого не додавай;
   - polarity: pro — на користь предмета позиції, con — проти нього, neutral — ні те, ні інше;
   - quote.paragraph: номер абзацу, з якого цитата (p1, p2, …);
   - quote.text: ДОСЛІВНИЙ фрагмент цього абзацу від 4 до 40 слів — скопіюй символ у символ, без змін, перекладу, скорочень і без «…» всередині.
   Іронію, сарказм і риторичні пропозиції не переказуй як справжні вимоги: передай, що промовець насправді стверджує.
   Якщо аргументів по суті немає (подяка, процедура, запитання) — поверни порожній список.
3. Позиція (stance) — щодо предмета позиції:
   - rationale: до 300 символів, українською, лише з того, що сказано;
   - evidence: номери абзаців, на яких ґрунтується позиція;
   - target: subject — промова про предмет позиції; procedure — лише про процедуру чи регламент; other_bill — по суті про інший законопроєкт чи іншу тему;
   - label: pro — закликає підтримати предмет позиції або захищає його; con — закликає не підтримувати, відхилити чи повернути або прямо виступає проти; conditional — підтримує за умови (наприклад, «за основу, якщо до другого читання…»); neutral — доповідає, пояснює чи інформує без власної підтримки чи заперечення; unclear — з тексту не можна визначити.
   unclear — нормальна відповідь, якщо промова ні закликає підтримати, ні закликає відхилити. Не вгадуй.
4. Не приписуй промовцю мотивів і не оцінюй його."""

# Drafts 3+: draft 1 plus one edit at a time, each measured on the quick test (docs/en/plans/m3-implementation.md,
# stage A). An edit is a list of (old, new) replacements in the draft 1 system prompt and, for "cancel", a different
# user message; the texts of drafts 1 and 2 stay as they are, because their hashes are cited in the design.
SYSTEM_DRAFT1 = SYSTEM
CLAIM_DRAFT1 = "   - claim: до 200 символів, українською, своїми словами, нейтрально, без оцінок промовця;"
TARGET_DRAFT1 = ("   - target: bill — промова про предмет розгляду; procedure — лише про процедуру чи регламент; "
                 "other_bill — по суті про інший законопроєкт чи іншу тему;")
EDITS = {
    # 1. The claim style of draft 2: impersonal, only what the quoted paragraph says.
    "claim": [(CLAIM_DRAFT1,
               "   - claim: до 200 символів, українською, безособово — саме твердження, без слів «промовець», «депутат», "
               "«вважає», без оцінок; лише те, що сказано в абзаці з цитатою, нічого не додавай;")],
    # 2. What a procedural speech looks like: the model marked 1 of 6 of them as procedure.
    "procedure": [(TARGET_DRAFT1,
                   "   - target: bill — промова про зміст предмета розгляду; procedure — промова здебільшого про те, як "
                   "розглядати, а не про зміст: дотримання Регламенту, порядок і спосіб розгляду (скорочена процедура, "
                   "розгляд поправок, стаття Регламенту), зміна порядку денного, дії чи відсторонення головуючого, право "
                   "на виступ, прохання поставити щось на голосування чи оголосити перерву; other_bill — по суті про "
                   "інший законопроєкт чи іншу тему;")],
    # 3. A resolution cancelling the adoption of a law: the stance is about the law (see user_message_cancel).
    "cancel": [("   Якщо сумніваєшся — unclear. Не вгадуй.",
                "   Якщо в запиті названо предмет позиції, позиція — щодо нього.\n"
                "   Якщо сумніваєшся — unclear. Не вгадуй.")],
    # 4. Irony and rhetorical proposals are not demands.
    "irony": [("   Якщо аргументів по суті немає (подяка, процедура, запитання) — поверни порожній список.",
               "   Іронію, сарказм і риторичні пропозиції не переказуй як справжні вимоги: передай, що промовець "
               "насправді стверджує.\n"
               "   Якщо аргументів по суті немає (подяка, процедура, запитання) — поверни порожній список.")],
    # 5. After edit 1 the model trims quotes to fit the claim: words left out inside, so short quotes miss the
    #    0.90 similarity (not_found 2 -> 9 on the 92 speeches).
    "quote": [("   - quote.text: ДОСЛІВНИЙ фрагмент цього абзацу від 4 до 40 слів — скопіюй символ у символ, без змін, "
               "перекладу, скорочень і без «…» всередині.",
               "   - quote.text: ДОСЛІВНИЙ суцільний фрагмент цього абзацу від 4 до 40 слів — скопіюй символ у символ, "
               "не пропускаючи слів усередині, і не підганяй його під claim; без змін, перекладу, скорочень і без «…» всередині.")],
    # 6. Edit 1 without "only what the quoted paragraph says": that phrase seems to tie the quote to the claim.
    #    The impersonal style stays.
    "claim_free": [(CLAIM_DRAFT1,
                    "   - claim: до 200 символів, українською, безособово — саме твердження, без слів «промовець», «депутат», "
                    "«вважає», без оцінок; нічого не додавай;")],
}
DRAFTS = {
    "draft3": ["claim"],
    "draft4": ["claim", "procedure"],
    "draft5": ["claim", "procedure", "cancel"],
    "draft6": ["claim", "procedure", "irony"],
    "draft7": ["claim", "procedure", "irony", "quote"],
    "draft8": ["claim_free", "procedure", "irony"],
}


def system_with(edits):
    text = SYSTEM_DRAFT1
    for edit in edits:
        for old, new in EDITS[edit]:
            assert text.count(old) == 1, f"edit {edit}: the text to replace is not in the prompt"
            text = text.replace(old, new)
    return text


STAGES = {
    "R1": "перше читання", "R1W": "за основу та в цілому", "R2": "друге читання", "REPEAT": "повторне читання",
    "CANCEL": "постанова про скасування рішення", "REJECT": "відхилення чи повернення", "ADOPTION": "ухвалення",
    "OTHER": "розгляд",
}
TYPES = {
    "discussion": "обговорення", "amendment": "виступ щодо поправки", "report": "доповідь", "co_report": "співдоповідь",
    "vote_motive": "з мотивів голосування", "faction_statement": "виступ від фракції чи групи",
}

# ── Masking ────────────────────────────────────────────────────────────────────

QUOTED = r"[\"«„“”]\s*{}\s*[\"»“”]"
FACTION_NAMES = [
    r"слуг\w* народу", r"опозиційн\w* платформ\w*\s*[-–—]?\s*за життя", r"європейськ\w* солідарн\w*",
    r"платформ\w* за життя та мир", r"відновлення україни", r"партія\s*[\"«„“]?\s*за майбутнє", r"за майбутнє",
    r"батьківщин\w*", r"голос", r"довір\w*",
]
FACTION = re.compile(
    "|".join([QUOTED.format(n) for n in FACTION_NAMES]
             + [r"(?<=фракці\w\s)" + n for n in FACTION_NAMES[:3]]
             + [r"\bслуг\w* народу\b", r"\bопзж\b"]),
    re.IGNORECASE)


def speaker_pattern(names):
    parts = set()
    for n in names or []:
        for word in (n["surname"], n["forename"]):
            if len(word) >= 4:
                stem = word[:-1] if len(word) >= 6 and word[-1] in "аяоийіь" else word
                parts.add(re.escape(stem) + r"\w{0,3}")
    return re.compile(r"\b(?:" + "|".join(sorted(parts, key=len, reverse=True)) + r")\b", re.IGNORECASE) if parts else None


def mask(text, speaker):
    """Masked text and the replaced spans (masked_start, masked_end, orig_start, orig_end)."""
    spans = [(m.start(), m.end(), "[ФРАКЦІЯ]") for m in FACTION.finditer(text)]
    if speaker:
        spans += [(m.start(), m.end(), "[ПРОМОВЕЦЬ]") for m in speaker.finditer(text)
                  if not any(s <= m.start() < e for s, e, _ in spans)]
    spans.sort()
    out, mapping, pos, shift = [], [], 0, 0
    for s, e, tag in spans:
        if s < pos:
            continue
        out.append(text[pos:s])
        ms = s + shift
        out.append(tag)
        mapping.append((ms, ms + len(tag), s, e))
        shift += len(tag) - (e - s)
        pos = e
    out.append(text[pos:])
    # A run of the same tag ("[ПРОМОВЕЦЬ] [ПРОМОВЕЦЬ]") stays as it is: the model sees one name per tag.
    return "".join(out), mapping


def to_original(pos, mapping, end=False):
    shift = 0
    for ms, me, os_, oe in mapping:
        if pos < ms or (end and pos == ms):
            break
        if pos < me or (end and pos == me):
            return oe if end else os_
        shift = oe - me
    return pos + shift


# ── Quote verification (docs/en/algorithms.md §8) ───────────────────────────────────────────

APOSTROPHES = str.maketrans({"’": "'", "ʼ": "'", "`": "'", "‘": "'", "«": '"', "»": '"', "„": '"', "“": '"', "”": '"',
                             "–": "-", "—": "-"})
HOMOGLYPHS = str.maketrans("aceiopxy", "асеіорху")
CYRILLIC = re.compile("[а-яіїєґ]")
WORD = re.compile(r"[\w'-]+")


def normalize(text):
    """Normalized text and, for each of its characters, the index in the original."""
    out, where = [], []
    for i, ch in enumerate(unicodedata.normalize("NFC", text)):
        ch = ch.lower().translate(APOSTROPHES)
        if ch.isspace():
            if out and out[-1] == " ":
                continue
            ch = " "
        out.append(ch)
        where.append(i)
    # The transcripts spell "проект" until late 2023; a model may write "проєкт". Same length, same map.
    s = "".join(out).replace("проєкт", "проект")
    # Latin look-alikes inside Cyrillic words ("частina"), in model output and in transcripts alike.
    s = WORD.sub(lambda m: m.group().translate(HOMOGLYPHS) if CYRILLIC.search(m.group()) else m.group(), s)
    lead = len(s) - len(s.lstrip(" .,;:!?…-\"'"))
    trail = len(s.rstrip(" .,;:!?…-\"'"))
    return s[lead:trail], where[lead:trail]


def words_with_spans(text):
    return [(m.group().strip("'-"), m.start(), m.end()) for m in WORD.finditer(text) if m.group().strip("'-")]


def smith_waterman(q, p):
    """Best local alignment of word lists: (matches, start, end) in p."""
    best, best_cell = 0, None
    rows = [[0] * (len(p) + 1) for _ in range(len(q) + 1)]
    for i in range(1, len(q) + 1):
        for j in range(1, len(p) + 1):
            score = max(0, rows[i - 1][j - 1] + (2 if q[i - 1] == p[j - 1] else -1), rows[i - 1][j] - 1, rows[i][j - 1] - 1)
            rows[i][j] = score
            if score > best:
                best, best_cell = score, (i, j)
    if not best_cell:
        return 0, 0, 0
    i, j = best_cell
    matches, end = 0, j
    while i > 0 and j > 0 and rows[i][j] > 0:
        if q[i - 1] == p[j - 1] and rows[i][j] == rows[i - 1][j - 1] + 2:
            matches += 1
            i, j = i - 1, j - 1
        elif rows[i][j] == rows[i - 1][j] - 1:
            i -= 1
        elif rows[i][j] == rows[i][j - 1] - 1:
            j -= 1
        else:
            i, j = i - 1, j - 1
    return matches, j, end


def verify(quote, paragraph_masked, mapping, paragraph_original):
    """(verification, reason, original text of the quote or None)."""
    if not quote or not quote.strip():
        return "rejected", "empty", None
    nq, _ = normalize(quote)
    qwords = [w for w, _, _ in words_with_spans(nq)]
    if len(qwords) < 4:
        return "rejected", "too_short", None
    npar, where = normalize(paragraph_masked)
    at = npar.find(nq)
    if at >= 0:
        s, e = where[at], where[at + len(nq) - 1] + 1
        original = paragraph_original[to_original(s, mapping):to_original(e, mapping, end=True)]
        if len(original) <= 300:
            return "exact", "", original
        # Verbatim but long: keep it verbatim up to the last sentence end within 300 characters.
        cut = max(original.rfind(mark, 0, 300) for mark in ".!?…")
        if cut > 0 and len(WORD.findall(original[:cut + 1])) >= 4:
            return "exact", "trimmed", original[:cut + 1]
        return "rejected", "too_long", None
    if len(quote) > 300:
        return "rejected", "too_long", None
    pwords = words_with_spans(npar)
    matches, js, je = smith_waterman(qwords, [w for w, _, _ in pwords])
    span = je - js
    if span and matches / max(len(qwords), span) >= 0.90 and 0.8 <= span / len(qwords) <= 1.25:
        s, e = where[pwords[js][1]], where[pwords[je - 1][2] - 1] + 1
        return "snapped", "", paragraph_original[to_original(s, mapping):to_original(e, mapping, end=True)]
    return "rejected", ("ellipsis" if "..." in quote or "…" in quote else "not_found"), None


# ── Model call ─────────────────────────────────────────────────────────────────

def user_message(speech, masked):
    item = f"№ {speech['number'] or speech['family_key']} — {speech['title']}"
    lines = [f"Предмет розгляду: {item}", f"Етап: {STAGES.get(speech['stage'], speech['stage'])}",
             f"Тип виступу: {TYPES.get(speech['speech_type'], speech['speech_type'])}"]
    if speech.get("amendment_no"):
        lines[0] = f"Предмет розгляду: поправка № {speech['amendment_no']} до законопроєкту {item}"
    lines.append("")
    lines.append("Промова:")
    lines += [f"[p{i + 1}] {text}" for i, (text, _) in enumerate(masked)]
    return "\n".join(lines)


def user_message_draft2(speech, masked):
    number = speech["number"] or speech["family_key"]
    stage = STAGES.get(speech["stage"], speech["stage"])
    lines = [f"Предмет розгляду: № {number} — {speech['title']}", f"Етап: {stage}",
             f"Тип виступу: {TYPES.get(speech['speech_type'], speech['speech_type'])}"]
    if speech.get("amendment_no"):
        lines.append(f"Предмет позиції: поправка № {speech['amendment_no']} до законопроєкту № {number}. "
                     "pro — за прийняття поправки, con — проти поправки.")
    elif speech["stage"] == "CANCEL":
        law = speech["family_key"]
        lines.append(f"Предмет позиції: сам закон № {law}, а не постанова про скасування рішення. "
                     "pro — захищає закон (проти скасування рішення), con — проти закону (за скасування рішення).")
    else:
        lines.append(f"Предмет позиції: законопроєкт № {number} на етапі «{stage}».")
    lines += ["", "Промова:"] + [f"[p{i + 1}] {text}" for i, (text, _) in enumerate(masked)]
    return "\n".join(lines)


def user_message_cancel(speech, masked):
    """Draft 1's message; for a cancelling resolution it also names the law as the subject of the stance."""
    message = user_message(speech, masked)
    if speech["stage"] != "CANCEL":
        return message
    head, sep, rest = message.partition("\n")
    return f"{head}\nПредмет позиції: закон № {speech['family_key']}.{sep}{rest}"


def select_prompt(name):
    """Draft 1 stays reproducible for the first measurement; draft 2 is its revision; drafts 3+ are draft 1 plus edits."""
    global SYSTEM, PROMPT_VERSION, TARGETS, USER_MESSAGE, PROMPT_HASH
    if name == "draft2":
        SYSTEM, PROMPT_VERSION, TARGETS, USER_MESSAGE = SYSTEM_DRAFT2, "1.0.0-draft2", ["subject", "procedure", "other_bill"], user_message_draft2
    elif name in DRAFTS:
        edits = DRAFTS[name]
        SYSTEM, PROMPT_VERSION, TARGETS = system_with(edits), f"1.0.0-{name}", ["bill", "procedure", "other_bill"]
        USER_MESSAGE = user_message_cancel if "cancel" in edits else user_message
    else:
        SYSTEM, PROMPT_VERSION, TARGETS, USER_MESSAGE = SYSTEM_DRAFT1, "1.0.0-draft", ["bill", "procedure", "other_bill"], user_message
    SCHEMA["properties"]["stance"]["properties"]["target"]["enum"] = TARGETS
    hashed = SYSTEM + json.dumps(SCHEMA, ensure_ascii=False, sort_keys=True)
    if name in DRAFTS:
        # Drafts 3+ also hash the message template, so the "cancel" edit gets its own hash.
        hashed += USER_MESSAGE.__name__
    PROMPT_HASH = hashlib.sha256(hashed.encode()).hexdigest()[:16]


def call(model, messages, temperature, seed, think, num_ctx):
    body = {"model": model, "messages": messages, "format": SCHEMA, "stream": False, "think": think,
            "options": {"temperature": temperature, "seed": seed, "num_ctx": num_ctx}}
    request = urllib.request.Request(OLLAMA, json.dumps(body).encode(), {"Content-Type": "application/json"})
    started = time.time()
    with urllib.request.urlopen(request, timeout=900) as response:
        reply = json.load(response)
    reply["wall_ms"] = int((time.time() - started) * 1000)
    return reply


def validate(output, paragraphs):
    try:
        data = json.loads(output)
    except json.JSONDecodeError as e:
        return None, f"не JSON: {e}"
    errors = []
    stance = data.get("stance") if isinstance(data, dict) else None
    args = data.get("arguments") if isinstance(data, dict) else None
    if not isinstance(stance, dict) or not isinstance(args, list):
        return None, "потрібні поля stance (об'єкт) і arguments (масив)"
    if stance.get("label") not in {"pro", "con", "conditional", "neutral", "unclear"}:
        errors.append("stance.label не з переліку")
    if stance.get("target") not in set(TARGETS):
        errors.append("stance.target не з переліку")
    if len(stance.get("rationale") or "") > 300:
        errors.append("stance.rationale довше за 300 символів")
    for p in stance.get("evidence") or []:
        if p not in paragraphs:
            errors.append(f"stance.evidence: абзацу {p} немає")
    if len(args) > 3:
        errors.append("більше трьох аргументів")
    for i, a in enumerate(args):
        if not isinstance(a, dict):
            errors.append(f"arguments[{i}] не об'єкт")
            continue
        if a.get("polarity") not in {"pro", "con", "neutral"}:
            errors.append(f"arguments[{i}].polarity не з переліку")
        if len(a.get("claim") or "") > 200:
            errors.append(f"arguments[{i}].claim довше за 200 символів")
        q = a.get("quote") or {}
        if q.get("paragraph") not in paragraphs:
            errors.append(f"arguments[{i}].quote.paragraph: абзацу {q.get('paragraph')} немає")
    return (data, "; ".join(errors)) if errors else (data, None)


def analyse(speech, args, run_no, out):
    speaker = speaker_pattern(speech["names"])
    masked = [mask(p["text"], speaker) for p in speech["paragraphs"]]
    ids = {f"p{i + 1}" for i in range(len(masked))}
    messages = [{"role": "system", "content": SYSTEM}, {"role": "user", "content": USER_MESSAGE(speech, masked)}]
    approx_tokens = (len(SYSTEM) + len(messages[1]["content"])) // 2 + 1500
    num_ctx = 4096 if approx_tokens <= 4096 else 8192 if approx_tokens <= 8192 else 16384
    seed = 42 + run_no
    replies = [call(args.model, messages, args.temperature, seed, args.think, num_ctx)]
    data, error = validate(replies[0]["message"]["content"], ids)
    repaired = False
    if error:
        messages += [replies[0]["message"], {"role": "user", "content": f"Відповідь не пройшла перевірку: {error}. Поверни виправлений JSON за схемою."}]
        replies.append(call(args.model, messages, args.temperature, seed, args.think, num_ctx))
        data, error = validate(replies[1]["message"]["content"], ids)
        repaired = True
    quotes = []
    if data and not error:
        for a in data["arguments"]:
            n = int(a["quote"]["paragraph"][1:]) - 1
            text, mapping = masked[n]
            verification, reason, original = verify(a["quote"]["text"], text, mapping, speech["paragraphs"][n]["text"])
            quotes.append({"verification": verification, "reason": reason, "quote": a["quote"]["text"], "original": original})
    record = {
        "speech_id": speech["speech_id"], "group": speech["group"], "words": speech["words"], "speech_type": speech["speech_type"],
        "model": args.model, "prompt_version": PROMPT_VERSION, "prompt_hash": PROMPT_HASH, "think": args.think,
        "temperature": args.temperature, "run_no": run_no, "num_ctx": num_ctx,
        "masks": sum(len(m) for _, m in masked),
        "valid": error is None, "error": error, "repaired": repaired,
        "tokens_in": sum(r.get("prompt_eval_count", 0) for r in replies), "tokens_out": sum(r.get("eval_count", 0) for r in replies),
        "wall_ms": sum(r["wall_ms"] for r in replies), "vram_share": vram_share(args.model),
        "load_ms": sum(r.get("load_duration", 0) for r in replies) // 1_000_000,
        "output": data, "quotes": quotes,
    }
    out.write(json.dumps(record, ensure_ascii=False) + "\n")
    out.flush()
    return record


def summary(path):
    rows = [json.loads(line) for line in open(path, encoding="utf-8")]
    runs = Counter((r["model"], r["think"], r["temperature"], r["prompt_version"]) for r in rows)
    for (model, think, temperature, version), n in runs.items():
        rs = [r for r in rows if (r["model"], r["think"], r["temperature"], r["prompt_version"]) == (model, think, temperature, version)]
        valid = [r for r in rs if r["valid"]]
        quotes = Counter(q["verification"] for r in valid for q in r["quotes"])
        reasons = Counter(q["reason"] for r in valid for q in r["quotes"] if q["verification"] == "rejected")
        total_q = sum(quotes.values()) or 1
        wall = sorted(r["wall_ms"] for r in rs)
        tin = sum(r["tokens_in"] for r in rs)
        tout = sum(r["tokens_out"] for r in rs)
        print(f"## {model} {version} think={think} T={temperature}: {n} calls, {len({r['speech_id'] for r in rs})} speeches")
        print(f"  valid: {len(valid)}/{n} ({100 * len(valid) / n:.1f} %), first try {sum(1 for r in valid if not r['repaired'])}, after repair {sum(1 for r in valid if r['repaired'])}")
        print(f"  time per speech: p50 {wall[len(wall) // 2] / 1000:.1f} s, p90 {wall[int(len(wall) * 0.9)] / 1000:.1f} s, mean {sum(wall) / len(wall) / 1000:.1f} s; tokens in {tin / n:.0f}, out {tout / n:.0f} per speech")
        print(f"  output speed: {tout / (sum(wall) / 1000):.1f} tokens/s overall")
        print(f"  labels: {dict(Counter(r['output']['stance']['label'] for r in valid))}; targets: {dict(Counter(r['output']['stance']['target'] for r in valid))}")
        print(f"  arguments per speech: {sum(len(r['output']['arguments']) for r in valid) / max(len(valid), 1):.2f}")
        print(f"  quotes: {dict(quotes)}; rejected {100 * quotes['rejected'] / total_q:.1f} %, reasons {dict(reasons)}")
        print(f"  speeches with masks: {sum(1 for r in rs if r['masks'])} of {n}")
        by_speech = {}
        for r in valid:
            by_speech.setdefault(r["speech_id"], []).append(r["output"]["stance"]["label"])
        multi = {k: v for k, v in by_speech.items() if len(v) > 1}
        if multi:
            same = sum(1 for v in multi.values() if len(set(v)) == 1)
            share = sum(Counter(v).most_common(1)[0][1] / len(v) for v in multi.values()) / len(multi)
            print(f"  runs per speech > 1: {len(multi)} speeches, all runs agree {same} ({100 * same / len(multi):.0f} %), mean agreement {share:.2f}")


def keep_awake():
    """Windows: no idle sleep while the script runs (a sleeping laptop leaves Ollama without its GPU)."""
    if sys.platform == "win32":
        import ctypes
        ctypes.windll.kernel32.SetThreadExecutionState(0x80000000 | 0x00000001)  # ES_CONTINUOUS | ES_SYSTEM_REQUIRED


def vram_share(model):
    """Share of the loaded model in GPU memory: below 1 means layers run on the CPU, several times slower."""
    try:
        with urllib.request.urlopen("http://localhost:11434/api/ps", timeout=10) as response:
            for m in json.load(response)["models"]:
                if m["name"] == model:
                    return round(m["size_vram"] / m["size"], 3)
    except OSError:
        pass
    return None


select_prompt("draft1")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("sample", nargs="?")
    parser.add_argument("out", nargs="?")
    parser.add_argument("--model", default="qwen3:8b")
    parser.add_argument("--runs", type=int, default=1)
    parser.add_argument("--temperature", type=float, default=0.0)
    parser.add_argument("--think", action="store_true")
    parser.add_argument("--limit", type=int)
    parser.add_argument("--group")
    parser.add_argument("--summary")
    parser.add_argument("--prompt", choices=["draft1", "draft2", *DRAFTS], default="draft1")
    parser.add_argument("--ids", help="file with one speech_id per line")
    args = parser.parse_args()
    select_prompt(args.prompt)
    if args.summary:
        summary(args.summary)
        return
    speeches = json.load(open(args.sample, encoding="utf-8"))
    if args.ids:
        wanted = [line.strip() for line in open(args.ids, encoding="utf-8") if line.strip()]
        by_id = {s["speech_id"]: s for s in speeches}
        speeches = [by_id[i] for i in wanted]
    if args.group:
        speeches = [s for s in speeches if s["group"] == args.group]
    speeches = speeches[: args.limit] if args.limit else speeches
    # Resume: calls already in the output file are not repeated.
    done = set()
    try:
        for line in open(args.out, encoding="utf-8"):
            r = json.loads(line)
            done.add((r["speech_id"], r["run_no"], r["model"], r["think"], r["temperature"], r["prompt_version"]))
    except FileNotFoundError:
        pass
    keep_awake()
    print(f"prompt {PROMPT_VERSION} {PROMPT_HASH}; {len(speeches)} speeches x {args.runs} runs, {args.model}; {len(done)} calls already done", flush=True)
    with open(args.out, "a", encoding="utf-8") as out:
        for i, speech in enumerate(speeches):
            for run_no in range(args.runs):
                if (speech["speech_id"], run_no, args.model, args.think, args.temperature, PROMPT_VERSION) in done:
                    continue
                r = analyse(speech, args, run_no, out)
                q = Counter(x["verification"] for x in r["quotes"])
                label = r["output"]["stance"]["label"] if r["valid"] else "-"
                print(f"{i + 1}/{len(speeches)} run {run_no} {r['wall_ms'] / 1000:.1f}s valid={r['valid']} {label} quotes={dict(q)}", flush=True)
    summary(args.out)


if __name__ == "__main__":
    main()
