**English** · [Українська](../../uk/plans/plugin.md)

# Plugin: AskAboutRada for Claude as a plugin, not only a connector

> The plan of 2026-11-30 (session 8). It comes from the owner's document «Від MCP-конектора до продукту: як побудувати
> плагін-систему для Claude» (a claude.ai doc of 2026-11-29: a plugin built around a third-party MCP connector to a
> company database) and the analysis of this session. The owner accepted the analysis and asked for the local part,
> without the deployment. The facts about plugins, surfaces and `claude plugin eval` were checked on 2026-11-30 in
> Anthropic's documentation (§2) and on Claude Code 2.1.332. The MCP server is described in [../mcp.md](../mcp.md), its
> plan in [mcp.md](mcp.md); the plugin for its users in [../plugin.md](../plugin.md).

## 1. Goal

A bare MCP connector is a poor way to distribute the product: a person has to find a URL and add it by hand, and the
model, alone with the tools, still slips (the scenario report: a row of one amendment with the numbers of the next, a
doubt from memory presented beside the data, nine calls to list 227 cases nobody asked to list). A plugin is installed
in one step and brings, beside the server, the rules of answering: which calls answer which question, how an answer
looks, and a check of every quote and vote number before the answer is shown.

**Done when (the local part):**
- the server has `check_answer`, which checks the quotes and vote numbers of a draft answer, and every answer states
  the contract version the plugin is written for;
