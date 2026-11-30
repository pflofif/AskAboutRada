**English** · [Українська](../uk/running.md)

# Running

> What you need, the commands and how long each takes on the full data. How to show the result in six minutes: [demo.md](demo.md).

## 1. Prerequisites

- .NET 11 SDK and the Aspire CLI;
- Docker Desktop or Podman;
- the ParlaMint-UA 4.0.1 corpus unpacked into `data/parlamint/` ([CLARIN.SI](http://hdl.handle.net/11356/1900)). The Rada data is downloaded by the `fetch` command;
- for the model's reading only: Ollama with `qwen3:8b` on a local GPU (6 GB is enough, about an hour for bill 5599 at three runs).

---

## 2. Commands

```bash
aspire run                                         # or: dotnet run --project src/Rada.AppHost
aspire run --launch-profile demo                   # the same, and the site shows the model's conclusions
dotnet run --project src/Rada.Pipeline -- all      # every stage below; needs ConnectionStrings__rada
dotnet test AskAboutRada.slnx                      # integration tests start pgvector:pg18 through Docker
```

| Command | What it does | Full data |
|---|---|---|
| `fetch` | Rada data → `data/rada`, `data/manifest.json` (conditional requests) | 15 s; a rerun downloads nothing |
| `migrate` | database schema | — |
| `ingest-parlamint [--force]` | registry of persons and organisations, all sittings | 433 sittings, 318,643 paragraphs — 71 s |
| `ingest-rada [--force]` | deputies, faction memberships with exact times, agenda, bills, chronology with roll-call records | 513 chronology files, 9.37 million roll-call records, 1,094 memberships — 4 min |
| `link-persons` | ParlaMint persons ↔ roll-call ids | 453 → 459, 0 conflicts — 4 s |
| `align` | utterance → agenda question; vote → «За-NNN» paragraph | 26 s |
| `debates` | meanings of votes, debates with stages, speeches with types | 32 s |
| `materialize` | faction breakdown of votes at the moment of voting; bill and deputy pages | 3,308 + 465 pages — 20 s |
| `report` | [`docs/en/reports/data-quality.md`](reports/data-quality.md) | 6 s |
| `bill 5599 [--out file]` | the bill family page, built from the database as it is, without an LLM | 3 s |
| `sample-gold` | gold set templates in `eval/gold/` (does not overwrite) | — |
| `analyze --bills 5599 \| --set m3 \| --all` | arguments and stance of speeches by a local model, then `verify-quotes`; not part of `all` | 5599 — 54 calls, ≈ 30 min of GPU |
| `verify-quotes` | checks the quotes of all runs and recomputes the stances, without calls | seconds |
| `analysis-report [--temperature 0.7]` | report on an analysis configuration in `eval/reports/`, without calls | seconds |
| `export-review [--bills 5599]` | CSV for a manual review of the analysis in `eval/review/` (does not overwrite) | seconds |

A rerun of ingestion reads only the files whose SHA-256 has changed. Source errors and everything that needs a manual look go to `data/review/*.csv`.

In the Aspire dashboard the `postgres`, `api`, `web` and `mcp` resources start automatically, and `pipeline` starts with the **Start** button. The site opens at `http://localhost:5290`, the API at `http://localhost:5280` (`/api/meta`, `/openapi/v1.json` in Development).

**The MCP server for Claude** (`mcp`) listens on `http://localhost:5300/mcp`. Connect Claude Code with
`claude mcp add --transport http rada-local http://localhost:5300/mcp`; the tools, the format of the answers and the
guards are in [mcp.md](mcp.md). Or start Claude Code with the plugin, which brings the server and the rules of answering:
`claude --plugin-dir plugins/askaboutrada` ([plugin.md](plugin.md)). `tools/mcp-smoke.cs` calls a running server the way Claude would and measures every
answer:

```bash
dotnet run tools/mcp-smoke.cs -- --url http://localhost:5300/mcp --out smoke.md
```

**Page speed** is measured by `tools/bench-pages.cs`: one after another, it requests every bill page, every separate debate of the large families, every deputy, their votes, a sample of speeches and search. The result is in [`docs/en/reports/web-performance.md`](reports/web-performance.md).

```bash
# API and site in Release against the full database, then:
dotnet run tools/bench-pages.cs -c Release -- --api http://localhost:5280 --web http://localhost:5290
```

**How pages look** is checked by `tools/screenshots.cs`: it drives the Edge or Chrome already installed on the machine through the DevTools Protocol (no downloads, no packages), captures pages in tiles at the given widths in light and dark theme, and reports content wider than the screen.

```bash
# in Git Bash: MSYS_NO_PATHCONV=1, otherwise /bills/… becomes a Windows path
dotnet run tools/screenshots.cs -- --web http://localhost:5290 --out shots home=/ bill=/bills/5599 deputy=/deputies/325
```
