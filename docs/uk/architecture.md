[English](../en/architecture.md) · **Українська**

# Архітектура

> Конвеєр побудови, сервіси, що віддають його результат, схема бази і технології. Етапів і сервісів з позначкою *(заплановано)* ще немає; коли вони з'являться, каже [дорожня карта](roadmap.md). Зараз `all` запускає `fetch → migrate → ingest-parlamint → ingest-rada → link-persons → align → debates → materialize → report`; `analyze` і `verify-quotes` запускаються окремо ([запуск](running.md)).

## 1. Конвеєр і сервіси

```mermaid
flowchart TB
    subgraph OFF["Офлайн: Rada.Pipeline (CLI, кожен етап ідемпотентний)"]
        F[fetch] --> IP[ingest-parlamint] & IR[ingest-rada]
        IP --> L[link-persons]
        IR --> L
        L --> A[align]
        A --> DB2[debates]
        DB2 --> VS["vote-semantics<br/>(у debates)"]
        VS --> AN["analyze<br/>(Rada.Analysis, LLM)"]
        AN --> VF[verify-quotes]
        VF --> DS["discrepancies<br/>(заплановано)"]
        DS --> AM["argument-map<br/>(LLM, заплановано)"]
        AM --> M[materialize]
    end
    PG[("PostgreSQL 18<br/>+ pgvector")]
    OFF <--> PG
    subgraph ON["Онлайн"]
        API["Rada.Api<br/>готові сторінки + пошук<br/>+ агент відкритих питань (заплановано)"]
        WEB["Rada.Web<br/>(Blazor SSR)"]
        BOT["Rada.Bot<br/>(заплановано)"]
        MCP["Rada.Mcp<br/>MCP-сервер для Claude"]
    end
    PG --> API
    PG --> MCP
    API --> WEB
    API --> BOT
    MCP --> CLAUDE["Claude: Code, claude.ai,<br/>Desktop, Messages API"]
    EVAL["Rada.Eval (Python, заплановано)<br/>еталони · базові лінії · звіти"] <--> PG
    OL["Ollama: bge-m3,<br/>локальні LLM"] -.-> AN
    CL["Хмарна LLM<br/>(не використовується: лише локальні моделі)"] -.-> AN
    OL -.-> API
```

### Етапи побудови

| Етап | Що робить | Детермінований | Ключ ідемпотентності |
|---|---|---|---|
| `fetch` | Завантажує дані Ради, пише маніфест | так | ETag / Last-Modified, SHA-256 файлу |
| `ingest-parlamint` | Потоковий парсинг TEI (`XmlReader`): засідання, репліки, абзаци з порядком, мовою, часом, ремарки зали; особи, організації, афіліації, відносини | так | `xml:id` |
| `ingest-rada` | Депутати, коди фракцій, питання порядку денного з доповідачами, події хронології, голосування, поіменні голоси, законопроєкти, етапи проходження | так | `rada_id`, `id_question`, `id_event`, `bill_id` |
| `link-persons` | Особа ParlaMint ↔ `rada_id` (алгоритми §1) | так | пара ID |
| `align` | Репліка ↔ питання; «За-NNN» ↔ голосування (алгоритми §2–§3) | так | `xml:id` репліки або абзацу |
| `debates` | Сім'ї законопроєктів, етапи, промови, тип виступу (алгоритми §4, §6) | так | (`id_question`, особа) |
| `vote-semantics` | Тип і полярність кожного голосування (алгоритми §5); частина `debates` | так | `id_event` |
| `analyze` | Аргументи й позиція в промові (алгоритми §7) | **ні** (LLM) | хеш(текст промови, версія промпту, модель, номер прогону) |
| `verify-quotes` | Перевірка цитат: `exact` / `snapped` / `rejected` (алгоритми §8) | так | `argument_id` |
| `discrepancies` *(заплановано, M5)* | Розбіжності «сказав ↔ проголосував» (алгоритми §9) | так | (промова, голосування) |
| `argument-map` *(заплановано, M5)* | Групування аргументів і підсумок (алгоритми §10) | частково | хеш входу |
| `materialize` | JSON-сторінки законопроєктів і депутатів, індекси пошуку | так | версія конвеєра |

Кожен етап пише рядок у `pipeline_runs` зі статистикою і звітами для ручного розбору в `data/review/`:
- `unresolved_speakers.csv`;
- `unaligned_utterances.csv`;
- `unknown_vote_kinds.csv`.

Повторний запуск оновлює записи за природними ключами і нічого не дублює.

### Чому рахувати заздалегідь