- `plugins/askaboutrada` (the server's configuration and the skill `ask`) installs from this repository as a
  marketplace, and a test keeps the plugin and the server consistent;
- the plugin's eval cases (`claude plugin eval`) cover the 15 questions of the MCP plan, a question the plugin must not
  take, and an error report, and one run is recorded in [../reports/plugin-evals.md](../reports/plugin-evals.md);
- the documentation in both languages.

## 2. What the plugin can and cannot do (checked on 2026-11-30)

| Topic | Fact | Source |
|---|---|---|
| A remote server in a plugin | `.mcp.json` at the plugin's root, `{"mcpServers": {"rada": {"type": "http", "url": …}}}`; the URL may use `${VAR:-default}` (checked: `${ASKABOUTRADA_MCP_URL:-http://localhost:5300/mcp}` connects); tools are named `mcp__plugin_askaboutrada_rada__<tool>` | code.claude.com/docs/en/plugins/manifest-reference, …/mcp |
| A marketplace | `.claude-plugin/marketplace.json` with `name`, `owner`, `plugins`; `"source": "./plugins/askaboutrada"` is read from the marketplace's root, so one repository holds both | code.claude.com/docs/en/plugins/marketplace-reference |
| Install in Claude Code | `/plugin marketplace add pflofif/AskAboutRada`, then `/plugin install askaboutrada@askaboutrada`; on 2.1.275 and later in one step: `/plugin install askaboutrada --marketplace pflofif/AskAboutRada` (`claude plugin validate`) | code.claude.com/docs/en/plugins/install |
| Updates | `version` in `plugin.json` pins users to it; automatic updates are off by default for third-party marketplaces | the same |
| claude.ai and Claude Desktop | Customize → Plugins → Add marketplace (a GitHub URL) or Upload plugin (`.zip`); in chat a plugin brings its skills, and its remote connector has to be connected by hand on the Connectors tab | claude.com/docs/plugins/overview, …/platform-support |
| A skill alone | Customize → Skills → Upload a skill (a zipped folder), on every plan including Free; code execution must be on | support.claude.com/en/articles/12512180 |
| A connector alone | Customize → Connectors → Add custom connector, the URL; Free allows one | support.claude.com/en/articles/11175166 |
| The connector directory | Pro and above submit at claude.ai/directory/manage; no authentication is allowed for public data; a listing needs a documentation URL, a privacy policy, a support contact and an icon; the server "must call your own first-party APIs, or APIs you legitimately proxy" (ours serves its own processing of open data under CC BY 4.0: to confirm when submitting) | claude.com/docs/directory/publish, …/connectors/building/review-criteria |
| Evals | `claude plugin eval`: cases as `evals/<case>/prompt.md` + `graders/*.md` (`tool_used`, `tool_order`, `regex`, `llm`), real servers with `--mocks off --allow-tools "mcp__plugin_askaboutrada_rada__*"`, results in `evals/results/` | code.claude.com/docs/en/plugin-evals |

So the plugin serves Claude Code and Cowork best. In claude.ai chat it adds the skill, but the connector is still
added by hand; that is why the rules that matter most stay in the server itself (its instructions and tool
descriptions), and `check_answer` is a tool of the server rather than a script of the plugin.

## 3. What is taken from the document, and what is not

The document's plugin exists because its connector could not be changed. Ours can, and most of the document's
"problems of a bare connector" are already solved in the server: answers of at most 24 KB with a cursor, `null` with a
reason, `for_means`, the faction at the time, an identifier and a source on every fact, errors with the next call.

| From the document | Here |
|---|---|
| One entry skill, a routing table, the answer's format (the main number first, one note, one offer), a "Never" section, no narration between calls | **Taken:** the skill `ask`, its table made from the 15 questions of the MCP plan |
| "The model words it, scripts compute it"; a judge that blocks an answer | **Taken, on the server:** `check_answer` (§5). A script in the plugin would need Python where the plugin runs and the tool results saved to files; the server already has the data and the quote check of the speech analysis |
| Packaging, a marketplace, semver, a changelog in the user's words | **Taken:** the marketplace in this repository, version 0.1.0, the changes in the plugin's guide |
| A schema version compared with the first answer (W8) | **Taken:** `data.contract` in every answer; the skill says once when it differs from its own |
| Behaviour and routing cases, judged as behaviour rather than text | **Taken:** 17 cases for `claude plugin eval` (§6) |
| Feedback through a server relay with a key | **Adapted:** a prefilled GitHub issue link, no key and no relay; nothing is sent until the user submits it |
| A driver and subagents for large samples | **Not taken:** the server sums up itself (`get_deputy_votes` with `against_faction_majority`) |
| Raw answers saved to files, an extractor stamp, deleting raw data after 12 hours | **Not taken:** our answers are small, public and already shaped |
| A run-tracking connector, organisation-wide certification, brand, slides | **Not taken:** one developer, no organisation |
| An HTML card or chart skill | **Not now:** the site shows the bill pages; MCP Apps (interactive answers in claude.ai) after the deployment |

## 4. The plugin

```
.claude-plugin/marketplace.json       the marketplace: this repository, one plugin
plugins/askaboutrada/
├── .claude-plugin/plugin.json        name, version 0.1.0, description, links
├── .mcp.json                         the server "rada": ${ASKABOUTRADA_MCP_URL:-http://localhost:5300/mcp}
├── skills/ask/SKILL.md               the entry skill: order of work, routing, the answer, "Never", feedback, versions
└── evals/<case>/                     prompt.md + graders/*.md; results/ is not in git
```

- **The server's address** is the local one until the deployment (MCP plan, steps 3–5); then the default becomes the
  public URL, and the version goes to 0.2.0. `ASKABOUTRADA_MCP_URL` points the plugin at another server meanwhile.
- **No scripts:** the skill runs wherever skills run, without Python.
- **The skill is in English** (AGENTS.md, "Languages"); it answers in the user's language, and quotes, titles and
  faction names stay as the data has them.
- **`PluginTests`** (in `Rada.Mcp.Tests`): the manifests agree; the skill names every tool of the server and no
  other; it is written for `McpTerms.Contract` and its own version; the plugin folder holds only the plugin and its
  cases.

## 5. `check_answer`

**In:** `quotes` (up to 25: `segment_id`, `text`, an ellipsis for words left out) and `votes` (up to 30:
`vote_event_id` with any of the five numbers; with `faction` for a faction's numbers; with `rada_id` and `choice` for one
deputy). **Out:** a verdict per item (`verbatim`, `verbatim_in_another_paragraph` with `segment_id_found`,
`not_verbatim` with the transcript's nearest words when they are close, `paragraph_not_found`; `match`, `mismatch` with
`wrong` and the data's `result` or `choice`, `vote_not_found`, `faction_not_found` with the vote's factions,
`not_in_roll_call`), `all_match`, `problems`, and what to do next.

- A quote is compared after the normalization of the speech analysis (`QuoteNormalizer`: case, apostrophes, quotation
  marks, dashes, «проєкт»), each part between ellipses on word boundaries and in order; then in the other paragraphs of
  the same speech; then, when it is close, the nearest words by the word alignment of `QuoteVerifier` (≥ 90 %).
- A faction is found by its name or a part of it, without quotation marks or case.
- It checks only what it is given: names, dates and prose are not checked, and the answer says so.
- The tool's input is objects, so the arguments are bound with the answers' snake_case naming (`McpResults.ToolOptions`).

On the full database, the slip of question 9 (amendment 934, vote 15539, given 269 / 43 / 53) comes back as
`mismatch` with `result` 270 / 42 / 52 / 17 / 41.

## 6. Eval cases

17 cases in `plugins/askaboutrada/evals/`: the 15 questions of the MCP plan, a question about another parliament (the
plugin must not answer it from the Rada's data) and an error report. Each has graders that cost nothing (the tools
called, their order, `check_answer` before the answer, the identifiers in the answer) and one `llm` grader with the
expected behaviour, not the text.

```bash
# the server must be running (aspire run); one run per case, no no-plugin arm (without the plugin there is no data)
claude plugin eval plugins/askaboutrada --runs 1 --ablation none --mocks off \
  --allow-tools "mcp__plugin_askaboutrada_rada__*" --no-publish --trust-plugin --max-cost-usd 12 -j 3
```

The comparison that matters is not "with the plugin or without", but "the plugin or the bare connector": the bare
connector's numbers are the scenario report of 2026-11-28 (69 calls, $4.74, the slips of §3 there).

## 7. Steps

| # | Step | Done when | State |
|---|---|---|---|
| 1 | `check_answer`, `data.contract`, the server's instructions | unit and end-to-end tests; the slip of question 9 caught on the full database | ✅ 2026-11-30 |
| 2 | The plugin and the marketplace, `PluginTests` | `claude plugin validate` passes for both; Claude Code loads the skill and the server's tools from `--plugin-dir` | ✅ 2026-11-30 |
| 3 | The eval cases and one run | [../reports/plugin-evals.md](../reports/plugin-evals.md) | ✅ 2026-11-30 |
| 4 | Documentation | both languages; `main` pushed with green tests | ✅ 2026-11-30 |
| 5 ☁️ | After the deployment (MCP plan, steps 3–5): the public URL as the default, version 0.2.0; the cases against it; claude.ai with the plugin | the owner's word | waits |
| 6 | The connector directory: a privacy policy and a support page, an icon (512–2048 px PNG), a README in the plugin's folder for the listing, `claude plugin validate --profile directory` | the owner's decision (a Pro account submits) | waits |

## 8. Decisions

Taken as recommended, with the owner's "do it this way" of 2026-11-30:
- the plugin `askaboutrada`, the skill `ask` (`/askaboutrada:ask`), the server `rada`;
- the marketplace in this repository, not a separate one;
- feedback as a prefilled GitHub issue link, no relay and no key in the package;
- no deployment now.

Left to the owner: the deployment (MCP plan §14), the directory listing (§7, step 6), and whether to publish the eval
report to claude.ai (`claude plugin eval` publishes it unless `--no-publish`).

## 9. Limits

- Until the deployment the plugin works only next to a running `aspire run`: it is a demonstration, not yet a
  distribution.
- `check_answer` checks what the model passes to it. A number the model writes and does not pass is not checked; the
  skill and the server's instructions ask for every one, and the cases measure whether it does.
- In claude.ai the skill and the connector are added separately; with the connector alone, only the server's
  instructions and tool descriptions guide the model.
- The eval cases run on the account's default model, one run each: a reading of the plugin's behaviour, not a
  statistic.
