---
name: rada-long-run
description: Start, watch, estimate, stop and resume long local-LLM jobs in AskAboutRada - the pipeline's `analyze` and the research spike m3_local_llm.py on Ollama - on this machine's 6 GB GPU, and run the steps that follow a run (materialize, analysis-report, export-review, report). Use before any model run, when the user asks how a run is going, how long is left, whether it can be stopped or paused without losing work, or to continue it later; also when Ollama stops answering after the laptop slept.
---

# Long model runs

## Ground rules

- Only local models through Ollama; the project spends $0. No cloud calls and no API keys. `ollama pull` only
  with the user's consent: every model is gigabytes.
- One GPU job at a time. Builds and tests slow a run down, so keep them away from runs whose timing matters.
- Never close the user's programs that hold VRAM (game clients, launchers, overlays, browsers). Name them and let
  the user decide.
- A shell command is limited to 10 minutes. Anything longer runs with `run_in_background` and a log, never with
  `&` (it would lose the completion notice). Wait for the notification instead of polling in a loop.

## 1. Preflight

```bash
bash .claude/skills/rada-long-run/scripts/gpu-check.sh
```

It is read-only. It shows the Ollama version, the loaded models and their share in VRAM, GPU memory and the
processes on the GPU. `qwen3:8b` on the RTX 4050 (6 GB) with `num_ctx` 4096 runs at about 27 tokens/s when it is
entirely in VRAM. At 76-85 % it runs at about half that speed. `analyze` also warns after its first answer.

- Ollama does not answer and is not running: start `ollama serve` with `run_in_background`.
- Ollama answers `/api/version` but calls hang, usually after the laptop slept: stop only the
  `ollama.exe runner ...` process (ask first). The server starts a new runner. Leave the server and the models
  alone.

Estimate before you start, without calls, and tell the user the number of calls and the hours:

```bash
. .claude/skills/rada-db/scripts/rada-env.sh && dotnet run --project src/Rada.Pipeline -- analyze --set m3 --runs 3 --temperature 0.7 --dry-run
```

Scopes: `--bills 5599 [more]`, `--set m3` (5599 and 20 more families), `--all`. A run of several hours is the
user's call, usually overnight. `--max-calls N` and `--max-minutes N` cut a bounded slice; the next run goes on
from there.

## 2. Start

Run `analyze` from a published copy outside the repo's `bin/`, so the code can still be rebuilt and tested
while it runs:

```bash
dotnet publish src/Rada.Pipeline -c Release -o "$S/pipeline-run" -v q -nologo
mkdir -p data/logs
```

Then, with `run_in_background`:

```bash
. .claude/skills/rada-db/scripts/rada-env.sh && "$S/pipeline-run/Rada.Pipeline.exe" analyze --set m3 --runs 3 --temperature 0.7 > data/logs/analyze-m3-$(date +%F).log 2>&1; echo "exit $?"
```

- Logs go to `data/logs/<command>-<scope>-<yyyy-mm-dd>.log`. `data/` is not in git, but unlike the scratchpad it
  survives the session.
- The spike, also with `run_in_background`, keeps its outputs in `data/spikes/<topic>-<date>/`:
  `python -I -X utf8 research/spikes/m3_local_llm.py $D/sample.json $D/draftN.jsonl --prompt draftN [--ids file] [--runs k --temperature T] > $D/draftN.log 2>&1`
- Both keep Windows awake while they run.

## 3. Watch: "how is it going, how long is left?"

```bash
python -I -X utf8 .claude/skills/rada-long-run/scripts/eta.py data/logs/analyze-m3-2026-11-16.log
```

It reports calls done out of the total (across resumes), seconds per call over the last 20 calls and over the
whole log, the time left and the clock time it should end, outcomes (ok, invalid, error, repaired), VRAM warnings,
the verify-quotes summary once the run ends, and a warning when the log has not moved for a while.

The time left uses recent calls, so it follows changes of speed: the user lowering the laptop's power mode, another
program taking VRAM, or a build. When the speed drops, run `gpu-check.sh` again and say why.

## 4. Stop and resume

Stopping loses at most the call in flight. `analyze` stores every call as soon as it returns, keyed by the
speech text hash, prompt, model, settings and run number, and the next run skips what is stored. The spike
appends to its `.jsonl` and also continues where it stopped.

Stop (PowerShell, after the user asked):

```powershell
Get-Process -Name Rada.Pipeline -ErrorAction SilentlyContinue | Stop-Process -Force -Confirm:$false
Get-CimInstance Win32_Process -Filter "Name='python.exe'" | Where-Object { $_.CommandLine -like '*m3_local_llm*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -Confirm:$false }
```

A stopped background task reports exit code 255; that is expected. To free the VRAM as well:
`curl -s localhost:11434/api/generate -d '{"model":"qwen3:8b","keep_alive":0}'`.

Resume with the same command, appended to the same log after a marker that `eta.py` understands:

```bash
echo "=== resumed $(date) ===" >> "$LOG" && . .claude/skills/rada-db/scripts/rada-env.sh && "$S/pipeline-run/Rada.Pipeline.exe" analyze --set m3 --runs 3 --temperature 0.7 >> "$LOG" 2>&1; echo "exit $?"
```

The scratchpad is per session: in a new session, publish the copy again before resuming.

## 5. After the run

`analyze` runs `verify-quotes` by itself; the end of the log has the share of rejected quotes per
configuration. Then run, in order:

```bash
P="$S/pipeline-run/Rada.Pipeline.exe"; . .claude/skills/rada-db/scripts/rada-env.sh
for c in materialize analysis-report "export-review --bills 5599" report; do echo "=== $c"; $P $c 2>&1 | grep -vE '^\s*$' | tail -6 || break; done
```

- `materialize` puts on the pages only the configuration in `Analysis:Pages` (`src/Rada.Pipeline/appsettings.json`).
  Another configuration needs an override, for example `Analysis__Pages__Temperature=0`.
- `analysis-report` writes `eval/reports/en/<date>-<sha>-<prompt>-<model>-t<T>.md` and the same name in `eval/reports/uk/`.
  Commit both; a prompt change without a new report breaks the rules in AGENTS.md.
- `export-review` writes `eval/review/<families>-<prompt>-<model>-t<T>.csv` and never overwrites a file, which may
  already hold the user's verdicts. Rename the old one if a fresh file is needed.
- `report` regenerates `docs/en/reports/data-quality.md` and `docs/uk/reports/data-quality.md`.

Check the gates of the milestone plan (M3: invalid ≤ 1 %, rejected ≤ 5 %, a rerun makes 0 calls), record the
numbers in `docs/en/progress.md` and the plan (both languages), and tell the user what is left for them, such as the
manual review.
