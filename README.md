# 🏛️ AskAboutRada: Agentic RAG для аналізу Верховної Ради

**AskAboutRada** — це інтелектуальна Multi-agent система на базі  **CrewAI** , розроблена для автоматичного пошуку, виділення аргументації та визначення позицій депутатів із корпусу стенограм Верховної Ради України ( **ParlaMint-UA** ).

На відміну від класичних RAG-систем, цей проєкт використовує детерміновані інструменти (Tools) та реляційні бази даних для боротьби з галюцинаціями, забезпечуючи 100% простежуваність (tracing) кожного згенерованого аргументу до конкретного абзацу офіційної стенограми.

## 🏗 Архітектура та Дані

Проєкт використовує офіційний європейський мовний архів CLARIN.SI. Дані формату TEI XML парсяться та трансформуються у реляційну базу **PostgreSQL** із векторним розширенням  **pgvector** .

### Джерела даних (Data Sources):

1. **Транскрипти (`ParlaMint-UA_YYYY-MM-DD.xml`)** : Тексти виступів, розбиті на сегменти (`<seg>`). Векторизуються для семантичного пошуку.
2. **Депутати (`listPerson.xml`)** : Історична база всіх осіб, їхніх імен, ID та фотографій.
3. **Партії (`listOrg.xml`)** : Мапінг політичних фракцій та груп.

**Технологічний стек:**

* **Мова:** Python (менеджер пакетів `uv`)
* **База даних:** PostgreSQL + `pgvector`
* **AI Оркестрація:** CrewAI, LangChain
* **Embeddings & LLM:** OpenAI API / HuggingFace (в залежності від конфігурації)
* **Інтерфейс:** Telegram Bot + Whisper (Voice-to-Text)

## 🤖 Агенти (Agents)

Система використовує 3-х спеціалізованих агентів, що працюють у форматі послідовного пайплайну (Sequential Process).

1. 🔎 **Researcher (Дослідник)**
   * **Суть:** Знаходить релевантні фрагменти тексту у векторній базі та відновлює їхній хронологічний контекст.
   * **Tools:** `SemanticSearchTool`, `ChronologicalContextTool`.
2. 🗄️ **Metadata Integrator (Збагачувач)**
   * **Суть:** Ідентифікує знайдених спікерів (ID) та робить реляційний SQL-запит для отримання їхнього повного імені, фото та **актуальної фракції** на дату засідання.
   * **Tools:** `RelationalMetadataTool`.
3. ⚖️ **Legal Analyst & Formatter (Аналітик)**
   * **Суть:** Аналізує підготовлений контекст, визначає політичну позицію (`stance`), формулює коротку тезу і пакує результат у строгий JSON.
   * **Tools:** `JSONSchemaValidator`.

## 🛠 Детерміновані інструменти (Tools)

Щоб уникнути галюцинацій LLM, агенти обмежені використанням суворо запрограмованих інструментів:

* **`SemanticSearchTool`** : Виконує пошук по `pgvector`. Повертає лише існуючі `segment_id` та їхній текст. Якщо similarity score низький, перемикається на Keyword Search (BM25 Fallback).
* **`ChronologicalContextTool`** : Отримує 2 репліки "до" та 2 "після" вибраного сегмента з того ж XML-файлу для розуміння сарказму або контексту відповіді.
* **`RelationalMetadataTool`** : SQL-інструмент, який гарантує, що фракція депутата визначається не вигадкою LLM, а запитом до `listOrg.xml` з урахуванням `session_date`.
* **`JSONSchemaValidator`** : Внутрішній Self-healing інструмент. Агент проганяє через нього свою відповідь. Якщо є відхилення від Pydantic-моделі (наприклад, відсутній `segment_id`), агент автоматично перероблює результат.

## 📋 Специфікація JSON Output (Standard)

Фінальний результат завжди відповідає єдиній схемі. Це дозволяє легко інтегрувати бекенд з будь-яким фронтендом (Telegram, Web).

### Опис полів:

