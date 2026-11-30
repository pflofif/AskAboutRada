**English** · [Українська](../uk/plugin.md)

# The AskAboutRada plugin for Claude

> `plugins/askaboutrada` brings Claude the AskAboutRada MCP server ([mcp.md](mcp.md)) together with the rules of
> answering: which calls answer which question, what an answer looks like, and a check of every quote and vote number
> against the data before the answer is shown. State of 2026-11-30: version 0.1.0; the server runs locally only, so
> the plugin works next to `aspire run` until the server is deployed. The eval runs: [reports/plugin-evals.md](reports/plugin-evals.md).

## 1. Install

**Claude Code** (2.1.275 or later, one step):

```text
/plugin install askaboutrada --marketplace pflofif/AskAboutRada
```

or in two: `/plugin marketplace add pflofif/AskAboutRada`, then `/plugin install askaboutrada@askaboutrada`. From a
clone, without installing: `claude --plugin-dir plugins/askaboutrada`.

**claude.ai and Claude Desktop:** Customize → Plugins → Add marketplace, `https://github.com/pflofif/AskAboutRada`,
then the plugin `askaboutrada`. In chat the plugin brings its skill; connect its server on the Connectors tab.

**The server.** Until the deployment the plugin connects to `http://localhost:5300/mcp`, which `aspire run` starts.
Another address: set `ASKABOUTRADA_MCP_URL` before starting Claude Code.

## 2. Ask

Ask in Ukrainian or English, as you would ask a person: «Що сталося із законопроєктом 5599?», «Як голосували фракції
за 5599 у другому читанні?», «Чи голосував Веніславський проти своєї фракції і коли?». The skill `ask`
(`/askaboutrada:ask`) takes such questions by itself. An answer starts with the answer and its main number with the
`vote_event_id`, then a table if there are several rows of numbers, one note when it changes how the numbers read (on a
resolution to cancel, "for" is a vote against the law; factions at the time of the vote; absent is not against), the
links to the transcript and the bill card, and one offer of a next step.

## 3. What is checked

Before an answer is shown, Claude passes its quotes and vote numbers to the server's `check_answer`:

- **Quotes** (up to 25, each with the `segment_id` it cites): compared after the normalization of the speech analysis
  (`QuoteNormalizer`: case, apostrophes, quotation marks, dashes, «проєкт»), each part between ellipses on word
  boundaries and in order; then in the other paragraphs of the same speech (`verbatim_in_another_paragraph` with the
  paragraph to cite); when close, the transcript's nearest words by the word alignment of `QuoteVerifier` (≥ 90 %).
- **Vote numbers** (up to 30, each with its `vote_event_id`): the totals, one faction's numbers (found by name, without
  quotation marks or case), or one deputy's choice; a `mismatch` names the wrong numbers and gives the data's.
- Names, dates, the prose around the facts and the summaries of `get_deputy_votes` are not checked by code.

What the plugin never does: state a fact the tools did not return, give motives or judge people, factions or
speeches, read "for" on a resolution to cancel as support for the bill, or present the model's reading of speeches as
fact.

## 4. When an answer is wrong

Say so («неправильно», "that's wrong"). Claude asks what is wrong if you did not say, and gives a link that opens a
prefilled issue on GitHub with the question, your words and the identifiers of the votes and paragraphs involved.
Nothing is sent until you submit it.

## 5. Versions

| Version | Date | What changed for you |
|---|---|---|
| 0.1.0 | 2026-11-30 | The first version: the skill `ask` and the local server; every quote and vote number checked before the answer |

Every answer of the server carries `data.contract`. When it differs from the one the plugin is written for, the answer
ends with a line asking you to update the plugin (`/plugin update askaboutrada`).

## 6. How it is built

The rules that matter in every client live in the server (its instructions, the tool descriptions, `check_answer`),
because in claude.ai the connector can be added without the plugin. The plugin adds what only the client side can
do: which calls answer which question, the shape of the answer, the order "data, check, answer", and the error report.

```
.claude-plugin/marketplace.json       this repository as a marketplace of one plugin
plugins/askaboutrada/
├── .claude-plugin/plugin.json        name, version, description, links
├── .mcp.json                         the server "rada": ${ASKABOUTRADA_MCP_URL:-http://localhost:5300/mcp}
├── skills/ask/SKILL.md               order of work, routing, the answer, "Never", error reports, versions
└── evals/<case>/                     prompt.md + graders/*.md for `claude plugin eval`; results/ is not in git
```

- No scripts: the skill runs wherever skills run, without Python. It is in English (AGENTS.md, "Languages") and
  answers in the user's language; quotes, titles and faction names stay as the data has them.
- Tools of a plugin's server are named `mcp__plugin_askaboutrada_rada__<tool>`. Automatic updates are off by default
  for third-party marketplaces, hence `data.contract`.
- Surfaces, as documented on 2026-11-30: Claude Code and Cowork load the whole plugin; claude.ai and Claude Desktop load
  its skills, and its remote connector is connected by hand; a skill alone can be uploaded on every plan
  (Customize → Skills); a connector alone is added by URL (Customize → Connectors, one on the Free plan).
  Sources: [plugins](https://code.claude.com/docs/en/plugins/marketplace-reference),
  [platform support](https://claude.com/docs/plugins/platform-support), [skills](https://support.claude.com/en/articles/12512180),
  [custom connectors](https://support.claude.com/en/articles/11175166), [evals](https://code.claude.com/docs/en/plugin-evals).

## 7. For developers

- `PluginTests` (`tests/Rada.Mcp.Tests`) keep the plugin and the server consistent: the manifests agree, the skill
  names every tool of the server and no other, for `McpTerms.Contract` and its own version, and the plugin folder holds
  only the plugin and its cases.
- Check the manifests: `claude plugin validate plugins/askaboutrada` and `claude plugin validate .`.
- The eval cases (17: the 15 questions of the MCP plan, one about another parliament, one error report) run against the
  running server; each run costs about $3.5:

```bash
claude plugin eval plugins/askaboutrada --runs 1 --ablation none --mocks off \
  --allow-tools "mcp__plugin_askaboutrada_rada__*" --no-publish --trust-plugin --judge-model sonnet --max-cost-usd 12 -j 3
```

A change to the skill or the server's tools is a new plugin version (patch for wording, minor for a new question type
or tool, major for a change of the contract) with a row in §5.

## 8. Limits and next steps

- Until the server is deployed (MCP plan, steps 3–5) the plugin works only next to a running `aspire run`; then the
  public URL becomes the default and the version 0.2.0.
- `check_answer` checks what the model passes to it; a number written and not passed is not checked.
- The LLM graders of the cases are not yet a measure (the same answers pass or fail with the judge); next, shorter
  rubrics with one claim each ([reports/plugin-evals.md](reports/plugin-evals.md) §3).
- The connector directory (claude.ai/directory/manage) would make the server findable inside Claude; it needs a Pro
  account, a privacy policy, a support contact, an icon and a README in the plugin's folder. Not decided.
