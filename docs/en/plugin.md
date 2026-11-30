**English** · [Українська](../uk/plugin.md)

# The AskAboutRada plugin for Claude

> `plugins/askaboutrada` brings Claude the AskAboutRada MCP server ([mcp.md](mcp.md)) together with the rules of
> answering: which calls answer which question, what an answer looks like, and a check of every quote and vote number
> against the data before the answer is shown. Why and how it was built: [plans/plugin.md](plans/plugin.md). State of
> 2026-11-30: version 0.1.0; the server runs locally only, so the plugin works next to `aspire run` until the
> deployment.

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

Ask in Ukrainian or English, as you would ask a person:

- «Що сталося із законопроєктом 5599?»
- «Як голосували фракції за 5599 у другому читанні?»
- «Чи голосував Веніславський проти своєї фракції і коли?»
- «Які аргументи звучали проти законопроєкту 5599?»

The skill `ask` (`/askaboutrada:ask`) takes such questions by itself. An answer starts with the answer and its main
number with the `vote_event_id`, then a table if there are several rows of numbers, one note when it changes how the
numbers read (on a resolution to cancel, "for" is a vote against the law; factions at the time of the vote; absent is
not against), the links to the transcript and the bill card, and one offer of a next step.

## 3. What is checked

Before an answer is shown, Claude passes its quotes and vote numbers to the server's `check_answer`, which compares them
with the transcript and the roll call and returns the transcript's words and the data's numbers for every item that
differs; Claude fixes those and checks again. A quote must be word for word in the paragraph it cites. Names, dates and
the prose around the facts are not checked by code.

What the plugin never does: state a fact the tools did not return, give motives or judge people and factions, read
"for" on a resolution to cancel as support for the bill, or present the model's reading of speeches as fact.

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

## 6. For developers

- The plugin and the server are kept consistent by `PluginTests` in `tests/Rada.Mcp.Tests`: the skill must name every
  tool of the server and no other, for the contract the server states.
- Check the manifests: `claude plugin validate plugins/askaboutrada` and `claude plugin validate .`.
- The eval cases are in `plugins/askaboutrada/evals/` (prompt and graders per case); the run and its numbers:
  [reports/plugin-evals.md](reports/plugin-evals.md). With the server running:

```bash
claude plugin eval plugins/askaboutrada --runs 1 --ablation none --mocks off \
  --allow-tools "mcp__plugin_askaboutrada_rada__*" --no-publish --trust-plugin --max-cost-usd 12 -j 3
```

A change to the skill or the server's tools is a new plugin version (patch for wording, minor for a new question type
or tool, major for a change of the contract) with a row in §5.
