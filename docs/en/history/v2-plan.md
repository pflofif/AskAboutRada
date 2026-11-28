**English** · [Українська](../../uk/history/v2-plan.md)

# 🏛️ AskAboutRada

**What deputies said from the rostrum and how they voted: verbatim quotes from the transcripts alongside the official results of roll-call votes.**

> **Status: v2 in development.** The first version (a prototype in Python and CrewAI) is preserved in the tag [`v1-prototype`](https://github.com/pflofif/AskAboutRada/tree/a3ecffd) (commit `a3ecffd`). This README describes the target architecture of v2. What is already done is shown in the ["Roadmap"](#-roadmap) section.

---

## Contents

- [What it is](#-what-it-is)
- [Why v2: lessons of the prototype](#-why-v2-lessons-of-the-prototype)
- [Principles](#-principles)
- [Data sources](#-data-sources)
- [How it works](#-how-it-works)
- [Data model](#-data-model)
- [Answer format](#-answer-format)
- [Quality evaluation](#-quality-evaluation)
- [Repository structure](#-repository-structure)
- [Technologies](#-technologies)
- [Running](#-running)
- [Limitations and responsible use](#-limitations-and-responsible-use)
- [Roadmap](#-roadmap)
- [Contributing](#-contributing)
- [License and attribution](#-license-and-attribution)

---

## 🔎 What it is

AskAboutRada answers questions about people's deputies' positions on bills. For each bill the system shows:

- **who spoke** during its debate, in all readings;
- **what arguments** each speaker made, with a verbatim quote from the transcript;
- **how they voted** as a basis and as a whole, according to the official data of the Verkhovna Rada;
- **where words diverge from the vote**, with evidence from both sources.

Votes, factions and dates come only from official data. The language model is used in one narrow place: to read a speech and extract its arguments and stance. Every conclusion it draws is checked by code.

---

## 🧪 Why v2: lessons of the prototype

The v1 prototype (Python, CrewAI, semantic search over the whole corpus) worked, but did not give a stable result. Nine runs of the same query about bill No. 5599 showed:

| What was observed | Cause |
|---|---|
| From 3 to 6 speakers in different runs | The search took the top 15 semantically similar fragments from the whole corpus, not the debate of the specific bill |
| The same person's stance changed between runs | The stance was the model's judgement on random fragments, with no labelling to check it against |
| Quotes from 7 different sittings, although the answer referred to a single file | The document's context was computed as "the most frequent sitting" among the hits |
| «Невідомий спікер» ("Unknown speaker"), and the same deputy under two variants of the name | No separate stage that links transcript speakers to deputies |
| An agent instructed to "call the tool exactly once and return the result unchanged" | Deterministic steps were wrapped in the framework's LLM agents |

The main conclusion: without a gold set to check the result against, there is no way to tell whether a change made the system better. That is why v2 is built around roll-call votes (they provide facts and labels) and around measured quality.

---

## 🧭 Principles

1. **Facts before conclusions.** Votes, factions as of the sitting date, dates and bill numbers come only from official data. The model does not guess them and does not rewrite them.
2. **Code sets the order; the model is responsible only for judgement.** Search, grouping, verification and joining votes are ordinary code with unit tests. The LLM lives in one module (`Rada.Analysis`).
3. **Every claim has a source.** Every field of the answer is marked: `rada_data`, `vote` or `speech_llm`.
4. **A quote is either verbatim or absent.** A quote must be an exact fragment of the transcript after normalisation. Otherwise the argument is discarded.
5. **Neutral by design.** The same rules for all factions. The system does not attribute motives and does not make assessments. It shows what was said and how the vote went.
6. **Quality is measured.** After every significant change a report with metrics is generated, and it is committed to the repository.

---

## 📚 Data sources

| Source | What we take | Format |
|---|---|---|
| [ParlaMint-UA](https://www.clarin.si/) (CLARIN.SI) | Transcripts of plenary sittings, split into speeches and paragraphs; registries of speakers and political organisations | TEI XML |
| [Open data portal of the Verkhovna Rada](https://data.rada.gov.ua/open) | People's deputies, bills, plenary sittings, results of roll-call votes | CSV / JSON / XML |

The time span of the transcripts is set by the version of the ParlaMint-UA corpus. Answers are built only for bills whose debate is in the corpus.

---

## 🔄 How it works

```mermaid
flowchart LR
    A["ParlaMint-UA (TEI XML)"] --> I["Rada.Ingest"]
    B["Rada open data"] --> I
    I --> DB[("PostgreSQL + pgvector")]
    DB --> R["Linking speakers to deputies"]
    DB --> S["Splitting sittings into bill debates"]
    R --> Q["Query about a bill"]
    S --> Q
    Q --> L["LLM: arguments and stance in a speech"]
    L --> V["Quote verification"]
    V --> J["Joining votes"]
    J --> D["Flagging discrepancies"]
    D --> O["Answer (JSON)"]
```

### Data preparation (once, and on every update)

**1. Import.** `Rada.Ingest` parses the TEI XML as a stream (speeches, paragraphs, roles, stage directions from the floor) and loads deputies, bills and vote results from the open data portal.

**2. Linking speakers to deputies.** A speaker ID in ParlaMint contains the full name and year of birth (for example, `#ІмʼяПобатьковіПрізвище.1980`). Linking goes by the normalised full name and year of birth, and if the year is missing from the Rada data, by full name, convocation and faction. For each link the method and confidence are stored. Everything that did not link unambiguously goes to the report `data/review/unresolved_speakers.csv` for manual review.

**3. Splitting sittings into debates.** Each sitting is divided into "debate of bill No. …" blocks. The TEI structural markup is used first, and where there is none, the chair's announcement («переходимо до розгляду законопроєкту № …», "we move on to consideration of bill No. …"): a block lasts until the next such announcement. The rules are covered by tests on real sittings.

**4. Embeddings.** Paragraphs are vectorised by the local `bge-m3` model through Ollama. They are needed for the open-question mode, not for the main pipeline.

### Answering the query "deputies' positions on bill No. N"

| Step | What happens | Done by |
|---|---|---|
| 1 | Find the bill, all blocks of its debate in all readings and all votes on it | Code |
| 2 | Group paragraphs by speaker: each speaker gets their full speech | Code |
| 3 | For each speaker separately: 1–3 arguments with quotes and the stance in the speech (`pro`, `con`, `neutral`, `unclear`) with a short rationale. Structured output, temperature 0, no motives | LLM |
| 4 | Verify every quote (see below) | Code |
| 5 | Join each speaker's vote from the key votes | Code |
| 6 | Flag discrepancies between the stance in the speech and the vote | Code |
| 7 | Write a summary of the debate from verified arguments only | LLM |

**Quote verification.** The quote and the paragraph text are normalised: whitespace, apostrophes (`'`, `’`, `ʼ`), quotation marks (`«»`, `""`). Then:

- `exact`: the quote is an exact substring of the paragraph;
- `snapped`: the model slightly distorted the quote, and it is replaced with the closest exact fragment of the paragraph (only if the match is above a threshold);
- `rejected`: there is no match; the argument is discarded and does not make it into the answer.

**Discrepancies.** Only clear cases are flagged: the stance in the speech is `pro` and the vote is «Проти» ("Against"), or the stance is `con` and the vote is «За» ("For"). The key vote is the vote as a whole, and if there is none, the vote as a basis. The stances `neutral` and `unclear`, and the votes «Утримався» ("Abstained"), «Не голосував» ("Did not vote") and «Відсутній» ("Absent"), do not count as a discrepancy.

### Open-question mode (a later stage)

Questions not tied to a specific bill are handled by a single agent with a few coarse-grained tools: `find_bill`, `get_bill_debate`, `get_votes`, `search_segments`. The agent loop is written by hand, without a framework, so that every prompt and every tool call is visible in the code.

---

## 💾 Data model

| Table | What it stores | Key fields |
|---|---|---|
| `deputies` | People's deputies from the Rada data | `rada_id`, `full_name`, `birth_date`, `convocations` |
| `affiliations` | Membership in factions and groups over time | `deputy_id`, `org_name`, `from_date`, `to_date` |
| `speaker_links` | Link from a ParlaMint speaker to a deputy | `parlamint_id`, `deputy_id`, `method`, `confidence` |
| `bills` | Bills | `number`, `title`, `registered_at` |
| `sittings` | Plenary sittings | `date`, `source_file` |
| `segments` | Paragraphs of speeches | `segment_id`, `sitting_id`, `parlamint_speaker_id`, `role`, `text`, `embedding` |
| `agenda_blocks` | A span of a sitting devoted to a bill | `sitting_id`, `bill_id`, `first_segment`, `last_segment`, `detection_method` |
| `vote_events` | Votes | `bill_id`, `voted_at`, `kind` (за основу / в цілому / процедурне, i.e. as a basis / as a whole / procedural), `result`, totals |
| `vote_records` | Each deputy's vote | `vote_event_id`, `deputy_id`, `choice` |

Values of `choice`: `for`, `against`, `abstain`, `not_voted`, `absent` (they correspond to «За», «Проти», «Утримався», «Не голосував», «Відсутній»).

---

## 📋 Answer format

Every field carries a source mark: `rada_data` (official Rada data), `vote` (roll-call vote) or `speech_llm` (the model's conclusion from a speech, backed by a quote).

An example of the structure (placeholder values, not real data):

```json
{
  "bill": {
    "number": "5599",
    "title": "<bill title>",
    "source": "rada_data"
  },
  "debates": [
    {
      "sitting_date": "<sitting date>",
      "source_file": "<ParlaMint file>",
      "agenda_block_id": "<block id>"
    }
  ],
  "votes": [
    {
      "vote_event_id": "<vote id>",
      "kind": "в цілому",
      "voted_at": "<date and time>",
      "result": "<result>",
      "source": "vote"
    }
  ],
  "speakers": [
    {
      "deputy": {
        "rada_id": "<deputy id>",
        "name": "<full name>",
        "faction_at_debate": "<faction as of the sitting date>",
        "link": { "parlamint_id": "<speaker id>", "method": "name+birth_year", "confidence": 1.0 },
        "source": "rada_data"
      },
      "speech_stance": {
        "value": "con",
        "rationale": "<short rationale from the speech>",
        "source": "speech_llm",
        "model": "<model>",
        "prompt_version": "<prompt version>"
      },
      "arguments": [
        {
          "text": "<the argument in the model's own words>",
          "evidence": {
            "segment_id": "<paragraph id>",
            "quote": "<verbatim fragment of the paragraph>",
            "verification": "exact"
          },
          "source": "speech_llm"
        }
      ],
      "votes": [
        { "vote_event_id": "<vote id>", "choice": "for", "source": "vote" }
      ],
      "discrepancy": {
        "flag": true,
        "description": "У промові — проти, у голосуванні в цілому — за"
      }
    }
  ],
  "summary": {
    "text": "<summary of the debate>",
    "based_on_arguments": 12,
    "source": "speech_llm"
  },
  "provenance": {
    "pipeline_version": "<version>",
    "generated_at": "<time>",
    "quotes": { "exact": 11, "snapped": 1, "rejected": 2 }
  }
}
```

---

## 📏 Quality evaluation

`Rada.Eval` runs the pipeline on a set of bills and generates a markdown report in `eval/reports/`. The report is committed after every significant change, so the history of quality is visible in git.

| Metric | What it shows | How it is computed |
|---|---|---|
| Linking coverage | Share of ParlaMint speakers unambiguously linked to a deputy | linked / all speakers |
| Speech stance accuracy | How well the model reads the stance | accuracy and macro-F1 on manual labelling |
| Agreement with votes | How often the stance in the speech matches the vote | share of matches among `pro`/`con` and «За»/«Проти» ("For"/"Against") pairs |
| Stability | Whether a repeated run gives the same result | share of speakers with the same stance across 5 runs |
| Quote verification | How accurately the model quotes | shares of `exact` / `snapped` / `rejected` |
| Cost and time | What one bill costs | tokens, $, seconds |

**Why two stance metrics.** A vote is not the same as the stance in a speech: there is party discipline, amendments between readings, votes «за основу» ("as a basis", i.e. first reading) cast alongside criticism. So agreement with votes is a noisy metric that can be computed for the whole corpus automatically. The true accuracy is shown by manual labelling, and it is manual labelling that calibrates the noisy metric.

**Gold data:**

- `eval/gold/manual_labels.csv` — manual labelling: bill, deputy, sitting date, stance in the speech, the labeller's note;
- `eval/gold/vote_labels.csv` — automatic labels from votes (generated by the `build-vote-labels` command).

```bash
# Generate labels from votes
dotnet run --project eval/Rada.Eval -- build-vote-labels

# Run the evaluation: 5 repeats per bill
dotnet run --project eval/Rada.Eval -- run --bills 5599 --repeat 5 --out eval/reports/
```

---

## 📁 Repository structure

Modules are organised by pipeline stage, not by technical layer.

```
AskAboutRada/
├── src/
│   ├── Rada.Ingest/       # console: ParlaMint TEI + Rada open data → PostgreSQL
│   ├── Rada.Core/         # data model, queries, deputy linking, splitting into debates
│   ├── Rada.Analysis/     # the ONLY place with an LLM + deterministic quote verification
│   ├── Rada.Api/          # ASP.NET Core API
│   ├── Rada.Bot/          # Telegram bot
│   ├── Rada.AppHost/      # Aspire AppHost: runs everything together locally
│   └── Rada.ServiceDefaults/  # OpenTelemetry, health checks, resilience for all services
├── eval/
│   ├── Rada.Eval/         # run on the gold set → report
│   ├── gold/              # manual and automatic labels
│   └── reports/           # reports with metrics (in git)
├── tests/
│   ├── Rada.Core.Tests/
│   ├── Rada.Ingest.Tests/
│   └── Rada.Analysis.Tests/
├── data/                  # local data (not in git), data/review/ holds reports for manual review
└── README.md
```

---

## 🧰 Technologies

| Purpose | Technology |
|---|---|
| Language and platform | C#, .NET 10 |
| Local orchestration | Aspire 13: AppHost, dashboard, OpenTelemetry |
| Database | PostgreSQL + pgvector (Npgsql, Pgvector) |
| LLM calls | Microsoft.Extensions.AI, structured output through C# types |
| Embeddings | Ollama, the `bge-m3` model (OllamaSharp) |
| API | ASP.NET Core |
| Bot | Telegram.Bot |
| TEI parsing | `System.Xml.XmlReader` (streaming) |
| Tests | xUnit |

There are no agent frameworks, on purpose: the pipeline is mostly deterministic, and to trust the result every prompt has to be visible in the code.

---

## 🚀 Running

> The target interface of v2. Commands appear as the stages of the roadmap are completed.

Locally everything comes up with a single AppHost on [Aspire](https://aspire.dev): PostgreSQL with pgvector, Ollama with the embedding model, the API, the bot, the import and the evaluation. The Aspire dashboard shows the logs, traces and metrics of every service, including every model call.

### Prerequisites

- .NET 10 SDK
- Aspire CLI (installation instructions at [aspire.dev](https://aspire.dev))
- Docker or Podman
- An API key from an LLM provider
- A local copy of the ParlaMint-UA corpus in `data/ParlaMint-UA/`

There is no need to install PostgreSQL or Ollama separately: the AppHost runs them in containers.

### Configuration

Non-secret parameters live in `src/Rada.AppHost/appsettings.json`:

```json
{
  "Parameters": {
    "llm-model": "<model name>"
  }
}
```

Secrets are kept in the AppHost project's user-secrets and do not get into git:

```bash
cd src/Rada.AppHost
dotnet user-secrets set "Parameters:llm-api-key" "<key>"
dotnet user-secrets set "Parameters:telegram-bot-token" "<bot token>"
```

If a value is not set, the dashboard asks for it at startup.

### Launch

```bash
aspire run
```

Without the CLI, `dotnet run --project src/Rada.AppHost` does the same.

After startup a link to the dashboard appears in the terminal. Then:

1. Wait until `postgres` and `embeddings` become **Healthy**. The first start takes longer: the PostgreSQL image and the `bge-m3` model are downloaded.
2. Start the `ingest` resource with the **Start** button in the dashboard. It runs all import steps in order.
3. Look through the report on unlinked speakers in `data/review/unresolved_speakers.csv`.
4. Start `eval` to get a report in `eval/reports/`.
5. `bot` is started by hand when needed.

### AppHost

```csharp
// src/Rada.AppHost/AppHost.cs
var builder = DistributedApplication.CreateBuilder(args);

var repoRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));

// PostgreSQL with pgvector. The image is set BEFORE WithDataVolume:
// Aspire picks the data directory by the image tag.
var postgres = builder.AddPostgres("postgres")
    .WithImage("pgvector/pgvector", "pg18")
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent);

var rada = postgres.AddDatabase("rada");

// Ollama with the embedding model (CommunityToolkit.Aspire.Hosting.Ollama)
var ollama = builder.AddOllama("ollama")
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent);

var embeddings = ollama.AddModel("embeddings", "bge-m3");

// Parameters
var llmModel = builder.AddParameter("llm-model");
var llmApiKey = builder.AddParameter("llm-api-key", secret: true);
var telegramToken = builder.AddParameter("telegram-bot-token", secret: true);

// API
var api = builder.AddProject<Projects.Rada_Api>("api")
    .WithReference(rada).WaitFor(rada)
    .WithReference(embeddings).WaitFor(embeddings)
    .WithEnvironment("Llm__Model", llmModel)
    .WithEnvironment("Llm__ApiKey", llmApiKey);

// Import: long, started by hand
builder.AddProject<Projects.Rada_Ingest>("ingest")
    .WithArgs("all")
    .WithReference(rada).WaitFor(rada)
    .WithReference(embeddings).WaitFor(embeddings)
    .WithEnvironment("Ingest__ParlaMintPath", Path.Combine(repoRoot, "data", "ParlaMint-UA"))
    .WithEnvironment("Ingest__ReviewPath", Path.Combine(repoRoot, "data", "review"))
    .WithExplicitStart();

// Evaluation: spends money on the LLM, started by hand
builder.AddProject<Projects.Rada_Eval>("eval")
    .WithArgs("run", "--bills", "5599", "--repeat", "5",
              "--out", Path.Combine(repoRoot, "eval", "reports"))
    .WithReference(rada).WaitFor(rada)
    .WithReference(embeddings)
    .WithEnvironment("Llm__Model", llmModel)
    .WithEnvironment("Llm__ApiKey", llmApiKey)
    .WithExplicitStart();

// Bot: works with the real Telegram, started by hand
builder.AddProject<Projects.Rada_Bot>("bot")
    .WithReference(api).WaitFor(api)
    .WithEnvironment("Telegram__BotToken", telegramToken)
    .WithExplicitStart();

builder.Build().Run();
```

The AppHost packages are added through the CLI:

```bash
aspire add postgres
aspire add ollama --source CommunityToolkit
```

### Resources

| Resource | What it is | Start |
|---|---|---|
| `postgres` → `rada` | PostgreSQL 18 with pgvector, data in a persistent volume | automatic |
| `ollama` → `embeddings` | Ollama with the `bge-m3` model, the model in a persistent volume | automatic |
| `api` | `Rada.Api` | automatic |
| `ingest` | `Rada.Ingest`, all import steps | by hand |
| `eval` | `Rada.Eval`, quality evaluation | by hand |
| `bot` | `Rada.Bot` | by hand |

The import, the evaluation and the bot are started by hand on purpose: the import is long, the evaluation spends money on model calls, and the bot works with the real Telegram. A plain `aspire run` does nothing expensive and sends nothing outside.

The containers have `ContainerLifetime.Persistent`, so they survive an AppHost restart: the database and the downloaded model are not recreated every time.

### Connections in the services

`WithReference` passes the connection strings `ConnectionStrings__rada` and `ConnectionStrings__embeddings` to the services. In the services they are read by the client integrations:

```csharp
builder.AddServiceDefaults();   // OpenTelemetry, health checks, resilience

builder.AddNpgsqlDataSource("rada",
    configureDataSourceBuilder: b => b.UseVector());   // the Aspire.Npgsql and Pgvector packages
```

The Ollama client comes from the `CommunityToolkit.Aspire.OllamaSharp` package with the same connection name, `embeddings`. The LLM client is wrapped in `UseOpenTelemetry()` from Microsoft.Extensions.AI, so every model call (duration, tokens) shows up in the dashboard as a trace.

### Import commands

`ingest all` runs the steps in order. Each step can also be run on its own:

```bash
dotnet run --project src/Rada.Ingest -- migrate            # database schema and the vector extension
dotnet run --project src/Rada.Ingest -- parlamint
dotnet run --project src/Rada.Ingest -- rada deputies
dotnet run --project src/Rada.Ingest -- rada bills
dotnet run --project src/Rada.Ingest -- rada votes
dotnet run --project src/Rada.Ingest -- resolve-speakers   # report: data/review/unresolved_speakers.csv
dotnet run --project src/Rada.Ingest -- segment-agenda
dotnet run --project src/Rada.Ingest -- embed
```

Individual commands outside the AppHost need the environment variables from the section below.

### Without Aspire

If PostgreSQL with pgvector and Ollama are already running, the services can be started without the AppHost too. Then the environment variables are set by hand:

```bash
ConnectionStrings__rada="Host=localhost;Port=5432;Database=rada;Username=postgres;Password=postgres"
ConnectionStrings__embeddings="Endpoint=http://localhost:11434;Model=bge-m3"

Llm__Model="<model name>"
Llm__ApiKey="<key>"

Telegram__BotToken="<bot token>"

Ingest__ParlaMintPath="./data/ParlaMint-UA"
Ingest__ReviewPath="./data/review"
```

```bash
dotnet run --project src/Rada.Api
dotnet run --project src/Rada.Bot
```

### Endpoints

| Method | Path | What it returns |
|---|---|---|
| `GET` | `/api/bills/{number}/positions` | The full answer in the format above |
| `GET` | `/api/bills/{number}/debates` | Debate blocks and who spoke |
| `GET` | `/api/deputies/{radaId}/said-vs-voted` | A deputy's discrepancies across all bills |

### Tests

```bash
dotnet test
```

---

## 🚧 Limitations and responsible use

- **The stance in a speech is not the same as the vote.** A deputy may criticise a bill and vote for it because of amendments, a compromise or party discipline. A discrepancy is a fact to check, not an accusation.
- **The model can be wrong.** The stance in a speech is the model's conclusion. That is why every conclusion comes with a quote, and quality is published in the evaluation reports.
- **The system does not attribute motives.** It shows only what was said and how the vote went.
- **Errors in the data are possible**, both in the transcripts and in speaker linking. Unlinked speakers get neither a faction nor votes.
- **The same rules for everyone.** No settings or prompts that concern particular factions or people.
- **An error about a specific deputy takes priority.** If you see a wrong quote, faction or vote, open an issue with the `data-error` label.

---

## 📍 Roadmap

### Stage 0. Foundation
- [ ] .NET solution skeleton and module structure
- [ ] Database schema and migrations
- [ ] Aspire AppHost: PostgreSQL with pgvector, Ollama, services, ServiceDefaults
- [ ] The v1 prototype preserved in the `v1-prototype` tag

### Stage 1. Data without an LLM
- [ ] ParlaMint-UA import
- [ ] Import of deputies, bills and votes from the open data portal
- [ ] Linking speakers to deputies, and a report on unlinked ones
- [ ] Splitting sittings into bill debates
- [ ] **Milestone:** for a bill, who spoke and how they voted

### Stage 2. Analysis and measurement
- [ ] Arguments and the stance in a speech through an LLM with structured output
- [ ] Quote verification (`exact` / `snapped` / `rejected`)
- [ ] `Rada.Eval` and the first report
- [ ] Manual labelling: 50 "speaker–bill" pairs
- [ ] **Milestone:** the first published accuracy figure

### Stage 3. Product
- [ ] "What they said vs. how they voted" discrepancies
- [ ] API
- [ ] Telegram bot

### Stage 4. Further
- [ ] Open-question mode (a single agent with coarse-grained tools)
- [ ] Public demo
- [ ] Publishing through Aspire (for example, to Docker Compose)
- [ ] Scheduled data updates

---

## 🤝 Contributing

- **Labelling.** The most valuable contribution is new rows in `eval/gold/manual_labels.csv`. Label the stance in the speech itself, not by the vote, and add a short note.
- **Errors in the data.** An issue with the `data-error` label: what is wrong, and a link to the paragraph (`segment_id`) or the vote.
- **Code.** Changes to `Rada.Ingest`, `Rada.Core` and quote verification are accepted only with tests. Prompt changes in `Rada.Analysis` come together with a new evaluation report.

---

## 📄 License and attribution

- **Code:** MIT, see [LICENSE](../../../LICENSE).
- **Transcripts:** the ParlaMint-UA corpus, CLARIN.SI. The data is distributed under the licence stated for the respective version of the corpus; attribution is required when it is used.
- **Deputies, bills, votes:** the open data portal of the Verkhovna Rada of Ukraine, under the portal's terms of use.
