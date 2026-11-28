---
name: rada-status
description: Orient in AskAboutRada and report where the work stands - what is done, what is running, what comes next, what waits on the user, and what can be done right now without the GPU or a long run - and flag where the handoff docs disagree with the repository. Use at the start of a session, when the user asks where we are, what was done, what's next, what we are doing at all, or what can be done now, and before planning new work. Read-only.
---

# Project status

This skill changes nothing: no code, no docs, no commits.

## 1. Read the handoff, not the whole repository

1. `docs/en/progress.md`: the header blockquote (the latest sessions, newest first), the §2 environment table and §7
   (next steps). This is the handoff file between sessions and the source of truth for decisions.
2. The active plan, `docs/en/plans/*-implementation.md`: section 1 (where we are now), the stage headings (✅ marks
   done) and the gates.
3. `AGENTS.md` for the rules. The milestones are in `docs/en/roadmap.md` (`grep -n "^### M[0-9]"
   docs/en/roadmap.md`); the design is in the topic docs of `docs/en/`; read only what the question needs.

## 2. Check reality against the docs

```bash
git status --short; git log --oneline -15; git stash list
docker ps --filter "ancestor=pgvector/pgvector:pg18" --format '{{.Names}} {{.Status}}'
curl -s -m 5 localhost:11434/api/version; echo
```

Running jobs (PowerShell):

```powershell
Get-CimInstance Win32_Process | Where-Object { $_.Name -notin 'bash.exe', 'sh.exe', 'powershell.exe', 'pwsh.exe' -and $_.CommandLine -match 'Rada\.(Pipeline|Api|Web)|m3_local_llm|ollama' } | Select-Object ProcessId, Name, @{n='Started';e={$_.CreationDate}} | Format-Table -AutoSize
```

If a model run is going, get its progress with
`python -I -X utf8 .claude/skills/rada-long-run/scripts/eta.py <log>`; the log path is in `docs/en/progress.md` or
the plan.

Look for:
- commits newer than the date in the header of `docs/en/progress.md` that the docs do not mention;
- `docs/en/progress.md` and `docs/uk/progress.md` saying different things (the same for any other pair a question
  touches): both versions must agree;
- uncommitted or untracked files, and whether they look like the user's work (for example verdicts in
  `eval/review/*.csv`);
- a container, Ollama or a model run in a different state than the docs say.

Build and run the tests only if the user or the session prompt asks for it (rada-verify); the expected count is
in §7.

## 3. Answer in the user's language, short

| Section | What goes in it |
|---|---|
| Done | Since the last handoff, with commits and the measured numbers and their dates |
| Now | Running jobs with progress and time left; uncommitted work |
| Next | The next steps of the plan, in order, each with what "done" means |
| Waiting on you | What only the user can do or decide: a manual review (`eval/review/`), gold labelling (`eval/gold/`), consent to network access, a model download, anything that costs money, an overnight run |
| Possible right now without the GPU | Steps of the plan and items of the debt list (`docs/en/progress.md` §6) that need no model calls and no long run |
| Docs vs reality | Every mismatch found in step 2, or "none" |

When the user asks what the project does at all, explain it in plain words first: the pipeline stitches ParlaMint
transcripts to the Rada's votes, the model only reads speeches, and code checks every quote. Then say where the
current milestone fits.

Quote numbers from the docs with their dates, and say which ones you did not check.