| Поле                | Тип | Опис (Що містить)                                                                                                                                                |
| ----------------------- | ------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `document_context`    | Object | Контекст файлу. Містить `bill_id`,`session_date`та `source_file`(назва XML).                                                                 |
| `summary`             | String | Резюме всієї дискусії (2-3 речення).                                                                                                                |
| `analysis`            | Array  | Масив об'єктів. Кожен об'єкт — це позиція окремого депутата.                                                                  |
| `analysis[].speaker`  | Object | Метадані промовця. Включає `id`(з XML),`name`,`faction`(на дату виступу),`role`(`chair`або `regular`) та `image_url`. |
| `analysis[].stance`   | Enum   | Позиція щодо обговорюваного питання. Тільки 3 варіанти:`pro`,`con`,`neutral`.                                             |
| `analysis[].argument` | String | Стисле формулювання головної тези депутата (до 20 слів).                                                                          |
| `analysis[].evidence` | Object | **Критично для Grounding.**Об'єкт із прямою цитатою (`quote`) та її унікальним ключем (`segment_id`з бази).       |
| `system_control`      | Object | Дані про роботу системи:`confidence_score`(від 0 до 1) та прапорець `is_fallback_active`(якщо застосовано BM25).       |

### Приклад згенерованого JSON:

```
{
  "document_context": {
    "bill_id": "10037",
    "session_date": "2023-11-10",
    "source_file": "ParlaMint-UA_2023-11-10-m0.xml"
  },
  "summary": "Дискусія стосувалася перерозподілу військового ПДФО. Монобільшість наполягала на терміновому забезпеченні армії, опозиція вказувала на ризики для громад.",
  "analysis": [
    {
      "speaker": {
        "id": "#ДавидВалерійовичАрахамія.1979",
        "name": "Арахамія Д.В.",
        "faction": "Слуга Народу",
        "role": "regular",
        "image_url": "[http://static.rada.gov.ua/](http://static.rada.gov.ua/)..."
      },
      "stance": "pro",
      "argument": "Централізація ресурсів необхідна для масового виробництва вітчизняних БПЛА.",
      "evidence": {
        "segment_id": "ParlaMint-UA_2023-11-10-m0.u15.p3",
        "quote": "Кожна гривня з ПДФО має йти на дрони прямо зараз..."
      }
    }
  ],
  "system_control": {
    "confidence_score": 0.95,
    "is_fallback_active": false
  }
}
```

## ⚠️ Ризики та їх менеджмент (Error Analysis)

* **Часова зміна даних (Temporal Entity Resolution):** Депутат міг змінити партію. *Рішення:* `RelationalMetadataTool` порівнює `session_date` засідання з атрибутами `from` та `to` в історії партії депутата.
* **Галюцинація доказів (Hallucinations):** LLM може вигадати цитату. *Рішення:* Strict Grounding. Якщо у вузлі `evidence` вказано неіснуючий `segment_id`, `JSONSchemaValidator` відхиляє результат.
* **Іронія та втрата контексту:** Сарказм часто сприймається моделями як пряма підтримка (`pro`). *Рішення:* Використання `ChronologicalContextTool` для аналізу реакцій залу (напр., тег `<desc>(Оплески)</desc>`) та попередніх реплік.

## ⚙️ Налаштування та запуск

### 1. Передумови

