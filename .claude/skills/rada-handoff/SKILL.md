---
name: rada-handoff
description: Close or pause an AskAboutRada work session properly - record what was done and measured in docs/en/progress.md, the active plan and the design, regenerate reports whose inputs changed, commit in the repository's style straight to main and push it once the tests are green, and write the prompt that starts the next fresh session. Use when the user wants to finish or pause, asks for a document for the next phase or a prompt for a new session, asks whether to continue here or start a new session, or when a stage of the plan is complete.
---

# Session handoff

A session ends with a finished step and updated docs, never with a half-done stage and stale docs. The next
session, and anyone else, starts from `docs/en/progress.md`.

## 1. Update the docs

Every document exists in English (`docs/en/<path>.md`) and Ukrainian (`docs/uk/<path>.md`) with the same sections and numbers
(AGENTS.md, "Languages"). Update both versions of every document you touch, in the same commit; identifiers stay in
backticks, and data (speech quotes, bill titles, prompts) is never translated. Below, `docs/en/progress.md` means both
`docs/en/progress.md` and `docs/uk/progress.md`, and so on.

**`docs/en/progress.md`**
- Header blockquote: put a new dated summary of this session first (same wording pattern as the existing one:
  updated on <yyyy-mm-dd>, session N, what was done) and keep the older days after it, shorter.
- §2 environment: SDK, containers, models, Ollama, anything left uncommitted.
- §3 numbers measured on full data, each with its date; the test count per project.
- §4 new data quirks (continue the numbering), §5 new engineering pitfalls, §6 debt added or paid.
- §7, its first subsection (immediate steps): the expected test count and the very next step, precise enough to
  start from.

**Active plan** (`docs/en/plans/*-implementation.md`): mark the stage "— ✅ <date>", add a "done" blockquote
in the style of the stages already marked, with commits and numbers, and update section 1 (where we are now).

**Design** (`docs/en/plans/m3-speech-analysis.md` or the milestone's design): only where what was built differs from
the design; measurements go to its section 1.

**Other files, only when their subject changed**
- `docs/en/roadmap.md` when a milestone moves, `docs/en/running.md` when a command or its time changes, and the
  status line and "In numbers" of `README.md` when those numbers change; the README stays short (the idea and the
  main points), details go to the topic docs.
- `AGENTS.md`: a new command in "Commands", a new rule in "Rules".
- Data changed: run `report` (rada-db). A prompt changed: a new `eval/reports/` file (rada-long-run). Pages or
  the API changed: run the benchmark (rada-site).

Write numbers with units and dates, including what did not work, and say what was not verified. Before
committing, check that each pair still has the same headings in the same order and that each version's links point
to documents in its own language.

Editing tips: in big Ukrainian files use Edit with a unique anchor. For many replacements, a Python script in the
scratchpad that asserts each old string occurs exactly once works well. Never put escape sequences (`\n`,
` `) in a Bash heredoc: the Bash tool decodes them into the file.

## 2. Commit and push

- Commit straight to `main` (AGENTS.md, "Workflow"): no feature branch, no pull request. Check with
  `git status --short` first.
- Logical commits: code with its tests in one commit; the docs and the numbers that record a stage in a separate
  "record ..." commit.
- Message: English, lower case, imperative, in the style of `git log --oneline -20`. Examples from history:
  `add analysis-report and export-review, and prompt v2`, `make a quote check a closed hierarchy: exact, snapped
  or rejected`, `record m3 stage h: the m3 set with prompt v2 and its report`, `measure the quote edit as draft7
  and keep prompt v1`. The body says why, with numbers.
- End the message with the `Co-Authored-By` trailer that the session's attribution reminder gives.
- Stage explicit paths (`git add src/... tests/...`), not `git add -A`. Commit with `git commit -q -F - <<'EOF'`.
  "LF will be replaced by CRLF" warnings are harmless.
- `data/` is ignored. Commit an `eval/review/*.csv` only when the user wants it: it may hold their verdicts.
- Once everything is committed and `rada-verify` is green (build and all tests), push: `git push origin main`.
  Never force-push. If the build or a test is red, do not push; say so in the handoff.
- Never touch `stash@{0}`, the tag `v1-prototype`, `backup_rada.sql`, or the Docker volumes
  `askaboutrada_postgres_data` and `askaboutrada_redis_data` without the user's consent.

## 3. Continue here or start fresh?

Recommend a fresh session when the context has been compacted, when the next work is a new stage or phase, or
when the session has run for days. Recommend staying when a run started in this session is still going and its
background notification will arrive here.

## 4. Write the next session's prompt

Fill in [next-session-prompt.md](next-session-prompt.md) and give the result to the user as one code block in
their language, ready to paste. Point to documents instead of copying them, keep only decisions that still hold,
and state the expected numbers (test count, container, model in VRAM) so the next session can check them.
