---
name: rada-site
description: Run the AskAboutRada API and site locally against the full database and look at the pages - screenshots at phone and desktop width in light and dark themes, a check for content wider than the screen, the model's conclusions behind Site:ShowModelConclusions, and the page-speed benchmark. Use to see a change to Rada.Web, Rada.Api or the page contract in a real browser, to check layout at 390 px, to start or stop the local site, or to refresh docs/en/reports/web-performance.md.
---

# Run the site and look at it

Tests only see HTML. A change to `Rada.Web`, `app.css` or the page contract is not done until its pages have
been looked at, at 1280 and 390 px, in both themes.

## Option A: Aspire, just to look

`aspire run` (in the background): site at http://localhost:5290, API at http://localhost:5280, plus the
dashboard. The AppHost passes the connection string itself. `aspire run --launch-profile demo` (or
`aspire run -- --Demo true`) also shows the model's conclusions: the AppHost passes
`Site__ShowModelConclusions=true` to `web`. Stop it with `aspire stop`.

## Option B: Release processes (screenshots with flags, benchmark)

1. Stop the instances that are already running, or the build cannot overwrite their binaries:
   `powershell -NoProfile -File .claude/skills/rada-site/scripts/stop-site.ps1`
2. Build Release. Rebuild after any `app.css` change; the compressed CSS is produced at build time, so a
   restart alone is not enough:
   ```bash
   dotnet build src/Rada.Api -c Release -v q -nologo && dotnet build src/Rada.Web -c Release -v q -nologo
   ```
3. Start both, each with `run_in_background` (never with `&`). The target framework is in
   `Directory.Build.props` (`net11.0`); older `bin/Release/net10.0` folders are stale leftovers:
   ```bash
   . .claude/skills/rada-db/scripts/rada-env.sh && cd src/Rada.Api && ASPNETCORE_URLS=http://localhost:5280 dotnet bin/Release/net11.0/Rada.Api.dll
   ```
   ```bash
   cd src/Rada.Web && ASPNETCORE_URLS=http://localhost:5290 Api__BaseUrl=http://localhost:5280 Site__ShowModelConclusions=true dotnet bin/Release/net11.0/Rada.Web.dll
   ```
   Pass `Site__ShowModelConclusions=true` only when the model's conclusions should be visible; the default is
   off until M4.
4. Wait until both answer. The first request after start takes about 3 s (JIT):
   ```bash
   curl -s -o /dev/null -w '%{http_code}\n' --retry 30 --retry-connrefused --retry-delay 1 http://localhost:5290/
   ```

## Screenshots

```bash
S=<scratchpad>/shots
MSYS_NO_PATHCONV=1 dotnet run --no-cache tools/screenshots.cs -- --web http://localhost:5290 --out "$S" \
  home=/ bill5599=/bills/5599 bill2178=/bills/2178 debate2178=/bills/2178/debates/2020-02-18/202002183 \
  deputy=/deputies/325 votes=/deputies/325/votes "speech=/speeches/$SPEECH" notfound=/bills/999999 about=/about
```

- `MSYS_NO_PATHCONV=1` is required in Git Bash, or `/bills/5599` turns into `C:/Program Files/Git/bills/5599`.
- `--no-cache`: `dotnet run file.cs` otherwise reuses a stale build of the script.
- A speech id contains Cyrillic and colons. Take a current one from the database (ids change when `debates`
  reruns) and percent-encode it:
  ```bash
  . .claude/skills/rada-db/scripts/rada-env.sh && ID=$(q -At -c "select s.speech_id from speeches s join debates d using (question_id, debate_date) where d.family_key = '5599' and s.speech_type <> 'procedural' order by s.debate_date, s.ord limit 1")
  SPEECH=$(python -I -c "import sys, urllib.parse; print(urllib.parse.quote(sys.argv[1], safe=''))" "$ID")
  ```
- Options: `--widths 1280,390`, `--themes light,dark`, `--tiles 4`, `--browser <path>`. Edge or Chrome already on
  the machine is used through the DevTools protocol; nothing needs installing.
- The tool reports every page whose content is wider than the screen. Treat any such report as a bug.

Open the PNGs with the Read tool, every page you touched at both widths and in both themes, and look for:
- words glued or split (a number glued to the next word, the number sign torn from its number, a bill number
  broken at the hyphen of its suffix);
- tables at 390 px (they become one block per row; no hidden columns);
- contrast in the dark theme;
- the 404 page keeping the header and the search;
- the model-conclusion label, model and prompt version, and `<mark>` quotes when the flag is on.

Fix, rebuild, take the screenshots again, and show the user what changed.

## Screenshots for the README

`docs/images/` holds the first screen of five pages, in the demo state (the model's conclusions on), at
1280 × 900 (`desktop`) and 390 × 844 (`phone`), light and dark: `<page>-<desktop|phone>-<theme>.png`. The pages
are the home page, `/bills/5599`, its first reading (`/bills/5599/debates/2021-07-01/20210701183`), the report
of Malyuska that opens it (speech `20210701183:20210701:ДенисЛеонтійовичМалюська.1981:0`) and the co-reporter's
page (`/deputies/238`). Retake them after a visible change to these pages: start the site with
`Site__ShowModelConclusions=true`, then

```bash
MSYS_NO_PATHCONV=1 dotnet run --no-cache tools/screenshots.cs -- --web http://localhost:5290 --out "$S/desktop"   --widths 1280 --tile 900 --tiles 1 home=/ bill-5599=/bills/5599 debate-5599=/bills/5599/debates/2021-07-01/20210701183   "speech=/speeches/$SPEECH" deputy=/deputies/238
# the same with --out "$S/phone" --widths 390 --tile 844; then copy <page>-1280-<theme>-1.png to
# docs/images/<page>-desktop-<theme>.png and <page>-390-<theme>-1.png to docs/images/<page>-phone-<theme>.png
```

## Benchmark

Run it with the API and the site in Release, the cache warm, and no build or model run going on:

```bash
dotnet run tools/bench-pages.cs -c Release -- --api http://localhost:5280 --web http://localhost:5290
```

It writes `docs/en/reports/web-performance.md` (English) and `docs/uk/reports/web-performance.md` (Ukrainian). Compare with
`git diff` and put the headline numbers (p50, p99, slowest page) in `docs/en/progress.md` §3, in both languages.

## Stop

`powershell -NoProfile -File .claude/skills/rada-site/scripts/stop-site.ps1`. A stopped background process
reports exit code 255; that is expected. After `materialize`, restart the site: it keeps parsed large pages
for 10 minutes.
