---
name: rada-verify
description: Build the AskAboutRada solution and run its tests with compact output, avoiding this machine's traps (binaries locked by a running site, a model run sharing the GPU, Docker needed by integration tests). Use after any code change, before a commit, at the start of a session to confirm the expected test count, or when the build fails on analyzer warnings.
---

# Build and test

Warnings are errors (`Directory.Build.props`), NuGet vulnerability warnings included. "It builds" means zero
warnings.

## Before you build

- **A site started from `bin/` locks its binaries.** If `Rada.Api.dll`, `Rada.Web.dll` or `Rada.Mcp.dll` is running, stop it:
  `powershell -NoProfile -File .claude/skills/rada-site/scripts/stop-site.ps1`.
- **A model run on the GPU.** Builds and tests slow `analyze` and the spike down, and they spoil timing
  measurements. Unit-test projects are fine. Ask the user before running the full suite or a Release build
  during a run. A run started with `dotnet run` from the repo's `bin/` breaks on rebuild, which is why long runs
  use a published copy (rada-long-run).
- **Docker** must be running for `Rada.Pipeline.Tests`, `Rada.Api.Tests` and `Rada.Web.Tests` (Testcontainers
  starts `pgvector/pgvector:pg18`).

## Build

```bash
dotnet build AskAboutRada.slnx --no-restore -v q -nologo 2>&1 | grep -E "(error|warning) [A-Z]+[0-9]+" | sed -E 's/ \[[^]]*\.csproj\]$//' | sort -u
echo "exit ${PIPESTATUS[0]}"
```

Empty output with exit 0 means a clean build. Drop `--no-restore` after a change to packages.

Analyzer rules this code base hits most, and the fix:

| Rule | Fix |
|---|---|
| CA1848 | Log through a `[LoggerMessage]` source-generated method, never `logger.LogX(...)` |
| CA1068 | `CancellationToken` goes last |
| CA1861 | Hoist a constant array argument to a `static readonly` field |
| CA1870 | Use a cached `SearchValues<T>` |
| CA1711, CA1720 | Rename (no `...Collection`/`...Dictionary` suffix without the base type; no type names such as `Short` in member names) |
| CA1826 | Index or `[0]` instead of LINQ `First()` on a list |
| CA2026 | A `JsonDocument` parsed and never disposed: use `JsonElement.Parse` |
| CA1873 | Log arguments computed inside the call: compute them into locals first |
| xUnit2013 | `Assert.Single` / `Assert.Empty` instead of a count comparison |

CA1707 (underscores) is off for `tests/` only. Never suppress a rule without a reason written next to the
suppression. For C# 15 compiler errors (CS8509, CS9370 and others), use the csharp-15 skill.

## Test

Fast loop, no Docker needed:

```bash
dotnet test tests/Rada.Core.Tests --no-build -v q -nologo 2>&1 | grep -E "Passed!|Failed!|\[FAIL\]|error"
dotnet test tests/Rada.Analysis.Tests --no-build -v q -nologo 2>&1 | grep -E "Passed!|Failed!|\[FAIL\]|error"
```

One area of the integration tests: `dotnet test tests/Rada.Pipeline.Tests --no-build --filter "FullyQualifiedName~AnalyzeStage"`.

Everything (a few minutes; run it in the background if a model run slows the machine):

```bash
dotnet test AskAboutRada.slnx --no-build -v q -nologo 2>&1 | grep -E "Passed!|Failed!|\[FAIL\]|error"
```

Compare the total with the expected count in `docs/en/progress.md` §7 (its first subsection, immediate steps) and the per-project numbers in the
`tests/` row of §3. Report a mismatch. When you add tests, update both numbers at handoff, in `docs/en/progress.md` and
`docs/uk/progress.md`.

## Writing tests here

- Every change to `Rada.Core`, `Rada.Data`, `Rada.Pipeline`, `Rada.Analysis`, `Rada.Api` or `Rada.Web` comes with
  tests.
- Test names read as sentences: `Missing_patronymic_gives_a_single_initial`.
- Pure logic goes to `Rada.Core.Tests`. Stores and stages go to `Rada.Pipeline.Tests`, on the shared container
  and fixtures from `tests/Rada.Testing` (`FixturePipeline.RunAsync(..., analyse: true)` runs the stages with
  `EchoChatClient` standing in for the model). The API and the site are tested end to end through `api::Program`
  and `web::Program` (`extern alias`, because `Rada.Pipeline` has a public `Program` too).
- Tests never call the real model, and never write into the source tree: pass a temporary directory to stages
  that write reports.
- CLI parsing (`src/Rada.Pipeline/Program.cs`) has no tests. After changing an option, run the command with
  `--dry-run` by hand. System.CommandLine 2.0 shows a command validator `default(T)` instead of the option's
  `DefaultValueFactory`, so validate an option on the option itself.
