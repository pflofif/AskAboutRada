**English** · [Українська](../../uk/plans/ef-core.md)

# EF Core: the schema and the data access of Rada.Data

> The plan of 2026-12-07, accepted the same day. It comes before S8 of the MVP ([mvp.md](mvp.md)), which adds
> data-layer code. State and pitfalls are in [../progress.md](../progress.md).
>
> **Steps 0–2, 2026-12-07.** References in `data/ef-baseline/` (outside git): the dump restores into a copy equal to the
> full database in all 33 tables; a rerun of every database stage with the old code reproduces the full database
> apart from build times and the identity numbers of `affiliations` and `org_relations`, which are refilled on every
> run; 549 tests; `bench-pages` (API p50: bill page 2 ms, a deputy's votes 20 ms). The model and `Baseline` build the
> schema of 0001–0010 (`SchemaTests`); `DatabaseMigrator` adopted the full database, data unchanged. 561 tests.
>
> **Steps 3–6, 2026-12-07: done.** Every store works through the context; `ReportStore` runs report SQL of any shape on
> the context's connection. Two findings: `SqlQuery<T>` maps columns by property name, and the naming convention does not
> reach its types, so every column of that SQL is aliased (`AS "RadaId"`); the provider writes an array's `Contains` as
> `@>` and an overlap as `&&`, so lookups by a page's numbers are LINQ and keep the GIN index. The gates of §5:
> 1. 561 tests before the SQL migrations went, 551 after (their own tests went with them).
> 2. `SchemaTests` (now deleted with the SQL migrations) compared the two schemas through `pg_dump`.
> 3. The full database adopted: all 33 tables unchanged.
> 4. Every database stage rerun on two copies of the full database, one with the old code and one with the new: the
>    same 31 tables, pages, review CSVs, gold templates, `export-review` and reports, apart from build times.
> 5. The API's 35 reference answers and the MCP server's 37 the same, byte for byte.
> 6. `bench-pages`: p50 the same or lower everywhere (a deputy's votes in the API 19 ms against 20, a speech 10 ms
>    against 11); p95 2–6 ms higher (a speech 20 ms against 17, a deputy's votes 41 ms against 38): EF Core costs a
>    little per query, and the pages make as many queries as before. No page is near the 300 ms target. Stages, old and
>    new in turn on a quiet machine: `materialize` 17.3 s against 16.2 s inside the stage (+7 %; the process 2 s more,
>    EF Core builds its model at start), `ingest-parlamint` 81 and 92 s against 76 and 83 s (+9 %, the plans of its
>    deletes are the same), `ingest-rada` 291 s against 326 s.
> 7. The MCP server's session still refuses writes.
>
> The SQL migrations were deleted after the gates. `schema_migrations` stays in the full database as its history; a
> database those migrations built and no build adopted is refused, with the commit that adopts it (129c6f6).

## 1. Goal

Move the schema, the migrations and the simple queries of `Rada.Data` to EF Core 10 (LTS) with the Npgsql provider,
and lose nothing: no row of the full database, no index, no speed on the pages that matter.

Today the schema exists only in ten hand-written SQL migrations, and the code reads results by column number (370
calls such as `reader.GetString(3)` in `src/`): the compiler does not know the schema, and a reordered `SELECT` can
mix up values of the same type. EF Core gives a typed model of the schema, generated migrations and mapping by name.

**Done when:** the gates of §5 pass in the tests and on the full database, and the documents describe the new layer.

## 2. Decisions (2026-12-07)

- **A hybrid, not "everything in LINQ".** EF Core owns the schema, the migrations and the simple reads and writes.
  - Bulk loading stays binary `COPY` (9.4 million roll-call records, 319 thousand paragraphs; `SaveChanges` is an
    order of magnitude slower or more), run on the connection and in the transaction of the `DbContext`.
  - Queries tuned for a plan (a deputy's votes: the ids as a parameter, the covering index of 0008) and queries LINQ
    cannot express (`WITH ORDINALITY`, `DISTINCT ON`, `LATERAL`, `FILTER`, functions over `json`, the trigram
    operator `<%`, joins on a membership's time range) stay SQL, run through `Database.SqlQuery<T>` / `FromSql`, so
    EF maps their rows.
- **EF Core 10 (LTS), not 11.** The Npgsql provider 11 needs Npgsql 11, while Aspire.Npgsql 13.6.5, the latest, is
  built on Npgsql 10; EF Core 10 keeps the driver on 10.0.x (10.0.3 → 10.0.4). Moving to 11 is a version bump once
  Aspire moves.
- **Entities are a persistence model in `Rada.Data`.** The domain types of `Rada.Core` stay free of IO; the stores
  map entities to them.
- **Stores take a pooled `IDbContextFactory<RadaDbContext>`** and create a context per call, as they open a
  connection per call today. The context sits on the existing `NpgsqlDataSource`, so the connection options stay:
  the read-only session and the statement timeout of the MCP server, `jit=off`.
- **Before S8**, which writes new data-layer code (a database from the fixtures with stored model answers).
- **The SQL migrations move to `Migrations/Legacy/`** and are deleted once every gate of §5 has passed, together
  with the test that adopts a legacy database.

## 3. What does not change

Table, column, index and constraint names; the column types (`timestamp` without time zone for Kyiv time, `json` for
pages, `jsonb` for the model's output); the deliberate absence of foreign keys (`chron_events.question_id`, the
analysis tables); the page contract; the answers of the API and the MCP server; the idempotence of stages.

## 4. Steps

| # | Step | Done when |
|---|---|---|
| 0 | **Safety net.** A `pg_dump -Fc` of the full database into `data/backups/` (outside git). References taken with the current code: the schema of a fresh database after 0001–0010; the row count and a content hash of every table of the full database; the API's answers for a fixed set of URLs; `mcp-smoke`; `bench-pages`; on a copy of the full database, `debates`, `materialize` and `report` rerun, with their times and the hashes of what they wrote | the dump restores; the references are in `data/ef-baseline/` |
| 1 | **Model and baseline migration.** Packages, `RadaDbContext`, one `IEntityTypeConfiguration<T>` per table (scaffolded from a database after 0001–0010, then cleaned up; the comments of the SQL files move into them), an EF migration `Baseline`. Three of its parts are written by hand, because EF Core cannot express them: the two `UNIQUE NULLS NOT DISTINCT` constraints over a nullable column (a key in EF Core cannot hold one) and the unused `vector(1024)` column | a database built by `Baseline` has the schema of one built by 0001–0010 (`pg_dump --schema-only`, no difference apart from the history tables); no pending model changes |
| 2 | **Adopting a legacy database.** A migrator under the same advisory lock: if `schema_migrations` exists, it must hold exactly 0001–0010 with their checksums, otherwise it refuses; `Baseline` is then recorded as applied without running; then `MigrateAsync`. A database with migrations the build does not know is refused. A snapshot test of every migration's SQL replaces the checksum check that EF lacks | tests: a fresh database; a legacy database with the fixtures adopted with its data unchanged, a second run doing nothing; a changed checksum refused; a newer database refused |
| 3 | **Stores on the context**, one per commit with the tests green: Provenance and IngestedFiles, Link, OpenData and ParlaMint, Align, Debates, Analysis, AnalysisReview, Materialize, Pages, Mcp, Report. The SQL of every new LINQ query is checked with `ToQueryString()` and `EXPLAIN` on the full database. `Sql.Command` goes at the end | no `NpgsqlCommand` left outside `COPY` and the migrator |
| 4 | **Gates** (§5): the full database adopted, the rest on copies of it | all pass |
| 5 | **Documents**, both languages: AGENTS.md (layout, rules), architecture §2–3, the skills whose commands changed, progress | — |
| 6 | **Legacy SQL deleted** with the adoption test and the legacy branch of the migrator | the tests pass |

## 5. Gates: nothing lost

1. Every test passes (549 before the change).
2. The schema of a database built by EF equals the schema of one built by 0001–0010.
3. The full database after adoption: the row counts and content hashes of every table as before.
4. `debates`, `materialize` and `report` rerun on a copy: what they write equals the reference of step 0 apart from
   build times.
5. The API's answers for the reference URLs are the same byte for byte; `mcp-smoke` gives the same answers.
6. Speed: `bench-pages` and the stage times within 10 % of the reference; a deputy's votes stay an index-only scan.
7. The MCP server's session still refuses writes.

## 6. Risks

- `SqlQuery<T>` maps columns by name; how it handles positional records and snake_case is checked at the start of
  step 3. Where it does not fit, the few hardest queries keep reading by column.
- LINQ can produce SQL that skips an index (an array `Contains` can become `= ANY`, while the GIN index needs `@>`):
  `EXPLAIN` in step 3 and the benchmark in §5 catch it.
- EF Core does not notice an edited migration: the snapshot test of step 2 does.
- The code does not use `segments.embedding vector(1024)`; if Pgvector.EntityFrameworkCore does not support EF 11
  yet, the migration creates the column with raw SQL.
