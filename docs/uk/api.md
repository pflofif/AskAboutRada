[English](../en/api.md) · **Українська**

# API і формат сторінок

> JSON сторінок, які зберігає `materialize` і які API лише для читання віддає як є, та ендпоінти API.

## 1. Формат сторінки

Сторінка законопроєкту (`GET /api/bills/{number}`) — матеріалізований JSON. Значення нижче — заповнювачі.

```json
{
  "family": {
    "key": "5599",
    "main": { "number": "5599", "title": "<назва>", "initiator": "Президент", "source": "rada_data" },
    "members": [
      { "number": "5599-1", "role": "alternative" },
      { "number": "5599-П", "role": "resolution" }
    ],
    "status": { "title": "Закон підписано", "date": "<дата>", "source": "rada_data" }
  },
  "stages": [
    {
      "stage": "R1",
      "date": "<дата>",
      "question_ids": ["<id_question>"],
      "sitting": { "date": "<дата>", "source_url": "<стенограма на rada.gov.ua>", "parlamint_file": "<файл>" },
      "votes": [
        {
          "vote_event_id": 0, "kind": "basis", "polarity": "+",
          "at": "<час>", "for": 0, "against": 0, "abstain": 0, "not_voting": 0, "absent": 0, "adopted": true,
          "by_faction": [{ "faction": "<назва>", "for": 0, "against": 0, "abstain": 0, "not_voting": 0, "absent": 0 }],
          "anchor_segment_id": "<абзац «За-NNN»>",
          "source": "vote"
        }
      ],
      "speeches": [
        {
          "speech_id": "<id>",
          "speaker": {
            "person_id": "<ParlaMint ID>", "rada_id": 0, "name": "<ПІБ>",
            "faction_at_debate": "<фракція на дату>",
            "link": { "method": "photo+name_birth" },
            "source": "rada_data"
          },
          "speech_type": "co_report",
          "stance": {
            "label": "pro", "target": "bill", "agreement": "5/5",
            "rationale": "<обґрунтування з промови>",
            "model": "<модель>", "prompt_version": "<версія>",
            "source": "speech_llm"
          },
          "arguments": [
            {
              "claim": "<аргумент своїми словами>", "polarity": "pro",
              "evidence": {
                "segment_id": "<id абзацу>", "quote": "<дослівний фрагмент>",
                "char_start": 0, "char_end": 0, "verification": "exact"
              },
              "source": "speech_llm"
            }
          ],
          "own_votes": [{ "vote_event_id": 0, "kind": "basis", "choice": "for", "source": "vote" }],
          "discrepancy": null
        }
      ]
    }
  ],
  "mentions": [{ "segment_id": "<id>", "date": "<дата>", "person_id": "<id>", "source": "parlamint" }],
  "argument_map": [
    { "polarity": "con", "label": "<назва кластера>", "argument_ids": ["<id>"], "speakers": ["<person_id>"] }
  ],
  "summary": { "text": "<підсумок>", "cluster_refs": ["<id>"], "source": "speech_llm" },
  "provenance": {
    "pipeline_version": "<semver+sha>",
    "generated_at": "<час>",
    "snapshots": { "parlamint": "<редакція 4.0.1, версія знімка>", "rada": "<версія знімка з маніфесту>" },
    "quotes": { "exact": 0, "snapped": 0, "rejected": 0 },
    "alignment": { "direct": 0, "fill": 0 }
  }
}
```

---

## 2. Що реалізовано

Сторінки будує етап `materialize` (контракт — record-типи в `src/Rada.Core/Pages/`, JSON у snake_case). З полів LLM аналіз промови (`analysis`: `stance` і `arguments`) з'явився на M3; `discrepancy`, `argument_map`, `summary` і `mentions` заплановано (дорожня карта, M5). Від прикладу вище реалізація відрізняється так:

- **Фракції** перелічено один раз на сторінку (`factions`: код, офіційна назва, коротка назва, тип). Решта посилається на них кодом: `by_faction[].faction_code` у голосуваннях, `speaker.faction_code` у промовах. Інакше сторінка 2178 виросла б на третину.
- **`faction_code` спікера** — фракція на момент виступу, а не голосування. `null` означає, що людина тоді не була депутатом.
- **Промова** має:
  - `excerpt` — дослівний початок першого абзацу, до 240 символів;
  - `alignment` — `direct` або `fill`;
  - `own_votes` — вибір спікера в голосуваннях, що вирішують долю законопроєкту в цьому обговоренні (полярність + або −), а для промови про поправку — ще й у голосуванні за неї.
- **`provenance`** містить версію конвеєра, час побудови, знімки обох джерел і джерело фракцій (`mps-trans_fr`). Лічильники вирівнювання винесено в `alignment` сторінки.

**Сторінка депутата** (`GET /api/deputies/{radaId}`) містить:
- фракції в часі (у межах мандата);
- вибір у голосуваннях за роками;
- метрику «не так, як більшість фракції» для всіх голосувань і для тих, що вирішують долю законопроєкту;
- 50 найновіших таких вирішальних голосувань;
- виступи, згруповані за законопроєктами.

**Метрика «не так, як більшість фракції»** (`FactionMajority`, правило `for_vs_not_for_among_present_v1`):
- порівнюється «за» з «не за» серед присутніх членів фракції на момент голосування, включно з самим депутатом;
- більшість — понад половину;
- не рахуються голосування, коли депутат був відсутній або позафракційний, коли присутніх членів фракції менше 5 і коли фракція розділилася порівну.

---

## 3. Ендпоінти

| Метод | Шлях | Що повертає |
|---|---|---|
| `GET` | `/api/bills?query=&limit=` | Пошук сімей законопроєктів за номером (`5599`, `№ 5599`, `5599-п3`) і словами назви (`pg_trgm`); без запиту — нещодавно розглянуті |
| `GET` | `/api/analysed-bills?limit=` | Сім'ї законопроєктів, промови яких прочитала мовна модель, спершу найбільше прочитані, з кількістю виступів і голосувань їхніх сторінок: добірка на головній |
| `GET` | `/api/bills/{number}` | Сторінка сім'ї законопроєкту; будь-який номер сім'ї (`5599-1`, `5599/П`) веде на неї. ETag — час побудови |
| `GET` | `/api/deputies?query=&limit=` | Пошук депутатів за будь-яким іменем, яке вони мали |
| `GET` | `/api/deputies/{radaId}` | Сторінка депутата; старіший ID депутатки, що змінила прізвище, теж веде на неї |
| `GET` | `/api/deputies/{radaId}/votes?votes=all\|key&deviations=&page=&size=` | Голосування депутата, від новіших, з порівнянням з більшістю фракції |
| `GET` | `/api/speeches/{speechId}` | Промова повністю: абзаци з ID ParlaMint, ремарки окремо, посилання на офіційну стенограму |
| `GET` | `/api/meta` | Версія конвеєра, знімки даних, кількість сторінок, охоплення стенограм і голосувань |
| `POST` | `/api/ask` | Режим відкритих питань (алгоритми §11), заплановано на M6 |
