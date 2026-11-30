[English](../en/running.md) · **Українська**

# Запуск

> Що потрібно, команди і скільки часу кожна займає на повних даних. Як показати результат за шість хвилин — [demo.md](demo.md).

## 1. Передумови

- .NET 11 SDK і Aspire CLI;
- Docker Desktop або Podman;
- корпус ParlaMint-UA 4.0.1, розпакований у `data/parlamint/` ([CLARIN.SI](http://hdl.handle.net/11356/1900)). Дані Ради завантажує команда `fetch`;
- лише для читання моделлю: Ollama з `qwen3:8b` на локальному GPU (6 ГБ достатньо, близько години для законопроєкту 5599 при трьох прогонах).

---

## 2. Команди

```bash
aspire run                                         # або: dotnet run --project src/Rada.AppHost
aspire run --launch-profile demo                   # те саме, і сайт показує висновки моделі
dotnet run --project src/Rada.Pipeline -- all      # усі етапи нижче; потрібен ConnectionStrings__rada
dotnet test AskAboutRada.slnx                      # інтеграційні тести піднімають pgvector:pg18 через Docker
```

| Команда | Що робить | Повні дані |
|---|---|---|
| `fetch` | дані Ради → `data/rada`, `data/manifest.json` (умовні запити) | 15 с; повторно — нічого не завантажує |
| `migrate` | схема бази | — |
| `ingest-parlamint [--force]` | реєстр осіб і організацій, усі засідання | 433 засідання, 318 643 абзаци — 71 с |
| `ingest-rada [--force]` | депутати, членство у фракціях з точним часом, порядок денний, законопроєкти, хронологія з поіменними голосами | 513 файлів хронології, 9,37 млн голосів, 1 094 членства — 4 хв |
| `link-persons` | особи ParlaMint ↔ ID голосування | 453 → 459, 0 конфліктів — 4 с |
| `align` | репліка → питання порядку денного; голосування → абзац «За-NNN» | 26 с |
| `debates` | значення голосувань, обговорення зі стадіями, промови з типами | 32 с |
| `materialize` | розклад голосів за фракціями на момент голосування; сторінки законопроєктів і депутатів | 3 308 + 465 сторінок — 20 с |
| `report` | [`docs/uk/reports/data-quality.md`](reports/data-quality.md) | 6 с |
| `bill 5599 [--out file]` | сторінка сім'ї законопроєкту, побудована з бази як є, без LLM | 3 с |
| `sample-gold` | шаблони еталонів у `eval/gold/` (не перезаписує) | — |
| `analyze --bills 5599 \| --set m3 \| --all` | аргументи й позиція промов локальною моделлю, потім `verify-quotes`; не входить в `all` | 5599 — 54 виклики, ≈ 30 хв GPU |
| `verify-quotes` | перевіряє цитати всіх прогонів і рахує позиції заново, без викликів | секунди |
| `analysis-report [--temperature 0.7]` | звіт про конфігурацію аналізу в `eval/reports/`, без викликів | секунди |
| `export-review [--bills 5599]` | CSV для ручного перегляду аналізу в `eval/review/` (не перезаписує) | секунди |

Повторний запуск імпорту читає лише файли, SHA-256 яких змінився. Помилки джерел і все, що потребує ручного розбору, потрапляє в `data/review/*.csv`.

У дашборді Aspire ресурси `postgres`, `api`, `web` і `mcp` стартують автоматично, а `pipeline` — кнопкою **Start**. Сайт відкривається на `http://localhost:5290`, API — на `http://localhost:5280` (`/api/meta`, `/openapi/v1.json` у Development).

**MCP-сервер для Claude** (`mcp`) слухає на `http://localhost:5300/mcp`. Claude Code підключається командою
`claude mcp add --transport http rada-local http://localhost:5300/mcp`. Інструменти, формат відповідей і захист описано
в [mcp.md](mcp.md). Або запустіть Claude Code з плагіном, який приносить сервер разом із правилами відповіді:
`claude --plugin-dir plugins/askaboutrada` ([plugin.md](plugin.md)). `tools/mcp-smoke.cs` звертається до запущеного сервера так, як це робив би Claude, і міряє кожну
відповідь:

```bash
dotnet run tools/mcp-smoke.cs -- --url http://localhost:5300/mcp --out smoke.md
```

**Швидкість сторінок** вимірює `tools/bench-pages.cs`: послідовно запитує кожну сторінку законопроєкту, кожне окреме обговорення великих сімей, кожного депутата, його голосування, вибірку промов і пошук. Результат — у [`docs/uk/reports/web-performance.md`](reports/web-performance.md).

```bash
# API і сайт у Release на повній базі, потім:
dotnet run tools/bench-pages.cs -c Release -- --api http://localhost:5280 --web http://localhost:5290
```

**Вигляд сторінок** перевіряє `tools/screenshots.cs`: керує Edge або Chrome, які вже стоять на машині, через DevTools Protocol (без завантажень і пакетів), знімає сторінки плитками на заданих ширинах у світлій і темній темі й повідомляє про вміст, ширший за екран.

```bash
# у Git Bash: MSYS_NO_PATHCONV=1, інакше /bills/… стане шляхом Windows
dotnet run tools/screenshots.cs -- --web http://localhost:5290 --out shots home=/ bill=/bills/5599 deputy=/deputies/325
```
