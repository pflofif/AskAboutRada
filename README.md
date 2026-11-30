**English** · [Українська](docs/uk/README.md)

# 🏛️ AskAboutRada

[![CI](https://github.com/pflofif/AskAboutRada/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/pflofif/AskAboutRada/actions/workflows/ci.yml)

**What deputies said from the rostrum and how they voted: verbatim quotes from transcripts, official roll-call votes and a published accuracy evaluation.**

AskAboutRada joins the transcripts of the Verkhovna Rada of Ukraine to the Rada's official roll-call votes. A bill page shows who spoke at each stage, word for word, and how every faction voted at that moment. A local language model reads the speeches for the speaker's stance and arguments; code finds each of its quotes in the transcript and drops the ones it cannot find, and no fact (a vote, a faction, a date) ever comes from the model.

> **Status, 2026-11-29:** an MVP on bill 5599. The facts (transcripts, votes, bill and deputy pages) are built for 2019–2023; the model has read the speeches on 21 bills, and a person has reviewed its reading of 5599, which served as the dev set. Next: measuring its accuracy on speeches it was not tuned on ([roadmap](docs/en/roadmap.md)).

<table>
  <tr>
    <td width="75%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/images/speech-desktop-dark.png">
        <img src="docs/images/speech-desktop-light.png" alt="A speech on bill 5599 with the model's conclusion: the stance, three arguments and the quotes highlighted in the full text">
      </picture>
    </td>
    <td width="25%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/images/bill-5599-phone-dark.png">
        <img src="docs/images/bill-5599-phone-light.png" alt="Bill 5599 on a phone: its stages in the chamber with the deciding votes">
      </picture>
    </td>
  </tr>
  <tr>
    <td>The report that opened the first reading of bill 5599, with the model's conclusion: the stance, agreed by 3 runs of 3, and three arguments. Each quote is highlighted where code found it in the transcript.</td>
    <td>Bill 5599 on a phone: every stage in the chamber with its deciding vote.</td>
  </tr>
</table>

More screenshots, desktop and phone, light and dark: [docs/images/](docs/images/).

## How it works

1. **Ingest.** The ParlaMint-UA 4.0.1 corpus (TEI XML transcripts, 2019-08 … 2023-11) and the Rada's open data: deputies, faction transitions, the agenda chronology, roll-call votes, bills.
2. **Stitch.** Speakers are linked to deputies, the transcript is aligned with the chronology, and speeches are grouped into the debates of a bill at its stage. Every vote gets each deputy's faction at that moment, from the transition statements: the portal's faction codes are wrong for 13 % of roll-call records before 2023-11.
3. **Read.** `qwen3:8b` on Ollama reads each substantive speech without the speaker's name and faction: a stance and up to three arguments with quotes, three runs each. Code looks for every quote in the paragraph the model named, verbatim or nearly so (word alignment, similarity ≥ 0.90), and the pages show only the quotes it found.
4. **Serve.** `materialize` stores every page as JSON in PostgreSQL; a read-only minimal API serves it as it is, and a Blazor site renders it with static SSR, without scripts.
5. **Ask Claude.** A read-only MCP server gives Claude the same facts as tools, with sources and identifiers to cite, and a plugin adds the rules of answering and a check of every quote and vote number against the data before the answer is shown. With `aspire run` running, install it in Claude Code with `/plugin install askaboutrada --marketplace pflofif/AskAboutRada` and ask about a bill or a deputy ([plugin](docs/en/plugin.md), [MCP server](docs/en/mcp.md); not deployed yet).

```mermaid
flowchart LR
    P["ParlaMint-UA<br/>transcripts"] --> S["Stitch<br/>speakers, debates,<br/>votes by faction"]
    R["Rada open data<br/>deputies, agenda,<br/>roll-call votes"] --> S
    S --> L["Read<br/>local LLM + quote check"]
    S --> M["Materialize<br/>pages as JSON"]
    L --> M
    M --> A["Read-only API"] --> W["Site, Blazor SSR"]
```

The pipeline is a .NET 11 CLI with one idempotent command per stage; Aspire 13 runs it next to PostgreSQL 18.

## Why it can be trusted

- **Facts come from data, never from the model.** Votes, factions as of a date, stages and dates are joined from official sources by code with unit tests.
- **A quote is verbatim or absent.** The model sees only one speaker's paragraphs, and code rejects any quote it cannot find in them.
- **The model does not know who is speaking.** Names and factions are hidden from it; the same prompt and rules apply to everyone.
- **Uncertainty is shown, and quality is published.** `unclear` is a normal answer, every stance shows how many runs agreed, and evaluation reports are committed with each prompt change.

## In numbers (2026-11-27)

| What | How much |
|---|---|
| Transcripts | 433 sittings, 29.08.2019 – 10.11.2023, 27,775 speeches |
| Votes | 22,666 votes with 9.37 million roll-call records, up to 16.10.2026 |
| Pages | 3,308 bills and 465 deputies; every bill page opens in under 80 ms, p99 12 ms ([report](docs/en/reports/web-performance.md)) |
| The model's reading | 21 bills, 401 speeches × 3 runs of `qwen3:8b`, local, $0: no invalid output; of 3,039 quotes, 95.7 % found in the transcript and 4.3 % rejected and not shown ([report](eval/reports/en/2026-11-17-77e5ee5-speech-analysis-v2-qwen3-8b-t0.7.md)) |
| Accuracy of the reading | Dev set only (54 speeches on 5599, which the prompt was tuned on): stance right in 43 of 54, gross errors in 14 of 54, so the M3 gate is not passed ([what failed](docs/en/plans/m3-speech-analysis.md)). A number on speeches the prompt never saw comes next |
| Tests | 548: unit tests, and integration tests of the pipeline, the API, the site and the MCP server on PostgreSQL in Docker |

## Run it

You need the .NET 11 SDK, the Aspire CLI, Docker, and the ParlaMint-UA 4.0.1 corpus unpacked into `data/parlamint/` ([CLARIN.SI](http://hdl.handle.net/11356/1900)).

```bash
aspire run                         # PostgreSQL + pgvector, the API and the site at http://localhost:5290
                                   # an empty database: start "pipeline" in the dashboard (download, every stage)
aspire run --launch-profile demo   # the same, and the site shows the model's conclusions
dotnet test AskAboutRada.slnx      # needs Docker
```

The model's reading is a separate command for a local GPU with Ollama and `qwen3:8b`: `dotnet run --project src/Rada.Pipeline -- analyze --bills 5599 --runs 3 --temperature 0.7`, then `materialize`. For 5599 that is 162 calls, about an hour on a 6 GB laptop GPU. Every command and its time on the full data: [running](docs/en/running.md); how to show it in six minutes: [demo](docs/en/demo.md).

## Documentation

| Document | What is in it |
|---|---|
| [Design](docs/en/design.md) | What it shows, what the first prototype taught, the principles, limitations |
| [Data](docs/en/data.md) | The two sources, how they are stitched, the quirks of the data |
| [Architecture](docs/en/architecture.md) | The pipeline stages, the services, the database schema, the technologies |
| [Algorithms](docs/en/algorithms.md) | Linking, alignment, vote semantics, speech types, the model's reading, quote verification |
| [API](docs/en/api.md) | The page format and the endpoints |
| [Evaluation](docs/en/evaluation.md) | Gold sets, metrics, baselines and experiments |
| [Running](docs/en/running.md) | Prerequisites, every command and its time on the full data |
| [MCP server](docs/en/mcp.md) | The tools Claude can call, the format of the answers, the guards, how it was checked |
| [Plugin](docs/en/plugin.md) | Installing AskAboutRada in Claude, what the skill does, the check of quotes and numbers, the eval cases |
| [Roadmap](docs/en/roadmap.md) | Milestones, risks, open decisions |
| [Progress](docs/en/progress.md) | The state of the work and the next step |
| [AGENTS.md](AGENTS.md) | The layout of the repository and the rules for anyone changing the code |

## Limitations

- **A stance in a speech is not a vote.** A deputy may criticise a bill and still vote for it; a mismatch is a fact to check, not an accusation.
- **The model can be wrong.** Every conclusion comes with its quote and the share of runs that agree, and quality is published in the evaluation reports.
- **Errors in the data are possible.** Report a wrong quote, faction or vote through an issue labelled `data-error`. More: [design §4](docs/en/design.md#4-limitations-and-responsible-use).

## License and data

- **Code:** MIT, see [LICENSE](LICENSE).
- **Transcripts:** the ParlaMint-UA 4.0.1 corpus, CLARIN.SI, [CC BY 4.0](http://creativecommons.org/licenses/by/4.0/), handle [11356/1900](http://hdl.handle.net/11356/1900). Attribution is required when you use it.
- **Deputies, agenda, chronology, votes, bills:** [the open data portal of the Verkhovna Rada of Ukraine](https://data.rada.gov.ua/open/data). The data can be used freely with a reference to the source.
