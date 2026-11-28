# CLAUDE.md

The instructions for agents in this repository are in [AGENTS.md](AGENTS.md): read it first. It is the single
source; this file repeats only the rules that are easiest to miss.

## Languages (AGENTS.md, "Languages")

- **Documentation is bilingual and both languages are required:** `docs/en/<path>.md` in English (the language
  of developers) and `docs/uk/<path>.md` in Ukrainian (the language of the audience): the same tree, file names,
  sections and numbers, and a language switch on the first line. Root exceptions: `README.md` ↔ `docs/uk/README.md`,
  `AGENTS.md` ↔ `docs/uk/agents.md`. Change both in the same commit. Generated reports write both trees.
- **Never translate data:** quotes from speeches, bill titles, faction names, the model's output and prompts.
- **Code comments, identifiers, log and commit messages are in English only.**
- **Skills** (`.claude/skills/`) are English only; their guide for people is `docs/en/skills.md` / `docs/uk/skills.md`.
- **Talk to the project owner in Ukrainian.**

## Where to start

- State of the work and the next step: `docs/en/progress.md` (the `rada-status` skill).
- Repeated workflows (database, build and tests, site, model runs, prompt changes, handoff): the `rada-*` skills,
  listed in AGENTS.md, "Skills".
