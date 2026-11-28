**English** · [Українська](../uk/skills.md)

# Skills for agents

> Skills are instructions for an agent, kept in `.claude/skills/<name>/SKILL.md`. Each one describes a single task that sessions did again and again: how to do it on this machine, with which commands, and which traps were already hit. The skills themselves are in English; this file tells people and agents which skills exist, when to use them and how to run their scripts by hand.
> The state of the project is in [progress.md](progress.md), the rules in [AGENTS.md](../../AGENTS.md), the design in [design.md](design.md), the topic docs next to it and [plans/](plans/). The skills copy none of it; they point there.

## Why

The list comes from the transcripts of the sessions of 2026-10-24 … 2026-11-17 (M3). What repeated most:

- connecting to the database in the container and running SQL — about 87 commands, in every working session;
- watching a long model run (the tail of the log, counting what is left) — about 73 commands; on top of that, the user asked seven times how a run was going, or asked to stop or continue it;
- checking `progress.md` and reporting "where we are" — six such questions;
- building and testing with filtered output — about 90 runs;
- runs of prompt drafts in the spike and `compare.py` — about 70;
- starting the site, taking screenshots of pages, stopping the processes that hold `bin/`;
- updating the docs at the end of a session and writing the prompt for the next one.

Each time the agent pieced the same commands together again, and sometimes hit known traps once more (Git Bash rewrites `/bills/…`, Release does not build while the site runs, the model only partly in VRAM). A skill keeps the way that works.

## The list

| Skill | When to use it | What it changes | Scripts |
|---|---|---|---|
| `rada-status` | Start of a session; questions such as "where are we", "what's next", "what can we do without the GPU" | Nothing | — |
| `rada-verify` | After a code change, before a commit, at the start of a session to check the test count | Only `bin/` and `obj/` | — |
| `rada-db` | Anything that needs the full database: the connection string for the pipeline, checking an assumption about the data, rerunning stages with numbers before and after | The database, only through pipeline stages | `scripts/rada-env.sh` |
| `rada-site` | Looking at the site in a browser: screenshots at 1280 and 390 px in light and dark themes, the benchmark | `docs/{en,uk}/reports/web-performance.md` (benchmark only); `docs/images/` (screenshots for the README) | `scripts/stop-site.ps1` |
| `rada-long-run` | Any model run in Ollama: preparation, time estimate, start, progress, stop, resume, the steps after the run | Runs in the database, `data/logs/`, `eval/reports/`, `eval/review/` | `scripts/gpu-check.sh`, `scripts/eta.py` |
| `rada-prompt-iteration` | A defect in the model's analysis or a proposed prompt change; releasing a new prompt version | The spike, `src/Rada.Analysis/Prompts/`, `PromptCatalog`, tests, docs | — |
| `rada-handoff` | End or pause of a session, a finished stage of the plan, a request for the prompt of a new session | `docs/`, commits, the push of `main` | `next-session-prompt.md` (template) |
| `csharp-15` | New features of C# 15 and the compiler errors that come with them | — | — |

`csharp-15` is a general language reference, not tied to the project. The others have the `rada-` prefix and know the specifics of this repository.

## How an agent uses them

Claude Code reads the descriptions of all skills when a session starts. When a request fits a description, the agent loads the full text of that skill by itself. A person can call a skill explicitly: `/rada-status`, `/rada-long-run`.

Other agents (Codex, Copilot and so on) do not pick up skills by themselves. For them `SKILL.md` is plain Markdown to read before the matching task. [AGENTS.md](../../AGENTS.md) has a table with the same list.

The skills refer to each other. For example, `rada-site` and `rada-long-run` take the connection string from the `rada-db` script, and `rada-verify` stops the site with the script from `rada-site`.

## Typical scenarios

| Situation | Order |
|---|---|
| Start of a session | `rada-status`; if the session prompt asks to build the solution and run the tests, `rada-verify` |
| A change to logic in `Rada.Core` (linking, tying speeches to items, vote semantics) | a fixture test → `rada-verify` → `rada-db`: snapshot before, rerun of the stages, snapshot after → `rada-handoff` |
| A change to the site or the page contract | `rada-verify` → `rada-site`: screenshots of the pages the change touches |
| The model gets things wrong (quotes, stance, sarcasm) | `rada-prompt-iteration` → `rada-long-run` to run the set → `rada-handoff`: report and docs |
| An overnight run | `rada-long-run`: GPU check, `--dry-run` estimate, start; in the morning, `eta.py` and the steps after the run |
| End of a session | `rada-handoff` |

