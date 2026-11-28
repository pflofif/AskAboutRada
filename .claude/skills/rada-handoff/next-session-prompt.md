# Template: the prompt that starts the next session

The user pastes this into a fresh session. Write it in the user's language (Ukrainian so far). Keep the five
sections; fill every `<...>`; drop what does not apply. Aim for one screen per section at most.

```text
Hi! We continue AskAboutRada, my portfolio project: <one line on what the system does>. Stack: <.NET / Aspire /
PostgreSQL versions>. <Milestones done>. Now: <milestone and phase>.

Talk to me in <language>. Code, identifiers and code comments in English only; every document in English (docs/en/)
and Ukrainian (docs/uk/), both updated in the same commit (AGENTS.md, "Languages").

## 1. Orient yourself (no code changes)
1. Read docs/en/progress.md in full, <the active plan: docs/plans/<...>-implementation.md> and AGENTS.md. From the
   design <file>, read sections <...>.
2. Check the state:
   - `git status`, `git log --oneline -10` (branch main);
   - `dotnet build AskAboutRada.slnx`, `dotnet test AskAboutRada.slnx`: <N> green expected; integration tests
     start pgvector:pg18 in Docker;
   - the container with the full database is running;
   - Ollama answers on localhost:11434 and <model> is entirely in VRAM (`/api/ps`: size_vram == size).
3. Report briefly and flag everything that differs from docs/en/progress.md. Then work without waiting, unless
   something blocks you.

## 2. My decisions
- <decisions still in force, each with its date: models and money, k and temperature, what the site shows, ...>
- You are a development assistant: code, debugging the prompt, error analysis, reading small samples as a guide.
  You are not the analyser in the pipeline; you do not fix the model's answers by hand. I label the gold sets.

## 3. Tasks of this session: <stages> from <plan>
- <Stage X>: <goal>. Steps: <...>. Done when: <measurable criterion>. Report <numbers> after it.
- <Stage Y>: <...>. Do X before Y because <dependency>.
- If time is left, continue in the plan's order. End the session with a finished step and updated docs, not a
  half-done stage.

## 4. Quality bar
- Every change to Rada.Core / Rada.Data / Rada.Pipeline / Rada.Analysis / Rada.Api / Rada.Web comes with tests.
- Warnings are errors; do not relax analyzers without a reason and an explanation.
- Check every assumption about the data with a query. Report honestly, with numbers, including what did not work.
- Neutrality: the same rules and prompts for everyone; the model does not see who speaks. A quote is verbatim or
  it is not there. A prompt change ships with a new report in eval/reports/.
- Long runs go in the background with a log (a terminal command is limited to 10 minutes); one GPU run at a time;
  no builds while Rada.Api.dll / Rada.Web.dll run.
- At the end, update docs/en/progress.md, the plan's stage status, the design if it changed (each in both languages),
  and docs/en/reports/data-quality.md (`report` writes both languages) if the data changed.

## 5. Working rules
- Work straight in main (no feature branches, no pull requests), logical commits; messages in English, lower
  case, in the style of the history, with the trailer `<Co-Authored-By line>`. Push main at the end of the
  session once the build and all tests are green; never force-push.
- Do not edit applied migrations; add new files.
- Without my consent, do not touch: stash@{0}, tag v1-prototype, backup_rada.sql, Docker volumes
  askaboutrada_postgres_data and askaboutrada_redis_data. Never print an API key.
- Network only for what is not available locally, and say what and why. New Ollama models only with my consent.
- If you cannot verify something or make an assumption, say so.
```