- **Обсяг аналізу:** у спільному періоді 16 158 промов по законопроєктах (медіана 159 слів, p90 — 379). Один повний прохід — порядку 20 млн вхідних і 4 млн вихідних токенів (оцінка: ~1,2 тис. токенів на вхід і ~250 на вихід для кожної промови).
- **Вартість одноразова:** результати кешуються за хешем промови, промпту і моделі, тож за них платимо один раз за версію промпту. Відвідувачі не запускають LLM.
- **Сторінки віддаються миттєво й однаково для всіх.** Їх можна навіть експортувати як статичний сайт для публічного демо.

### Онлайн

- **`Rada.Api`** (ASP.NET Core, лише читання): готові сторінки, пошук і, *заплановано на M6*, агент відкритих питань (алгоритми §11) з лімітами й кешем.
- **`Rada.Web`** (Blazor, статичний серверний рендеринг): сторінки законопроєктів, депутатів і пошуку. Це головна вітрина проєкту.
- **`Rada.Bot`** *(заплановано, M6)*: тонкий клієнт до API. Знаходить законопроєкт за номером чи назвою і показує картки з кнопками.
- **`Rada.Mcp`** (ASP.NET Core, лише читання, MCP-сервер без стану через Streamable HTTP): ті самі факти для Claude у вигляді інструментів, компактними відповідями з джерелами й ідентифікаторами для цитування; висновки моделі лише через окремий інструмент і лише тоді, коли їх увімкнено. Сам він жодної моделі не викликає ([mcp.md](mcp.md)). Плагін `plugins/askaboutrada` приносить його в Claude разом зі скілом, який вибирає виклики для питання, формує відповідь і дає серверному `check_answer` перевірити кожну цитату й кожне число голосування ([plugin.md](plugin.md)).

---

## 2. Модель даних

Природні ключі джерел зберігаються як є: `xml:id` з ParlaMint, `rada_id`, `id_question`, `id_event`, `bill_id`. Сурогатні ключі вводяться лише для похідних сутностей.