## Scripts by hand

The scripts also run without an agent, from the repository root in Git Bash:

```bash
# The full database: exports ConnectionStrings__rada and defines q (psql in the container).
# Source the file with a dot; do not execute it.
. .claude/skills/rada-db/scripts/rada-env.sh
q -c "select count(*) from speeches"
dotnet run --project src/Rada.Pipeline -- report

# Is the machine ready for a model run: Ollama, the model's share in VRAM, processes on the GPU. Read-only.
bash .claude/skills/rada-long-run/scripts/gpu-check.sh

# Progress of a long run: calls done, speed, calls left and when it will end.
python -I -X utf8 .claude/skills/rada-long-run/scripts/eta.py data/logs/analyze-m3-2026-11-16.log
```

In PowerShell:

```powershell
# Stops the API and the site started from bin/ (Rada.Api.dll, Rada.Web.dll); leaves Rada.Pipeline alone.
powershell -NoProfile -File .claude/skills/rada-site/scripts/stop-site.ps1
```

What to know about each:

- `rada-env.sh` looks for the container with the image `pgvector/pgvector:pg18` named `postgres-*` (the AppHost creates it) and starts it if it is stopped. Aspire generates the password and the port; the script never prints them. Another container can be set with the `RADA_PG_CONTAINER` variable. The container `postgres` with the image `ankane/pgvector` is left over from v1 and is not the one.
- `gpu-check.sh` stops, unloads and pulls nothing. It only names the programs that take VRAM (game clients, overlays, browsers).
- `eta.py` understands the log of `analyze` and the log of the spike `m3_local_llm.py`. A resumed run appends to the same log after a line `=== resumed …`, and the script adds the parts up. It takes the speed from the last 20 calls, so it notices when the laptop goes into a quiet power mode or another program takes the GPU.
- `stop-site.ps1` may need permission in Claude Code's auto mode: the classifier treats stopping processes as a risky action.

## What the machine needs

- Docker with the container of the full database (`aspire run` creates it; `all` fills an empty one).
- Ollama on `localhost:11434`, for `rada-long-run` and `rada-prompt-iteration`.
- Python 3.11 and Git Bash (for `.sh`) on Windows.
- Edge or Chrome, for screenshots of pages.

The skills were written for the author's machine: Windows, an RTX 4050 with 6 GB. The model's speed, the 10-minute limit per command and the browser paths are about that machine. On another one the same commands work, but the times and the advice about VRAM will differ.

## How to add or change a skill

1. A folder `.claude/skills/<name>/` with a `SKILL.md` file; next to it, `scripts/` and reference files if they are needed.
2. Frontmatter: `name` is the folder name (kebab-case; project skills start with `rada-`), and `description` says what the skill does and when to use it. The agent decides from this description whether to load the skill, so list the situations and the user's typical questions.
3. The language is English: the skill's text, its scripts and their comments. The documents the skill points to are bilingual (AGENTS.md, "Languages"), and this guide for people has both versions: `docs/en/skills.md` and `docs/uk/skills.md`.
4. Do not copy the state of the project or the rules: point to `docs/en/progress.md`, `AGENTS.md` and the plans. A skill describes the way of working and the traps that the code does not show.
5. Scripts are read-only by default, never print passwords or connection strings, and are tested on real data before a commit. `.sh` files are stored in git with LF (`.gitattributes`).
6. When a workflow changes (a command, a path, a gate threshold), update the skill in the same commit as the code. A new skill gets a row in the table above and in the Skills section of [AGENTS.md](../../AGENTS.md).

## Limits

- A skill is an instruction, not a guarantee. If a request does not match the description, the agent may not load it; then name the skill explicitly.
- Skills do not replace the user's decisions: expensive or long runs, model downloads, network access and the manual labelling of gold sets are agreed with the user, as before.