| Компонент | Версія |
|-----------|--------|
| Python | ≥ 3.10, < 3.14 |
| [uv](https://docs.astral.sh/uv/) | будь-яка свіжа |
| Docker + Docker Compose | для PostgreSQL / Redis |
| Ollama | для локальних ембеддінгів (`bge-m3:latest`) |

```bash
# Встановити uv (якщо ще не встановлено)
pip install uv

# Клонувати та встановити залежності
git clone <repo>
cd askaboutrada
uv sync
```

---

### 2. Змінні середовища (`.env`)

Скопіюйте `.env.example` → `.env` і заповніть усі поля:

```dotenv
# ── LLM ───────────────────────────────────────────────────────────────
MODEL=gpt-4o
API_BASE=https://api.openai.com/v1

# ── Застосунок ────────────────────────────────────────────────────────
APP_ENV=development

# ── PostgreSQL + pgvector ─────────────────────────────────────────────
DATABASE_URL=postgresql://postgres:postgres@localhost:5432/rada_db

# ── Redis (кеш результатів пошуку) ───────────────────────────────────
REDIS_URL=redis://localhost:6379/0
REDIS_TTL=86400

# ── Telegram Bot ──────────────────────────────────────────────────────
BOT_TOKEN=<your_telegram_bot_token>

# ── Ollama (локальні ембеддінги) ──────────────────────────────────────
OLLAMA_BASE_URL=http://localhost:11434
EMBED_MODEL_NAME=bge-m3:latest
EMBED_BATCH_SIZE=100
EMBED_REQUEST_TIMEOUT=300.0

# ── LangSmith трейсинг (опціонально) ─────────────────────────────────
# Увімкніть для отримання trace-скріншотів та дебагінгу агентів.
# Зареєструйтесь на https://smith.langchain.com/
LANGCHAIN_TRACING_V2=true
LANGCHAIN_API_KEY=<your_langsmith_api_key>
LANGCHAIN_PROJECT=askaboutrada
```

> **Нові змінні** (додані в поточній версії): `LANGCHAIN_TRACING_V2`, `LANGCHAIN_API_KEY`, `LANGCHAIN_PROJECT`.  
> Без них трейсинг просто вимкнений — система працює без них у штатному режимі.

---

### 3. Запуск інфраструктури (Docker)

```bash
# Піднімає PostgreSQL + pgvector, Redis, pgAdmin
docker compose up -d
```

Переконайтеся, що Ollama запущена і модель завантажена:

```bash
ollama pull bge-m3:latest
```

---

### 4. Ініціалізація бази даних та ETL

```bash
# Застосувати SQL-схему (таблиці speakers, affiliations, segments + HNSW-індекс)
docker exec -i rada_postgres psql -U postgres -d rada_db < migrations/init.sql

# Запустити ETL: парсинг XML → PostgreSQL
uv run python -m etl.run_etl

# Векторизація сегментів (Ollama bge-m3)
uv run python -m etl.run_embeddings
```

---

### 5. Запуск застосунку

```bash
# FastAPI (порт 8000) + Telegram Bot — в одному процесі
uv run python src/main.py
```

Перевірка API:

```bash
curl "http://localhost:8000/api/query?query=законопроект+5599+деолігархізація"
```

Або напряму через CrewAI CLI (без HTTP):

```bash
uv run python -m askaboutrada.main
```

---

### 6. Тести

```bash
# Запустити весь regression pack (34 тести, ~5 с, без мережі/БД)
uv run pytest tests/ -v

# Окремі групи
uv run pytest tests/test_evidence_verification_tool.py -v   # EvidenceVerificationTool
uv run pytest tests/test_guardrail.py -v                    # guardrail logic
uv run pytest tests/test_preprocessing.py -v                # preprocessing layer
uv run pytest tests/test_schema.py -v                       # regression: всі 9 результатів
```

> Усі тести — **юніт-тести без зовнішніх залежностей** (БД, Redis, LLM не потрібні).

---

### 7. Допоміжні скрипти

```bash
# Скинути Redis-кеш (корисно після переіндексації)
uv run python scripts/flush_cache.py

# Скинути пам'ять CrewAI
uv run crewai reset-memories -a
```

---

## 🚀 План розробки (Roadmap)

1. **ETL (Extract, Transform, Load):** Парсинг XML з ParlaMint-UA, налаштування таблиць PostgreSQL (`speakers`, `organizations`, `segments`), запис векторних ембеддінгів.
2. **Tools & Infrastructure:** Розробка Python-класів для детермінованих інструментів, написання Unit-тестів.
3. **Agents Orchestration:** Налаштування CrewAI, промптинг, інтеграція Pydantic-моделей для валідації виводу.
4. **UI & Evaluation:** Запуск Telegram-бота, запуск **Regression Pack** (набір із 20 "золотих" запитів) для перевірки стабільності за допомогою метрик RAGAS.