| Група | Таблиця | Ключові поля |
|---|---|---|
| **Знімки** | `source_snapshots` | `source`, `version`, `fetched_at`, `manifest` (jsonb) |
| | `pipeline_runs` | `version`, `git_sha`, `stage`, `started_at`, `finished_at`, `stats` (jsonb) |
| **Люди й організації** | `persons` | `person_id` (ParlaMint `xml:id`), `full_name`, `short_key`, `birth_date`, `sex`, `photo_url` |
| | `deputies` | `rada_id`, `full_name`, `birth_date`, `photo_id`, `date_begin`, `date_end`, `profile_url` |
| | `faction_memberships` | `rada_id`, `faction_code`, `from_at`, `to_at` — членство у фракції з точним часом (з `mps-trans_fr.csv`) |
| | `person_links` | `person_id`, `rada_id`, `method` (`photo+name_birth` / `photo` / `name_birth` / `manual`), `confidence` |
| | `orgs`, `org_relations` | `org_id`, `kind` (party / parliamentaryGroup / government / parliament), назви; `coalition` / `opposition` / `renaming` з датами |
| | `affiliations` | `person_id`, `org_id`, `role`, `from_date`, `to_date` |
| | `rada_factions` | `code`, `name`, `type` (фракція / група) |
| **Стенограми** | `sittings` | `sitting_id` (= ID файлу), `date`, `meeting_no`, `source_url`, `snapshot_id` |
| | `utterances` | `utterance_id`, `sitting_id`, `ord`, `person_id`, `role` (chair / regular / guest), `started_at`, `question_id`, `align_method` (`direct` / `fill` / `none`) |
| | `segments` | `segment_id`, `utterance_id`, `ord`, `lang`, `text` (оригінал), `text_norm`, `tsv`, `embedding vector(1024)` |
| | `stage_notes` | `sitting_id`, `ord`, `kind` (narrative / comment / vocal), `text` |
| **Процес Ради** | `agenda_questions` | `question_id`, `date`, `number`, `init_kind`, `title`, `family_key` |
| | `question_reporters` | `question_id`, `type` (D / S), `who`, `name`, `rada_id` |
| | `chron_events` | `question_id`, `at`, `type` (speech / vote / registration), `name`, `vote_event_id` |
| | `vote_events` | `vote_event_id`, `question_id`, `at`, `title`, `kind`, `polarity`, `stage`, `for`, `against`, `abstain`, `not_voting`, `absent`, `adopted`, `anchor_segment_id` |
| | `vote_records` | `vote_event_id`, `rada_id`, `faction_code` (як у джерелі; не фракція на момент голосування), `choice` (`absent` / `for` / `against` / `abstain` / `not_voting`) |
| | `bills`, `bill_passings` | `bill_id`, `number`, `family_key`, `role` (main / alternative / revised / resolution), `type`, `title`, `registered_at`, `initiator`, `source_url`; етапи з датами |
| **Похідне** | `debates` | `debate_id`, `family_key`, `question_id`, `date`, `stage` |
| | `speeches` | `speech_id`, `debate_id`, `person_id`, `speech_type`, `segment_ids[]`, `text_hash`, `amendment_no` |
| **Аналіз** | `analysis_runs` | `speech_id`, `model`, `prompt_version`, `run_no`, `output` (jsonb), `tokens_in`, `tokens_out`, `latency_ms` |
| | `stances` | `speech_id`, `label`, `target`, `agreement` (наприклад, 5/5), `rationale`, `model`, `prompt_version` |
| | `arguments` | `argument_id`, `speech_id`, `claim`, `polarity`, `segment_id`, `quote`, `char_start`, `char_end`, `verification` |
| | `discrepancies` | `speech_id`, `vote_event_id`, `rule_id`, `explanation` |
| | `argument_clusters` | `family_key`, `polarity`, `label`, `member_ids[]` |
| **Вітрина** | `vote_faction_tallies` | `vote_event_id`, `faction_code` (на момент голосування), за / проти / утрим. / не гол. / відс. |
| | `bill_pages` | `family_key`, `title`, `numbers[]` (усі номери сім'ї), `last_date`, `pipeline_version`, `built_at`, `payload` (json) |
| | `deputy_pages` | `rada_id` (новіший ID особи), `rada_ids[]`, `person_id`, `names`, `pipeline_version`, `built_at`, `payload` (json) |

**Індекси:**
- HNSW по `segments.embedding` (cosine);
- GIN по `segments.tsv` і `pg_trgm` по назвах законопроєктів (`bills.title`, `bill_pages.title`) та іменах депутатів (`deputy_pages.names`); GIN по `bill_pages.numbers` і `deputy_pages.rada_ids`;
- B-tree по (`sitting_id`, `ord`), `question_id`, `family_key`;
- покривний (`rada_id`, `vote_event_id`) INCLUDE (`choice`) на `vote_records`: голоси одного депутата розкидані по таблиці по одному на сторінку купи, і лише з `choice` в індексі запит голосувань депутата читає індекс, а не 24 тис. сторінок.

**Сторінки** зберігаються як `json`, а не `jsonb`: це готові документи, які API віддає як є. `json` зберігає текст і порядок ключів і не серіалізується заново при кожному читанні. Усередині сторінок нічого не шукають.

---

## 3. Технології

| Призначення | Технологія |
|---|---|
| Мова і платформа | C# 15, .NET 11 |
| Локальна оркестрація | Aspire 13: AppHost, дашборд, OpenTelemetry |
| База даних | PostgreSQL 18 + pgvector + pg_trgm (образ `pgvector/pgvector:pg18`) |
| Доступ до бази | EF Core 10 із провайдером Npgsql: модель, міграції (`DatabaseMigrator`), LINQ для простих читань і `ExecuteUpdate`/`ExecuteDelete`; SQL через `SqlQuery`, де запиту потрібен PostgreSQL (GIN- і триграмні індекси, `WITH ORDINALITY`, `FILTER`, `LATERAL`, jsonb) або налаштований план; бінарний `COPY` на з'єднанні контексту для масового завантаження ([plans/ef-core.md](plans/ef-core.md)) |
| Парсинг TEI | `System.Xml.XmlReader` (потоково) |
| CLI | System.CommandLine |
| Виклики LLM | Microsoft.Extensions.AI (`IChatClient`, структурований вихід через типи C#, `UseOpenTelemetry()`); хмарний провайдер і OllamaSharp для локальних моделей |
| Ембединги | Ollama, `bge-m3` (без префіксів у стилі E5) |
| Веб | ASP.NET Core minimal APIs; Blazor (статичний серверний рендеринг) |
| Бот | Telegram.Bot |
| Тести | xUnit, Verify (snapshot), Testcontainers |
| Оцінка | Python 3.12, uv, pandas, scikit-learn, transformers (базова лінія NLI), matplotlib, Jinja2 (звіт) |
| CI | GitHub Actions: збірка, тести, перевірка промптів і звітів |

Агентних фреймворків немає свідомо. Конвеєр детермінований, а для довіри до результату кожен промпт і кожен виклик інструмента мають бути видимі в коді.
