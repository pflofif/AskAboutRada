---
name: rada-db
description: Work against the full AskAboutRada database in the local Aspire PostgreSQL container - export ConnectionStrings__rada for pipeline commands, run SQL to check an assumption about the data, export rows for analysis, and measure a rerun of pipeline stages before and after a logic change. Use whenever a command needs the real database, whenever a claim about the data needs a query rather than belief, or when rerunning stages (debates, align, materialize, report and so on) on full data.
---

# Full database

The full database (2+ GB) lives in a Docker container that the AppHost created. Tests never use it: they
build their own from `tests/fixtures/` in Testcontainers.

## Connect

Every Bash call starts a fresh shell, so source the env script at the start of each command that needs the
database:

```bash
. .claude/skills/rada-db/scripts/rada-env.sh && q -c "select count(*) from speeches"
. .claude/skills/rada-db/scripts/rada-env.sh && q -At -c "select max(finished_at) from pipeline_runs"   # bare values
. .claude/skills/rada-db/scripts/rada-env.sh && q -A -F $'\t' < query.sql > "$S/out.tsv"                 # file in, TSV out
. .claude/skills/rada-db/scripts/rada-env.sh && dotnet run --project src/Rada.Pipeline -- report         # uses ConnectionStrings__rada
```

The script finds the `pgvector/pgvector:pg18` container named `postgres-<hash>` (override with
`RADA_PG_CONTAINER`), starts it if needed, reads the generated password and the random host port, exports
`ConnectionStrings__rada` and defines `q` (psql in the container; extra arguments go to psql; stdin works).

- Never print the password or the connection string, not in logs, not in answers.
- A container named plain `postgres` (`ankane/pgvector`) and the volumes `askaboutrada_postgres_data`,
  `askaboutrada_redis_data` belong to v1. Do not touch them.
- No container at all: `aspire run` creates it. An empty database is filled by
  `dotnet run --project src/Rada.Pipeline -- all` (about 7 minutes on full data, close to the 10-minute command
  limit, so run it in the background with a log).
- To get rows onto the host, use `q -c "\copy (select ...) to stdout with csv header" > "$S/file.csv"`.

## Know the data before you query it

Read `docs/en/progress.md` §4 (data quirks) before you draw a conclusion. The most expensive mistakes so far:

- A faction at a moment comes from `faction_memberships`, bounded by the mandate. It never comes from
  `vote_records.faction_code`, which is wrong for 13 % of votes before 2023-11.
- Times are Kyiv local time (`timestamp` without time zone).
- A bill family is the main number plus its alternatives, revisions and resolutions, told apart by suffixes; the
  role comes from the last suffix component (§4 item 3 lists the forms).
- Vote codes: 0 absent, 1 for, 2 against, 3 abstained, 4 did not vote, 5 present.

Tables by origin (run `q -c '\d+ <table>'` before using an unfamiliar one):

| Origin | Tables |
|---|---|
| Provenance | `source_snapshots`, `ingested_files`, `pipeline_runs` (stage, status, `stats` jsonb) |
| ParlaMint | `persons`, `person_names`, `orgs`, `org_relations`, `affiliations`, `sittings`, `utterances`, `segments`, `stage_notes` |
| Rada open data | `deputies`, `person_links`, `rada_factions`, `faction_memberships`, `agenda_questions`, `question_reporters`, `chron_events`, `vote_events`, `vote_records`, `bills`, `bill_passings` |
| Built by stages | `debates`, `speeches`, `vote_faction_tallies` |
| Pages (served as they are) | `bill_pages`, `deputy_pages`, `speech_analysis_pages` |
| Speech analysis (M3) | `analysis_runs`, `stances`, `arguments` |

## Check an assumption

1. Write one query per claim. Report each number together with what it counts: the denominator, the period
   and the filter.
2. Look at sample rows, not only at counts.
3. When the source data is wrong, the pipeline reports it in `data/review/*.csv` and its numbers go to the stage
   statistics. Record the quirk in `docs/en/progress.md` §4 (both languages). Do not hide it.

## Rerun stages with numbers before and after

Use this flow when a change to `Rada.Core` logic (alignment, linking, debates, vote semantics) alters what
the stages build:

1. Reproduce the case in a fixture test (`tests/fixtures/` covers 2021-07-01 and 2021-09-23 around bill 5599),
   then fix it without any person- or faction-specific rule. The tests must pass (rada-verify).
2. Take a snapshot before the rerun. Save the last successful statistics of each stage; stopped runs stay
   `running` with no `finished_at`, so filter on status:

   ```sql
   select distinct on (stage) stage, finished_at, stats
   from pipeline_runs where status = 'succeeded' order by stage, finished_at desc;
   ```

   Also `\copy` the exact mapping you are changing (for example speech → amendment) to the scratchpad.
3. Rerun the changed stage and everything downstream of it, in order:
   `fetch → migrate → ingest-parlamint → ingest-rada → link-persons → align → debates → materialize → report`.
   A stage that ends within 10 minutes runs in the foreground. `ingest-* --force` and `all` run in the background
   with a log.
4. Take the snapshot after the rerun and diff them with a Python script in the scratchpad: rows changed, cases
   now right, new mismatches. Run `git diff docs/en/reports/data-quality.md`.
5. Report the numbers before and after to the user, including what got worse. Record them in
   `docs/en/progress.md` §3 and §4 and in the plan, in both languages (`docs/en/` and `docs/uk/`).

Side effects to check:
- `debates` changes the `speech_id` of amendment speeches. Exports from the old database state (for example the
  spike sample) no longer match. Export them again.
- Analyses survive `debates`, because they are keyed by their input. `verify-quotes` reports
  "N runs belong to speeches that changed"; read that number.
- `materialize` puts on the pages only the analyses of the configuration in `Analysis:Pages`
  (`src/Rada.Pipeline/appsettings.json`). Override it for one run with an environment variable, e.g.
  `Analysis__Pages__Temperature=0`.
- Never run the CLI on `tests/fixtures/` in place: it would write `data/review` into the fixtures. Copy them to
  the scratchpad first.
