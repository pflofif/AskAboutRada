**English** · [Українська](../../uk/plans/mcp.md)

# MCP: AskAboutRada as a remote MCP server for Claude

> The plan of 2026-11-28, phase A: analysis and plan, no code yet. It comes after the MVP ([mvp.md](mvp.md)), where
> S3 and S8 stay open. State and pitfalls are in [../progress.md](../progress.md). The facts about the Claude clients,
> the SDK and the clouds were checked on 2026-11-28 against the sources named in each section; the numbers about the
> data come from queries to the full database the same day; the example answers in §9 come from a prototype of the
> projection run on the full database (a scratch script, not in the repository).
>
> **Phase B, 2026-11-28 (night).** The user accepted the plan and every recommendation of §14, and asked for the
> local part first, the deployment later. Done: steps 1, 2 and 6–10 and the local half of step 11; the server and its
> guards are described in [../mcp.md](../mcp.md), Claude Code's answers in
> [../reports/mcp-scenarios.md](../reports/mcp-scenarios.md). Steps 3–5 and the public half of 11 wait for the user's
> word. What changed on the way: §16.

## 1. Goal

A public HTTPS endpoint that Claude connects to as a remote MCP server: a custom connector in claude.ai and Claude
Desktop, `claude mcp add --transport http` in Claude Code, the MCP connector in the Messages API. It serves the same
facts as the site, shaped for a model rather than for a person: compact, with sources and identifiers to cite, and
with a hard line between facts and the model's conclusions. Claude can then explain to a user what happened to a bill
and who spoke and voted how.

The server calls no model. It is a deterministic read layer, like `Rada.Api`: the LLM still lives only in
`Rada.Analysis`, the pipeline and the analysis stay local (Ollama, $0 for models), and the cloud only serves data that
is already computed. Hosting costs money; the budget is the user's decision (§14), and this plan gives the estimate
(§5).

**Done when:**
- `aspire run` starts the MCP server next to `api` and `web`; Claude Code connects to it over HTTP and answers the
  questions of §8 with at most three calls each;
- the same server runs on a public HTTPS URL in an EU region with a read-only copy of the data and a budget alert, and
  claude.ai connects to it as a custom connector;
- every tool has deterministic tests on the 5599 fixtures; no answer exceeds the budget of §9.2 on 5599 or 2178;
- a scenario report (§11) records, for each question of §8, the calls, the size of the answers and whether the answer
  matches the site;
- one command brings the cloud up, one tears it down, and the monthly cost is known.

## 2. What "Claude-native" means: the clients' requirements

Read on 2026-11-28: Anthropic's connector docs (`claude.com/docs/connectors/building/*`: index, quickstart,
authentication, testing, troubleshooting, review criteria, MCP Apps), the custom-connector article
(`support.claude.com/en/articles/11175166`), Claude Code's MCP docs and environment variables
(`code.claude.com/docs/en/mcp`, `…/env-vars`), the MCP connector of the Messages API
(`platform.claude.com/docs/en/agents-and-tools/mcp-connector`), Anthropic's IP addresses
(`platform.claude.com/docs/en/api/ip-addresses`), the engineering post "Writing effective tools for agents"
(`anthropic.com/engineering/writing-tools-for-agents`, 2025-09-11) and the MCP specification
(`modelcontextprotocol.io`, revisions 2025-06-18, 2025-11-25 and 2026-07-28).

| Topic | claude.ai and Claude Desktop | Claude Code | Messages API (MCP connector) |
|---|---|---|---|
| Transport | Streamable HTTP; legacy HTTP+SSE still accepted but being deprecated | `--transport http` (alias `streamable-http`); SSE deprecated; a response over 16 MiB fails | Streamable HTTP or SSE, `https://` only |
| Sessions | Anthropic's own examples are stateless (no session id, JSON responses, `GET`/`DELETE` → 405) | works with a stateless server | not documented (checked in step 5) |
| Where requests come from | Anthropic's cloud, also for Desktop: `160.79.104.0/21` and `153.61.208.0/20`; IPv4 only (an `A` record), the standard HTTPS port; private or CGNAT addresses are refused | the user's own machine | Anthropic's cloud |
| Authentication | none; OAuth 2.1 with PKCE (DCR, CIMD or the user's own client); static headers (beta, a limited set of organisations); callback `https://claude.ai/api/mcp/auth_callback` | `--header`, OAuth (DCR, CIMD, own client) | `authorization_token`; the caller runs OAuth. Beta header `mcp-client-2025-11-20` or `mcp-client-2026-09-15` |
| Plans | custom connectors on every plan; Free allows one; on Team and Enterprise an Owner adds them | — | — |
| Size of a tool result | about 150,000 characters; above that, with the code sandbox on, the result goes to a file | `MAX_MCP_OUTPUT_TOKENS` 25,000 by default, a warning above 10,000; text over 50,000 characters goes to a file; an `isError` text over ~11,000 characters keeps its first and last 5,000 | not documented |
| `structuredContent` | MCP App tools: the model reads the text blocks, and `structuredContent` only when there is no text; ordinary tools: **not documented** | **the model gets the `structuredContent` JSON, not the text** | the `content` text blocks |
| Annotations | `title` and `readOnlyHint` are required for the directory; read-only tools can run without asking each time, depending on the user's settings | `readOnlyHint` lets calls run in parallel and be retried once on reconnect; `idempotentHint` allows that retry | — |
| Server `instructions`, resources, prompts | tools, resources and prompts supported; whether the model sees `instructions` is **not documented** | all three; `instructions` loaded at session start and cut at 4,096 characters | tools only |
| Timeouts | 240 s per tool call | 60 s to the first byte of each request; `MCP_TIMEOUT` 30 s for startup; calls over 2 min go to the background | not documented |
| Specification | negotiates 2026-07-28 and still speaks the older handshake | the v2 runtime asks for 2026-07-28 and falls back to `initialize` | not documented |

The current revision of the specification is **2026-07-28**: it removes `Mcp-Session-Id` and the `initialize`
handshake (each request carries its protocol version and capabilities in `_meta`), adds `server/discover`, replaces the
`GET` stream with `subscriptions/listen` and requires `resultType`. Servers keep answering older clients: `GET` and
`DELETE` get 405, session ids are ignored, an invalid `Origin` MUST get 403. From 2025-06-18 and 2025-11-25 come
`structuredContent` with `outputSchema` (a tool returning structured content SHOULD also return the serialized JSON in
a text block), `title`, resource links, input-validation failures returned as `isError` tool results, and RFC 9728
protected-resource metadata for OAuth.

**What the plan takes from this:**
- **A stateless Streamable HTTP server:** no session, no `GET` stream, every `POST` answered on its own: what every
  client accepts, and what lets the server scale to zero and run several replicas.
- **One representation for the model:** the text block and `structuredContent` carry the same compact JSON. Claude
  Code shows the model the JSON of `structuredContent`; claude.ai's app tools show the text. With the same bytes in
  both, every client shows the model the same thing. If a client turns out to show both (step 1 and step 5 check it),
  `structuredContent` is dropped and the text stays.
- **A budget of 24 KB of text per answer** (about 6–8 thousand tokens, §9.2): under Claude Code's 10,000-token warning
  and far under every hard limit. Anything longer is paged with a cursor, and the answer says that it was cut.
- **Every tool is annotated** `title`, `readOnlyHint: true`, `idempotentHint: true`, `destructiveHint: false`,
  `openWorldHint: false`; names under 64 characters.
- **`instructions` under 4,096 characters, key rules first**, and the rules that matter most are repeated in the tool
  descriptions, because claude.ai may not show `instructions` to the model.
- **Answers in well under a second when warm;** a cold start must stay under Claude Code's 30 s startup and 60 s
  per-request timers (§5.4).
- **Errors as `isError` results with a concrete next step,** never a bare 500, under 10,000 characters.
- **Origin check that does not break Claude:** a request without `Origin` passes (server-to-server clients send
  none); a present `Origin` must be on an allow-list, otherwise 403. Which `Origin` claude.ai sends, if any, is logged
  in step 5 and the allow-list set from it.

**Not confirmed by any document, checked by measurement:** what claude.ai's ordinary tools show the model when both
text and `structuredContent` are present (steps 1 and 5); whether claude.ai shows `instructions`; the `Origin` that
claude.ai sends; the Messages API with a stateless server and its size limit (step 11).

## 3. SDK and versions

Checked on nuget.org, in the SDK's repository and on aspire.dev on 2026-11-28.

| Package | Version | Notes |
|---|---|---|
| `ModelContextProtocol.AspNetCore` | **2.4.0**, stable, 2026-11-07 (no newer prerelease) | targets net8.0, net9.0 and net10.0; a net11.0 app uses the net10.0 build, no known issue; implements MCP **2026-07-28** and still serves clients that negotiate 2025-11-25 or earlier |
| its dependencies | `ModelContextProtocol` 2.4.0 → `ModelContextProtocol.Core` 2.4.0 → **`Microsoft.Extensions.AI.Abstractions` ≥ 10.11.0**; `Microsoft.Extensions.{Caching,Hosting,Logging}.Abstractions` ≥ 10.0.14 | the last three are below the 11.0.0 the solution already uses |
| `Microsoft.Extensions.AI.Abstractions` | pinned at **10.5.2** for `Rada.Analysis` → must rise to **10.11.1** (2026-11-20; 11.0.1 exists too, with a net11.0 build) | below 10.11.0 the restore fails with NU1605, a downgrade, which is an error; 10.11.1 is the smaller step; the 32 tests of `Rada.Analysis` and `analyze --dry-run` check it |
| `Aspire.Azure.Npgsql` | 13.6.5 | needed for Entra (managed identity) authentication to Azure PostgreSQL; `Aspire.Npgsql` cannot do it |
| `Aspire.Hosting.Azure.AppContainers`, `Aspire.Hosting.Azure.PostgreSQL` | 13.6.5 (2026-11-10) | match the solution's Aspire 13.6.5 |

Advisories: GHSA-x863-g495-4cjc (high: session hijacking in `ModelContextProtocol.AspNetCore` below 2.3.1) concerns
stateful sessions and the legacy SSE only; 2.4.0 carries the fix, and this server is stateless anyway. No other
advisory for the SDK or `Microsoft.Extensions.AI` was found; NuGet audit checks again at every restore.

**The API the plan relies on** (documented; nothing compiled yet):
- `AddMcpServer().WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateless)` (stateless is the default
  since 2.0; the plan sets it explicitly) and `app.MapMcp("/mcp")`, which returns an `IEndpointConventionBuilder`, so
  the rate-limiting policy, the `Origin` filter and the request timeout attach to that endpoint. Stateless mode maps no
  `GET` or `DELETE`, has no session id, no server-to-client requests and no legacy `/sse`. The SDK answers a `POST`
  with a short `text/event-stream` (no JSON-only switch was found); the specification obliges clients to accept both.
- Tools: `[McpServerToolType]` classes with `[McpServerTool(Name, Title, ReadOnly = true, Idempotent = true,
  Destructive = false, OpenWorld = false, UseStructuredContent = true)]`. **The defaults are `Destructive = true` and
  `OpenWorld = true`,** so every tool states all four. With `UseStructuredContent` the SDK writes the JSON both as a
  text block and as `structuredContent` and derives the `outputSchema` from the return type.
- **Cyrillic must not be escaped.** The tools are registered with `WithTools<T>(serializerOptions)` using a
  source-generated context with `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`, as `PagesJson` does; with the default
  options every Ukrainian letter becomes `\uXXXX`, and the answers grow about threefold. A test checks the raw bytes.
- Input limits are DataAnnotations (`[Range]`, `[StringLength]`, `[AllowedValues]`, `[RegularExpression]`) that end up
  in the input schema. The SDK does not enforce them, so each tool validates its arguments and answers an `isError`
  result with a hint.
- Errors: an `McpException` carries its message to the client as an `isError` result; any other exception becomes a
  generic message (and is logged).
- `McpServerOptions.ServerInstructions` holds the instructions of §9.4.
- Tests: `McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = … }, factory.CreateClient()))`, then
  `ListToolsAsync` and `CallToolAsync`. That the event stream passes through `WebApplicationFactory`'s in-memory server
  is not documented: step 1 begins with that check, and the fallback is Kestrel on a random local port inside the
  test.

**Risks checked in step 1:**
- `Aspire.Hosting` 13.6.5 depends on `ModelContextProtocol` ≥ 1.4.1 (for the dashboard), and the AppHost resolves 1.4.1
  today. When the AppHost references `Rada.Mcp`, the restore may lift that copy to 2.4.0, a major version with breaking
  changes. The check: the AppHost and its tests start and the dashboard works; if not, the AppHost's reference to
  `Rada.Mcp` excludes the package assets (the AppHost needs only the project's metadata).
- Aspire **17.0** came out on 2026-11-17 (it deprecates `Aspire.AppHost.Sdk`), and aspire.dev now documents 17, so
  names in the 13.6 API may differ from the current docs. The plan stays on 13.6.5; moving to 17 is a separate step,
  not part of MCP.
- `aspire deploy` and `aspire publish` are marked **Preview** in the CLI reference.
- The Aspire CLI on this machine is 13.6.4, the packages are 13.6.5; worth updating the CLI before deploying.

## 4. Where it lives in the code

| Criterion | (a) `MapMcp` inside `Rada.Api` | (b) `src/Rada.Mcp` over `Rada.Data` | (c) `src/Rada.Mcp` calling `Rada.Api` over HTTP |
|---|---|---|---|
| What is deployed | one container serving `/api` and `/mcp`; the site's API becomes public too unless configuration hides it | one container, the MCP server only | two containers (`mcp` and `api`): two cold starts, twice the compute |
| "Pages are a contract" (AGENTS.md) | kept: the MCP projects the stored records | kept, the same way | kept, but the MCP re-parses the API's JSON |
| Answer size | the page is cut on the server | the page is cut on the server | page 2178 (3.4 MB) crosses the network before it is cut |
| Tests on the 5599 fixtures | inside `Rada.Api.Tests`, mixed with the API's | its own `Rada.Mcp.Tests` on the shared `Rada.Testing` | need both hosts up |
| Speed | direct SQL | direct SQL | one more HTTP hop and JSON parse per call |
| Duplication | none | a `Program.cs` of about 30 lines | DTOs of the API on the client side, and new API endpoints for what pages lack (roll call, search within a family) |
| Dependencies | the MCP SDK and its `Microsoft.Extensions.AI.Abstractions` land in the site's API | only in `Rada.Mcp` | only in `Rada.Mcp` |

**Recommendation: (b).** The cloud then runs exactly one small service; the public surface is the MCP server and
nothing else; the site's API stays private until the user decides otherwise (§14, D5); the SDK's dependencies stay out
of the API and the site. The price is one more host project of about 30 lines, which is less than the coupling of (a).
Option (c) pays twice for compute and parses the 3.4 MB page to throw most of it away.

The layout of (b):
- `src/Rada.Core/Mcp/`: the answer records and **pure projections**: a stored `BillPage` → the bill overview, one
  debate, one vote with its faction breakdown; a `DeputyPage` → the deputy overview; the size budget and the cursors.
  Unit tests in `Rada.Core.Tests` on pages built from the fixtures. The page contract does not change: every MCP
  answer is a projection of stored pages or of tables.
- `src/Rada.Data/Pages/PagesStore.cs`: the existing reads are reused (pages, both searches, a deputy's votes, a speech,
  meta). New reads, in `PagesStore` or a new `McpStore` next to it: the roll call of one vote with the faction at the
  moment (computed with `FactionTimeline`, as the pages do, never from `vote_records.faction_code`); a deputy's votes
  filtered by bill family and dates (an extension of `VoteFilter`); a search inside one family's speeches; a
  registered bill without a page (for a useful "not found"); the snapshot row (§6.3). Integration tests on the
  fixtures.
- `src/Rada.Mcp/`: the host: `AddServiceDefaults`, an Npgsql data source with a read-only connection, the MCP server
  in stateless HTTP mode on `/mcp`, the tools as thin adapters (arguments → store → projection → answer), the server
  instructions, rate limiting and the `Origin` check (§7).
- `tests/Rada.Mcp.Tests/`: end to end through `mcp::Program` (`extern alias`, as for the API and the site) with the
  SDK's client over the in-process HTTP handler, on a database built from the fixtures.
- `src/Rada.AppHost`: an `mcp` resource with `WithReference(rada)` and an external HTTP endpoint, so Claude Code on the
  same machine reaches it; locally it starts like `api` and `web`. In publish mode (`builder.ExecutionContext.IsPublishMode`)
  the AppHost declares only `mcp` and an Azure PostgreSQL database for the serving copy; the local PostgreSQL with the
  full data, `api`, `web` and `pipeline` exist in run mode only, so the local setup does not change (§5).

Large families are parsed once and kept in memory, as the site does (pages of 512 KB and more, 10 minutes).

## 5. Hosting: Azure or AWS

Prices come from the Azure Retail Prices API and the AWS Price List API, read on 2026-11-28 (AWS lists published
2026-11-19 … 27), in USD, pay-as-you-go, 730 hours a month; documents as named. Product pages showed only placeholders
to a script, so the price APIs are the source.

### 5.1 Comparison

| Point | Azure | AWS |
|---|---|---|
| Compute | **Container Apps, Consumption:** scale to zero, no charge while at zero; active $0.000024 per vCPU-s and $0.000003 per GiB-s; free every month 180,000 vCPU-s, 360,000 GiB-s and 2 million requests (about 100 hours of a 0.5 vCPU / 1 GiB replica); the environment itself is free for consumption-only use; HTTPS on `*.azurecontainerapps.io` built in, 240 s request timeout; no built-in rate limiting | **App Runner is closed to new customers**; ECS Express Mode or Fargate always come with an ALB: Fargate + ALB + three IPv4 addresses ≈ $51 a month whatever the traffic. **Lambda** + Function URL: $0.20 per million requests, free tier 1 million requests and 400,000 GB-s; but the only managed .NET runtime is `dotnet10` (LTS only), so .NET 11 needs a container image or `provided.al2023`, and SnapStart for that is not confirmed; Function URLs do not stream inside a VPC (fine for a stateless JSON server) |
| Cold start of .NET | Microsoft gives no number; a measured hello-world image took 19–20 s cold against 0.07 s warm (Consumption, a 2026 report), users report 10–30 s. Express mode (preview) promises sub-second starts but supports neither Aspire deployment nor managed identity | Lambda, ASP.NET Core minimal API: p90 1.68 s, 0.70 s with tuned SnapStart (managed runtimes only) |
| Database | **PostgreSQL Flexible Server: PostgreSQL 18 GA (18.6)**, `pg_trgm` 1.6 and `vector` 0.8.7 through the `azure.extensions` allow-list; B1ms (1 vCore, 2 GiB) $14.53 a month in Poland Central, storage $0.137 per GB-month with a 32 GB minimum ($4.38), backup free up to the provisioned size; can be stopped for up to 7 days | **RDS for PostgreSQL: 18 GA since 2025-11-14 (18.7)**, `pg_trgm` 1.6, `vector` 0.8.6; db.t4g.micro (1 GiB) $13.87 + 20 GB gp3 $2.74; Aurora Serverless v2 pauses at 0 ACU ($0 compute while paused) but takes 15–30 s to resume |
| Deployment from Aspire | **Works today** (the CLI marks it Preview): `aspire deploy` creates the Container Apps environment, the registry and the managed identity and pushes the images; `AddAzurePostgresFlexibleServer` defaults to Entra authentication without a password, Burstable B1ms and 32 GB; `PublishAsAzureContainerApp((infra, app) => { app.Template.Scale.MinReplicas = 0; app.Template.Scale.MaxReplicas = 1; })`; azd is still supported | `Aspire.Hosting.AWS` 13.7.4: deployment is a **preview** through CDK (Node 22, the CDK CLI, `cdk bootstrap`): projects to ECS Fargate with an ALB, or Lambda; **PostgreSQL on RDS is only planned**, so the database would be provisioned by hand |
| Secrets | managed identity with Microsoft Entra authentication to PostgreSQL: no password at all; Key Vault $0.03 per 10,000 operations if anything is left | IAM authentication to RDS, or Secrets Manager $0.40 per secret per month |
| Telemetry | the OpenTelemetry of `ServiceDefaults` → Azure Monitor / Application Insights; Log Analytics: 5 GB a month free, then $2.99 per GB; logs can be switched off (`none`) | CloudWatch: 5 GB free, $0.63 per GB ingested |
| Region near Ukraine | **Poland Central (Warsaw)**, same prices as Germany West Central and Sweden Central | eu-central-1 (Frankfurt); no Polish region |
| Free tiers and credits | free account: 750 h of B1ms, 32 GB storage and 32 GB backup a month for 12 months, $200 for 30 days, new customers only. **Azure for Students: $100 for 12 months without a card, renewable while a full-time student, plus the 12-month free services** | Free plan: $100 + up to $100 more, for 6 months; then the account is suspended unless upgraded; AWS Educate gives labs, not credits |
| Budget alerts | budgets free; they only alert (an action group can call a function that stops resources) | budgets free; budget actions can stop RDS and EC2 instances |
| IaC in the repository | `aspire publish` writes Bicep (`main.bicep` and a file per resource) to `aspire-output/`, which can be committed and checked for drift; the resource group goes with one command, `az group delete` | CDK/CloudFormation from the preview publisher, plus a hand-written stack for RDS |

### 5.2 Monthly cost

The assumptions: one replica of 0.5 vCPU / 1 GiB; a moderate month is 20,000 requests and 0.4 GB out, in bursts, so
the replica is up about 150 hours. Prices of 2026-11-28.

| Row | Azure, idle | Azure, moderate | AWS (Lambda + RDS), idle | AWS, moderate |
|---|---|---|---|---|
| Compute | $0 (scaled to zero) | $2.70 (free grant covers ~100 of 150 h) | $0 | $0 (free tier) |
| Database | $14.53 (B1ms) | $14.53 | $13.87 (db.t4g.micro) | $13.87 |
| Storage | $4.38 (32 GB) | $4.38 | $2.74 (20 GB) | $2.74 |
| Registry | $5.07 (ACR Basic) or **$0 (GitHub Container Registry, public image)** | same | $0.03 (ECR) | $0.03 |
| Logs | $0 (under 5 GB) | $0 | $0 | $0 |
| Egress | $0 (100 GB free) | $0 | $0 (100 GB free) | $0 |
| **Total** | **$18.91** with GHCR (**$23.98** with ACR) | **$21.61** (**$26.68**) | **$16.64** | **$16.64–16.74** |
| With free credits | free account: about **$0–3** for 12 months | | Free plan credits cover ~6 months | |

What can change it: a replica that never scales to zero costs about $34 a month at 0.5 vCPU / 1 GiB; one replica kept
warm at the idle rate costs about $10 (§5.4). The price list shows new Container Apps meters of $0.10 an hour
("Environment Management Hour" and others) from 2026-11-01; what they apply to is not confirmed, so the deployment
turns on none of the features they might belong to (dedicated profiles, private endpoints, planned maintenance), and
the cost analysis is checked the day after the first deployment.

### 5.3 Recommendation

**Azure, Poland Central:** Container Apps (Consumption, 0–1 replicas), PostgreSQL Flexible Server B1ms with PostgreSQL
18, a managed identity instead of a password, the image in GitHub Container Registry (or ACR Basic if a private
registry is preferred). The reasons: Aspire deploys exactly this combination (Container Apps, PostgreSQL Flexible Server, a managed identity) from the AppHost we already have; scale to zero that costs nothing while idle; the same
PostgreSQL 18 with `pg_trgm` and `vector` as locally; the region closest to Ukraine; credits a student can get without a
card. AWS is cheaper by a few dollars on paper, but App Runner is closed, a container service needs a $20 load balancer,
and Lambda would need .NET 11 packed as a container image without the managed runtime's SnapStart.

### 5.4 Cold start

Claude Code gives a server 30 s to start and 60 s to the first byte of each request; claude.ai gives a tool call 240 s.
A scaled-to-zero replica must start, pull the image if the node does not have it, start .NET and open a database
connection. Microsoft publishes no number; a hello-world image took 19–20 s from zero in a 2026 report, which is
inside both limits but close to Claude Code's 30 s. The plan measures it in step 5 (time to the first answer after 30 minutes
idle, five times). Ways to shorten it, in order of cost: a small image (`chiseled`, ReadyToRun, no SDK), the registry
close to the region, a warm-up of the data source at start; and if a cold start still breaks a client, `minReplicas: 1`
at the idle rate (about $10 a month for 0.5 vCPU / 1 GiB, about $5 for 0.25 / 0.5).

## 6. Data in the cloud

### 6.1 What the server reads

From the queries of `PagesStore` and the new reads of §4:

| Table | Columns the server needs | For |
|---|---|---|
| `bill_pages` | all | overview, debates, votes with factions, search |
| `deputy_pages` | all | deputy overview, search |
| `speech_analysis_pages` | all | model conclusions (only if served, §10) |
| `speeches` | `speech_id`, `question_id`, `debate_date`, `person_id`, `ord`, `speech_type`, `amendment_no`, `utterance_ids`, `segment_ids`, `words` | a speech, search within a family |
| `debates` | `question_id`, `debate_date`, `family_key`, `number`, `stage` | the same |
| `agenda_questions` | `question_id`, `title`, `family_key`, `number` | the same, a deputy's votes by family |
| `segments` | `segment_id`, `lang`, `started_at`, `text`, **only the paragraphs of speeches** | the text of a speech, search |
| `stage_notes` | `segment_id`, `ord`, `text` of those paragraphs | stage directions beside a paragraph |
| `utterances` | `utterance_id`, `sitting_id`, `started_at` of speeches | the time of a speech, its transcript |
| `sittings` | `sitting_id`, `source_url` | the link to the official transcript |
| `persons`, `person_links`, `deputies` | names, links, mandates | the speaker, "not a deputy on the date" |
| `faction_memberships`, `rada_factions` | all | the faction at the moment |
| `vote_events` | `vote_event_id`, `question_id`, `at`, `title`, `kind`, `polarity` | a deputy's votes, the roll call |
| `vote_records` | `vote_event_id`, `rada_id`, `choice` | a deputy's votes, the roll call |
| `vote_faction_tallies` | all | how the faction voted (a deputy's votes) |
| `bills` | `number`, `family_key`, `title`, `registered_at`, `initiator`, `source_url` | "registered, but never debated or voted" |
| `source_snapshots` | `source`, `version` | provenance |

Not needed: the raw ingest (`chron_events`, `question_reporters`, `bill_passings` — already on the pages), ParlaMint
organisations and affiliations, the analysis runs, `pipeline_runs`, `embedding` and `tsv`.

### 6.2 Measured sizes (2026-11-28)

- The whole database: **2,120 MB**. Of it `vote_records` is 1,208 MB (9.37 million rows: 525 MB of table, 684 MB of
  two indexes) and `segments` 559 MB.
- The paragraphs of speeches are 114,475 of 318,643; their text is 57 MB (137 MB as rows with `tsv`).
- The tables of §6.1 as they are, `vote_records` included: about **1.6 GB** on disk; without `vote_records`, about
  0.4 GB. A compressed dump (`pg_dump -Fc`) of them: **68.6 MB** (the pages alone 11.4 MB, `vote_records` 24.0 MB, the
  rest 44.5 MB with all paragraphs).
- The storage of a managed database starts at 32 GB (Azure) or 20 GB (RDS), so 1.6 GB costs nothing extra; the size
  matters only for the alternatives of §6.4 and for the upload.

### 6.3 How the data gets there and stays consistent

A new pipeline command, `publish` (working name), builds a **serving snapshot**:
1. it creates a schema `serving_<built_at>` in a target database and copies into it only the tables, columns and rows
   of §6.1 (the paragraphs of speeches only), with the indexes the queries need;
2. it writes a row into `serving_<built_at>.snapshot`: the pipeline version and git commit, the build time of the
   pages, the source snapshots, the row counts, the configuration of the model's conclusions on the pages, and the
   version of the serving schema that the MCP code expects;
3. it dumps the schema (`pg_dump -Fc`, about 70 MB) and restores it into the cloud database under the same name;
4. in one transaction it renames the live schema to `serving_previous` and the new one to `serving`; the MCP's role
   reads `serving` through `search_path`, so a new snapshot appears at once, and the previous one is the rollback.

The MCP server reads the snapshot row at start and refuses to serve a snapshot whose serving-schema version differs
from its own (a code/data mismatch is an error, not a silent wrong answer). Every answer carries `data.version` and
`data.built_at`; `get_coverage` shows the whole row. Locally the same `publish` writes into a second local database,
which is how the tests and step 3 check it without the cloud.

### 6.4 Alternatives without a managed PostgreSQL

| Variant | Cost of the data | What we lose | Notes |
|---|---|---|---|
| **A. Managed PostgreSQL** (recommended while credits last) | $18.91 a month (B1ms + 32 GB), $0 on the free account for 12 months | nothing | always on: no database cold start; backups; Entra authentication |
| **B. PostgreSQL inside the container app** (a second container whose image already holds the restored snapshot) | $0 when idle; compute of two containers when active | nothing in function: the same PostgreSQL, the same SQL | a bigger image (the snapshot, several hundred MB) → a slower cold start, to be measured; a data update is a new image; no network credentials at all (localhost) |
| C. SQLite (or DuckDB) file in the image | $0 | parity with local PostgreSQL: every query rewritten (arrays, `pg_trgm` → FTS5 trigram), tested twice | not recommended: two implementations of the same reads |
| D. Ready JSON documents in blob storage | pennies | search, a deputy's votes with filters, the roll call: anything not precomputed per key | not recommended |

Since A and B are both PostgreSQL, the code is identical, and moving from A to B when the credits end changes only
the AppHost and the deployment.

## 7. Security on a public endpoint

- **HTTPS only:** the Container Apps ingress terminates TLS 1.2/1.3 and redirects HTTP; the app itself listens on HTTP
  inside the environment.
- **A database role with `SELECT` on the `serving` schema only:** no `INSERT`, `UPDATE`, `DELETE`, DDL or other
  schemas; `default_transaction_read_only = on`, `statement_timeout = 5s`, `idle_in_transaction_session_timeout`. The
  connection is a managed identity, not a password. Aspire may make the app's identity an administrator of the server
  by default (step 4 reads the generated Bicep); if so, the app gets its own Entra role with `SELECT` only
  (`pgaadauth_create_principal` and `GRANT`), and the administrator stays the user's. The pipeline never connects to
  the cloud; `publish` uses that administrator login, which only the user holds.
- **Rate limits** (the ASP.NET Core rate limiter): requests from claude.ai and the Messages API all come from
  Anthropic's two ranges, so a limit per IP would throttle every Claude user together. Hence a **global** token bucket
  (for example 120 calls a minute) and a concurrency limit (8) protect the budget; a per-IP limit (for example 30 a
  minute) applies only outside Anthropic's ranges (Claude Code, scripts). The replica cap of §5 bounds the worst case
  anyway: one replica running all month is about $34.
- **Timeouts and sizes:** a request body at most 64 KB on `/mcp`; a request timeout of 10 s; every query bounded by
  `statement_timeout`.
- **`Origin`:** absent → allowed; present → only an allow-list (set from what claude.ai actually sends, step 5),
  otherwise 403, as the specification requires.
- **Authentication: none at first** (D3). The data is public; the budget is protected by the replica cap, the limits
  and the alerts. OAuth would need an identity provider and would still let anyone sign up; static headers are a beta
  for a limited set of organisations. If abuse appears, the first answer is an IP restriction to Anthropic's ranges
  (which cuts off Claude Code from home), then OAuth.
- **Budget alerts:** an Azure budget on the resource group with alerts at 50 %, 100 % and the forecast; an action
  group that scales the app to zero is optional.
- **Logs without personal data:** tool name, duration, answer size, status, a hash of free-text arguments; never the
  text of a query, never the client's IP (Container Apps' system logs go to Log Analytics; application logs go there
  only through our own `[LoggerMessage]` methods).
- **Health checks:** `/alive` (process) and `/health` (the database and the snapshot row) in every environment, for
  the platform's probes; they answer `Healthy`/`Unhealthy` only, without details.
- **No path to write anything:** the tools are read-only by construction; the host has no other endpoints.

## 8. Tools

### 8.1 Catalogue

No resources and no prompts at first: tools are the only thing every client (the Messages API included) supports.
One prompt ("explain a bill with sources") may come later, if claude.ai shows that users need a starting point.

| Tool | Purpose | Input (constraints) | Output | Data | Size on 5599 / 2178 |
|---|---|---|---|---|---|
| `search_bills` | Find bill families by number or title words | `query` (1–100 chars; numbers as `BillQuery.Parse`: `5599`, `№ 5599`, `5599-п3`); `limit` 1–10 | candidates: number, title, debates, speeches, last debate, transcripts or votes only | `PagesStore.SearchBillsAsync`, `bills` | 0.6 KB / — |
| `get_bill` | What happened to a bill: the family, its register steps, every debate with its deciding votes | `number` (any member's number) | §9 example | `bill_pages` | 10.2 KB / about 14 KB |
| `get_debate` | One debate: speakers in order with their faction at the moment and own votes, every vote | `number` + `stage` (`R1`, `R1W`, `R2`, `CANCEL`, `REJECT`, `REPEAT`, `ADOPTION`, `OTHER`) and optional `date`, or `question_id`; `cursor` | header, speeches, votes; 25 + 25 per page | `bill_pages` | R1: 7.6 KB; R2: 21.4 KB; the largest debate of 2178 (286 votes, 156 speeches): 146 KB whole → 17.6 KB a page |
| `get_vote` | One roll-call vote: totals, factions at the moment, who voted otherwise than their faction's majority | `vote_event_id`; `deputies` = `deviating` (default) \| `all`; `faction` (optional) | §9 example | `bill_pages`, `vote_records`, `faction_memberships` | 3.6 KB; with all 422 deputies 28.9 KB → one faction at a time |
| `search_deputies` | Find a deputy by any name they had | `query` (2–100 chars), `limit` 1–10 | candidates: rada_id, name, mandate, faction now, speeches | `PagesStore.SearchDeputiesAsync` | 0.3 KB |
| `get_deputy` | A deputy at a glance: mandate, factions over time, votes by year, how often against the faction majority, latest such deciding votes, bills spoken on | `rada_id` | §9 example | `deputy_pages` | 4.8 KB |
| `get_deputy_votes` | A deputy's votes with filters | `rada_id`; `bill` (number, optional); `from`, `to` (dates); `deciding_only`; `against_faction_majority`; `limit` 1–50; `cursor` | rows with the faction at the moment and its result | `PagesStore.GetDeputyVotesAsync` extended | 4.9 KB (33 votes on 5599) |
| `search_speeches` | Paragraphs inside one bill family: by words, by speaker, by stage | `bill`; `query` (optional, 2–100 chars); `speaker_rada_id` (optional); `stage` (optional); `cursor` | speeches with their matching paragraphs and `segment_id`s | `speeches`, `segments` | 20.0 KB (Venislavskyi, R2, 14 speeches in full) |
| `get_speech` | One speech in full, paragraph by paragraph | `speech_id`; `cursor` | header and paragraphs | `PagesStore.GetSpeechAsync` | 2.8 KB; the longest speech (16,639 words, 185 KB) in 8 pages |
| `get_model_conclusions` | **The model's reading** of speeches: stance and arguments with verified quotes, clearly labelled | `bill`; `stage`, `speaker_rada_id`, `stance`, `argument_polarity` (optional); `cursor` | §9 example | `speech_analysis_pages` | 10.7 KB a page of 10 speeches (all 27 with arguments against: 34.9 KB) |
| `get_coverage` | Sources, snapshot, coverage, rules, licences, how to report an error | none | §9 example | `snapshot`, meta | 1.1 KB |

**Search of speeches without embeddings.** Hybrid search with embeddings belongs to M6, and the database has no
embeddings (0 of 318,643 paragraphs). `search_speeches` is the honest substitute: it searches **inside one bill
family** (by words, case-insensitive substring, no lemmas, so «олігарх» finds «олігархів» but «олігархія» needs its
own stem), by speaker and by stage. It cannot answer "who across the convocation said X" — the tool description says
so, and Claude is told to search for the bill first. On the largest family (2178) a word in 1,468 paragraphs takes
102 ms.

**"Not found"** is an `isError` result that says what to do next. For example, `get_bill("5598")`:

```json
{
  "error": "not_found",
  "message": "No debated or voted bill family contains 5598.",
  "registered": {"number": "5598", "date": "2021-06-02", "initiator": "Народний депутат України", "title": "про внесення змін до Закону України \"Про забезпечення функціонування української мови як державної\" з метою прирівняння посвідчення щодо вільного володіння державною мовою до державного сертифікату про рівень володіння державною мовою", "card_url": "http://w1.c1.rada.gov.ua/pls/zweb2/webproc4_1?pf3511=72104"},
  "why": "It is registered, but had no plenary debate or roll-call vote in 2019-08-29…2026-10-16.",
  "next": "search_bills(query) with words of the title finds related families."
}
```

`search_deputies` always returns candidates (with the mandate and the faction, so namesakes can be told apart);
`get_debate` with an ambiguous `number` + `stage` (2178 has eleven second-reading days) returns the list of matching
debates with their `question_id` and dates.

### 8.2 The questions people ask, and the calls that answer them

The questions are in Ukrainian, as users will ask them; the English gloss is in parentheses.

| # | Question | Calls | What the data gives |
|---|---|---|---|
| 1 | «Що сталося із законопроєктом 5599?» (What happened to bill 5599?) | `get_bill("5599")` | registered 2021-06-02 by the President; R1 2021-07-01, 275 for / 39 against; R2 2021-09-23, 279 / 54; 12 resolutions to cancel rejected on 2021-10-19; signed 2021-11-08 |
| 2 | «Як голосували фракції за 5599 у другому читанні?» (How did the factions vote on 5599 in the second reading?) | `get_bill` → `get_vote(15540)` | the breakdown at the moment of the vote; «Слуга народу» 229 / 1, «Батьківщина» 20 abstained… |
| 3 | «Хто виступав у першому читанні 5599?» (Who spoke at the first reading?) | `get_debate("5599", "R1")` | 8 speeches; the reporter was not a deputy on the date; the co-reporter from the committee |
| 4 | «Що казав Веніславський про правки до 5599?» (What did Venislavskyi say about the amendments?) | `search_deputies("Веніславський")` → `search_speeches("5599", speaker_rada_id=285, stage="R2")` | 14 speeches, the paragraphs verbatim with `segment_id` |
| 5 | «Як голосувала Буймістер щодо 5599 і чи йшла проти своєї фракції?» (How did Buimister vote on 5599, and against her faction?) | `search_deputies("Буймістер")` → `get_deputy_votes(200, bill="5599")` | against at both deciding votes while in «Слуга народу» (231 of 233 and 229 of 234 members present voted for); absent at the resolutions |
| 6 | «Чи голосував депутат N проти своєї фракції і коли?» (Did deputy N vote against their faction, and when?) | `search_deputies(N)` → `get_deputy(id)` → `get_deputy_votes(id, against_faction_majority=true, deciding_only=true)` | the share and the dated list with vote ids |
| 7 | «Хто зі „Слуги народу“ не підтримав 5599 в цілому?» (Who in Servant of the People did not support 5599 as a whole?) | `get_vote(15540)` | the deviating deputies of that faction, with the rule |
| 8 | «Які аргументи звучали проти?» (What arguments were made against?) | `get_model_conclusions("5599", argument_polarity="con")` | the model's claims with verbatim quotes and the warning; with conclusions off: `search_speeches` and Claude reads them itself, and says that the reading is its own |
| 9 | «Скільки правок розглянули в другому читанні і які прийняли?» (How many amendments were voted, which passed?) | `get_debate("5599", "R2")` | 13 amendment votes with results, the reporter's speech for each |
| 10 | «Хто ініціював постанови про скасування рішення щодо 5599?» (Who initiated the resolutions to cancel?) | `get_bill("5599")` → `get_debate("5599-П")` | the register says only «Народний депутат України»: the authors' names are **not in the data**; who spoke on them is |
| 11 | «Чи згадували РНБО в обговоренні 5599?» (Was the NSDC mentioned in the debate on 5599?) | `search_speeches("5599", query="РНБО")` | 14 paragraphs in 9 speeches |
| 12 | «Які законопроєкти про олігархів розглядала Рада?» (Which bills on oligarchs did the Rada consider?) | `search_bills("олігарх")` | 5599 and 9419 (title words only) |
| 13 | «Як Тимошенко голосувала і що казала щодо 5599?» (How did Tymoshenko vote and what did she say on 5599?) | `search_deputies` → `get_deputy_votes(362, bill="5599")` → `search_speeches("5599", speaker_rada_id=362)` | votes with the faction at the moment, and her speech verbatim |
| 14 | «Що відомо про законопроєкт 15555?» (What is known about bill 15555?) | `get_bill("15555")` | votes only (2026-10-13): transcripts end on 2023-11-10 |
| 15 | «Звідки ці дані і наскільки їм можна вірити?» (Where is this data from, and how far can it be trusted?) | `get_coverage()` | sources, snapshot, coverage, rules, what the model's conclusions are and are not |

## 9. The format of the answers

### 9.1 What "ideal data for Claude" means here

1. **Shaped by questions, not by pages.** Each tool answers one kind of question in one call; an overview first,
   details by identifier (the advice of Anthropic's tool-writing post: a few workflow tools rather than a wrapper per
   endpoint).
2. **One compact JSON,** the same in the text block and in `structuredContent` (§2), with an `outputSchema` per tool.
   JSON rather than Markdown because Claude Code shows the model the structured JSON anyway, and identifiers survive
   intact. Field names are English `snake_case`, as in the page contract.
3. **Names, not codes,** where a code would need a lookup: factions by their short names, choices as words, the stage
   with `stage_name`. Codes stay only where they are identifiers to cite or to pass back: `vote_event_id`,
   `segment_id`, `speech_id`, `question_id`, `rada_id`.
4. **Tables as columns and rows** where the rows are many and alike (results of votes, a deputy's votes, register
   steps): the column names once, the rows as arrays; about 40 % fewer bytes than objects.
5. **The meaning of a vote is spelled out:** `for_means` is "for the bill", "against the bill" (a resolution to
   cancel), "for the amendment" or "procedural decision". Without it a model reads a "for" on a cancellation
   resolution as support for the law.
6. **Every block names its source** once (`rada_data`, `parlamint`, `vote`) and says, where it matters, that the
   faction is the official membership at the moment. Official links travel with the facts: the transcript of the
   sitting, the bill's card, the deputy's profile.
7. **The model's conclusions never mix with facts:** only `get_model_conclusions` returns them, and its answer begins
   with a warning and carries the model, the prompt version, the runs and the quote check (`exact` / `snapped`);
   `unclear` is a normal label.
8. **The unknown is said, not left out:** coverage (transcripts end on 2023-11-10), `"note": "not a deputy on the
   date"`, `"guest": true`, `"alignment": "fill"`, "votes only", "the authors' names are not in the register",
   `null` with a reason.
9. **Data is never translated:** quotes, titles, faction names stay as they are. Times are Kyiv local time without an
   offset, as on the pages.
10. **Deterministic:** the same arguments on the same snapshot give the same bytes; `data.version` lets an answer be
    cited and reproduced.
11. **Next steps in the answer:** `next` names the tool to call for details, and a cut answer gives `next_cursor` and
    the total.

### 9.2 Budget

| | Bytes of text | Tokens (estimate) |
|---|---|---|
| Typical answer | ≤ 12 KB | ≤ 3,500 |
| Hard cap, enforced by the projection and tested on 2178 | 24 KB | about 6,000–8,000 |
| Claude Code: warning / limit | — | 10,000 / 25,000 (and 50,000 characters) |
| claude.ai | about 150,000 characters | — |

The token numbers are an estimate (Cyrillic characters / 2.2 + other characters / 3.2), conservative for Ukrainian
text. Step 1 replaces them with what Claude Code reports (and with the token-counting API if the user provides a key).

Measured on the prototype, full database:

| Answer | Bytes | Tokens (est.) |
|---|---|---|
| `search_bills("№ 5599")` | 632 | 170 |
| `get_bill("5599")` | 10,185 | 2,940 |
| `get_bill("2178")` (25 members, 35 debates, 15 deciding votes) | about 14,200 | about 4,100 |
| `get_debate("5599", "R1")` | 7,578 | 2,000 |
| `get_debate("5599", "R2")`, 25 of 28 speeches and 17 votes | 21,422 | 5,670 |
| the largest debate of 2178, whole / 25 + 25 a page | 145,836 / 17,551 | 40,360 / 4,840 |
| `get_vote(15540)` / with all 422 deputies | 3,557 / 28,924 | 960 / 7,150 |
| `search_deputies("Веніславський")` | 324 | 90 |
| `get_deputy(285)` | 4,794 | 1,270 |
| `get_deputy_votes(200, bill="5599")` | 4,927 | 1,450 |
| `search_speeches("5599", speaker_rada_id=285, stage="R2")` | 20,049 | 5,020 |
| `get_speech(…Веніславський…:0)` | 2,753 | 690 |
| `get_model_conclusions("5599", argument_polarity="con")`, 10 of 27 | 10,675 | 2,750 |
| `get_coverage()` | 1,134 | 350 |

For comparison, the stored page of 5599 is 273,614 bytes (the model's analyses 114,651 of them), and of 2178
3,478,419 bytes.

### 9.3 Every answer on 5599

Real data from the full database (snapshot built 2026-11-17). Long lists are cut here with `"… N more"`; the server
cuts only at the budget, with a cursor.

**`search_bills`** (`query: "№ 5599"`)

```json
{
  "query": "№ 5599",
  "read_as": {
    "number": "5599"
  },
  "bills": [
    {"number": "5599", "title": "Проект Закону про запобігання загрозам національній безпеці, пов'язаним із надмірним впливом осіб, які мають значну економічну або політичну вагу в суспільному житті (олігархів)", "family_numbers": 20, "last_debate": "2021-10-19", "debates": 17, "speeches": 61, "transcripts": "yes"}
  ],
  "next": "get_bill(number) for the overview of a family",
  "data": {
    "version": "1.0.0+77e5ee5",
    "built_at": "2026-11-17T14:47:39Z"
  }
}
```

**`get_bill`** (`number: "5599"`)

```json
{
  "bill": {
    "number": "5599",
    "title": "Проект Закону про запобігання загрозам національній безпеці, пов'язаним із надмірним впливом осіб, які мають значну економічну або політичну вагу в суспільному житті (олігархів)",
    "initiator": "Президент України",
    "registered": "2021-06-02",
    "rubric": "Безпека і оборона",
    "status": "Закон підписано",
    "status_date": "2021-11-08",
    "card_url": "http://w1.c1.rada.gov.ua/pls/zweb2/webproc4_1?pf3511=72105",
    "source": "rada_data"
  },
  "family": {
    "source": "rada_data",
    "columns": ["number", "role", "status", "status_date", "title"],
    "rows": [
      ["5599-1", "alternative", "Заслухано та знято з розгляду", "2021-07-01", "про деолігархізацію, сприяння конкуренції, очищення влади від корупційних впливів і соціальну відповідальність бізнесу"],
      ["5599-2", "alternative", "Заслухано та знято з розгляду", "2021-07-01", "про запобігання загрозам національній безпеці, пов'язаним із надмірним впливом осіб, які мають значну економічну або політичну вагу в суспільному житті (олігархів)"],
      ["5599-3", "alternative", "Заслухано та знято з розгляду", "2021-07-01", "про чесну політику та чесну владу"],
      ["5599-П", "resolution", "Відхилено та знято з розгляду", "2021-10-19", null],
      "… 15 more"
    ]
  },
  "register_steps": {
    "source": "rada_data",
    "number": "5599",
    "rows": [
      ["2021-06-02", "Передано на розгляд керівництву"],
      ["2021-06-02", "Одержано Верховною Радою України"],
      ["2021-06-02", "Визначено Президентом як невідкладний"],
      ["2021-06-03", "Направлено на розгляд Комітету"],
      ["2021-06-04", "Надано для ознайомлення"],
      ["2021-07-01", "Прийнято в першому читанні"],
      ["2021-07-01", "Включено до порядку денного"],
      ["2021-07-01", "Надано подання Комітету про розгляд"],
      ["2021-09-23", "Закон прийнято"],
      ["2021-09-23", "Надано порівняльну таблицю (друге читання)"],
      ["2021-11-02", "Надано пропозиції щодо усунення неузгодженостей"],
      ["2021-11-03", "Прийнято пропозиції щодо усунення неузгодженостей"],
      ["2021-11-04", "Повернуто з підписом Голови Верховної Ради України"],
      ["2021-11-05", "Повернуто з підписом від Президента України"],
      ["2021-11-05", "Закон направлено на підпис Президенту України"]
    ]
  },
  "debates": {
    "source": "parlamint+vote",
    "result_columns": ["for", "against", "abstain", "not_voting", "absent"],
    "rows": [
      {"question_id": 20210701183, "date": "2021-07-01", "number": "5599", "stage": "R1", "stage_name": "first reading", "speeches": 8, "votes": 4, "deciding_votes": [{"vote_event_id": 14273, "at": "2021-07-01T17:56:55", "kind": "basis", "for_means": "for the bill", "result": [275, 39, 19, 8, 81], "adopted": true}]},
      {"question_id": 20210701184, "date": "2021-07-01", "number": "5599-1", "stage": "OTHER", "stage_name": "no deciding vote", "speeches": 1, "votes": 0},
      {"question_id": 20210701185, "date": "2021-07-01", "number": "5599-2", "stage": "OTHER", "stage_name": "no deciding vote", "speeches": 1, "votes": 0},
      {"question_id": 20210701186, "date": "2021-07-01", "number": "5599-3", "stage": "OTHER", "stage_name": "no deciding vote", "speeches": 1, "votes": 0},
      {"question_id": 202109232, "date": "2021-09-23", "number": "5599", "stage": "R2", "stage_name": "second reading", "speeches": 28, "votes": 17, "deciding_votes": [{"vote_event_id": 15540, "at": "2021-09-23T13:50:30", "kind": "whole", "for_means": "for the bill", "result": [279, 54, 27, 19, 43], "adopted": true}]},
      {"question_id": 202110195, "date": "2021-10-19", "number": "5599-П", "stage": "CANCEL", "stage_name": "resolution to cancel the adoption", "speeches": 10, "votes": 1, "deciding_votes": [{"vote_event_id": 15916, "at": "2021-10-19T13:24:52", "kind": "cancel_resolution", "for_means": "against the bill", "result": [67, 58, 176, 53, 67], "adopted": false}]},
      "… 11 more"
    ]
  },
  "transcripts": [
    {"date": "2021-07-01", "url": "https://www.rada.gov.ua/meeting/stenogr/show/7770.html"},
    {"date": "2021-09-23", "url": "https://www.rada.gov.ua/meeting/stenogr/show/7828.html"},
    {"date": "2021-10-19", "url": "https://www.rada.gov.ua/meeting/stenogr/show/7854.html"}
  ],
  "coverage": "Transcripts 2019-08-29…2023-11-10 (ParlaMint-UA 4.0.1); every debate of this family is inside it.",
  "next": ["get_debate(number, question_id) for speakers and every vote of one debate", "get_vote(vote_event_id) for the faction breakdown and the roll call"],
  "data": {
    "version": "1.0.0+77e5ee5",
    "built_at": "2026-11-17T14:47:39Z"
  }
}
```

**`get_debate`** (`number: "5599", stage: "R1"`): whole

```json
{
  "debate": {
    "question_id": 20210701183,
    "date": "2021-07-01",
    "number": "5599",
    "stage": "R1",
    "stage_name": "first reading",
    "title": "Проект Закону про запобігання загрозам національній безпеці, пов'язаним із надмірним впливом осіб, які мають значну економічну або політичну вагу в суспільному житті (олігархів)",
    "transcript_url": "https://www.rada.gov.ua/meeting/stenogr/show/7770.html",
    "parlamint_sitting": "ParlaMint-UA_2021-07-01-m1"
  },
  "speeches": {
    "source": "parlamint",
    "faction": "at the time of the speech (official membership)",
    "total": 8,
    "rows": [
      {"speech_id": "20210701183:20210701:ДенисЛеонтійовичМалюська.1981:0", "at": "2021-07-01T17:32:55", "speaker": "Малюська Денис Леонтійович", "rada_id": 221, "faction": null, "note": "not a deputy on the date", "type": "report", "words": 258, "excerpt": "Доброго дня, колеги! Вашій увазі з розрахуванням на вашу підтримку пропонується президентський законопроект 5599 щодо олігархів. Я думаю, що його зміст уже відомий багатьом народним депутатам. Тому я лише коротко окреслю основні положення…"},
      {"speech_id": "20210701183:20210701:ОлександрАнатолійовичКачура.1990:0", "at": "2021-07-01T17:42:36", "speaker": "Качура Олександр Анатолійович", "rada_id": 248, "faction": "Слуга народу", "type": "procedural", "words": 11, "excerpt": "Олександр Качура, фракція \"Слуга народу\". Прошу передати слово Петру Олексійовичу Порошенку.", "own_votes": {"14273": "for"}},
      {"speech_id": "20210701183:20210701:АннаКостянтинівнаСкороход.1990:0", "at": "2021-07-01T17:43:08", "speaker": "Скороход Анна Костянтинівна", "rada_id": 75, "faction": "Партія За майбутнє", "type": "discussion", "words": 247, "excerpt": "Шановні колеги, депутатська група \"Партія \"За майбутнє\" обов’язково підтримає законопроект проти олігархів. Тому, що такої \"казки\" ми всі з вами чекали, адже один з ваших колег в прямому ефірі на одному з телеканалів сказав, що ж очікує на…", "own_votes": {"14273": "for"}},
      {"speech_id": "20210701183:20210701:ЮліяВолодимирівнаТимошенко.1960:0", "at": "2021-07-01T17:45:46", "speaker": "Тимошенко Юлія Володимирівна", "rada_id": 362, "faction": "Батьківщина", "type": "discussion", "words": 240, "excerpt": "Шановні друзі, чесно кажучи, приємно читати подібні законопроекти, це просто такий треш, що хочеться сміятися реально. Чесно кажучи, мене важко обвинуватити в тому, що я десь там за олігархів, я єдиний політик, якого. Я рада, що вам це…", "own_votes": {"14273": "abstain"}},
      {"speech_id": "20210701183:20210701:ІринаВолодимирівнаГеращенко.1971:0", "at": "2021-07-01T17:47:59", "speaker": "Геращенко Ірина Володимирівна", "rada_id": 388, "faction": "Європейська солідарність", "type": "discussion", "words": 285, "excerpt": "Хотіла передати слово другу Кіркорова, олігарху Зеленському, але він побоявся прийти до парламенту представити цей законопроект. Тому Гео Леросу слово, будь ласка.", "own_votes": {"14273": "against"}},
      {"speech_id": "20210701183:20210701:ГеоБагратовичЛерос.1989:0", "at": "2021-07-01T17:50:57", "speaker": "Лерос Гео Багратович", "rada_id": 223, "faction": "Позафракційні", "type": "discussion", "words": 100, "excerpt": "Шановні депутати! Найвідоміше подружжя України вирішило, що вони готові до наступного кроку: Зеленський та Єрмак хочуть офіційно стати олігархами. Це схоже єдина мета цього законопроекту, бо це повний фарс, давайте розберемося в цьому…", "own_votes": {"14273": "against"}},
      {"speech_id": "20210701183:20210701:СергійІвановичРахманін.1969:0", "at": "2021-07-01T17:52:17", "speaker": "Рахманін Сергій Іванович", "rada_id": 416, "faction": "Голос", "type": "vote_motive", "words": 168, "excerpt": "Шановні друзі, була така розумна людина, двічі спікер Верховної Ради Іван Плющ, який свого часу вчив молодих законотворців. Він казав, що ви маєте писати все, що завгодно і мають бути три критерії: вашим нащадкам не має бути страшно, не має…", "own_votes": {"14273": "against"}},
      {"speech_id": "20210701183:20210701:ОлександрМихайловичЗавітневич.1973:0", "at": "2021-07-01T17:53:49", "speaker": "Завітневич Олександр Михайлович", "rada_id": 238, "faction": "Слуга народу", "type": "co_report", "words": 236, "excerpt": "Шановні колеги, Комітет Верховної Ради України з питань національної безпеки, оборони та розвідки на своєму засіданні 30 червня 2021 року розглянув проект Закону України про запобігання загрозам національній безпеці, пов’язаним із надмірним…", "own_votes": {"14273": "for"}}
    ]
  },
  "votes": {
    "source": "vote",
    "result_columns": ["for", "against", "abstain", "not_voting", "absent"],
    "faction": "membership at the time of the vote",
    "total": 4,
    "rows": [
      {"vote_event_id": 14271, "at": "2021-07-01T17:32:16", "kind": "include_in_agenda", "for_means": "procedural decision", "result": [264, 37, 23, 21, 77], "adopted": true},
      {"vote_event_id": 14272, "at": "2021-07-01T17:32:38", "kind": "shortened_procedure", "for_means": "procedural decision", "result": [256, 4, 63, 22, 77], "adopted": true},
      {"vote_event_id": 14273, "at": "2021-07-01T17:56:55", "kind": "basis", "for_means": "for the bill", "result": [275, 39, 19, 8, 81], "adopted": true, "by_faction": {"Слуга народу": [231, 1, 0, 1, 11], "Опозиційна платформа-за життя": [0, 0, 0, 0, 44], "Європейська солідарність": [0, 24, 0, 2, 1], "Батьківщина": [0, 0, 16, 1, 8], "Партія За майбутнє": [18, 0, 0, 1, 3], "Позафракційні": [8, 1, 3, 1, 7], "Голос": [0, 13, 0, 1, 6], "Довіра": [18, 0, 0, 1, 1]}},
      {"vote_event_id": 14274, "at": "2021-07-01T17:57:52", "kind": "shorten_deadline", "for_means": "procedural decision", "result": [216, 41, 48, 34, 83], "adopted": false}
    ]
  },
  "next_cursor": null,
  "next": ["get_speech(speech_id) for a full text", "get_vote(vote_event_id) for the roll call"],
  "data": {
    "version": "1.0.0+77e5ee5",
    "built_at": "2026-11-17T14:47:39Z"
  }
}
```

**`get_vote`** (`vote_event_id: 15540`)

```json
{
  "vote": {
    "vote_event_id": 15540,
    "at": "2021-09-23T13:50:30",
    "title": "Поіменне голосування про проект  Закону про запобігання загрозам національній безпеці, пов'язаним із надмірним впливом осіб, які мають значну економічну або політичну вагу в суспільному житті (олігархів) (№5599) - у другому читанні та в цілому",
    "number": "5599",
    "stage": "R2",
    "kind": "whole",
    "for_means": "for the bill",
    "result": [279, 54, 27, 19, 43],
    "adopted": true,
    "anchor_segment_id": "ParlaMint-UA_2021-09-23-m0.u76.p9",
    "transcript_url": "https://www.rada.gov.ua/meeting/stenogr/show/7828.html",
    "source": "vote"
  },
  "result_columns": ["for", "against", "abstain", "not_voting", "absent"],
  "by_faction": {
    "Слуга народу": {"result": [229, 1, 0, 4, 10], "majority": "for"},
    "Опозиційна платформа-за життя": {"result": [0, 20, 1, 9, 14], "majority": "not for"},
    "Європейська солідарність": {"result": [0, 23, 1, 0, 3], "majority": "not for"},
    "Батьківщина": {"result": [0, 0, 20, 2, 3], "majority": "not for"},
    "Партія За майбутнє": {"result": [18, 0, 1, 0, 3], "majority": "for"},
    "Позафракційні": {"result": [6, 5, 1, 0, 8], "majority": null},
    "Голос": {"result": [11, 5, 1, 1, 2], "majority": "for"},
    "Довіра": {"result": [15, 0, 2, 3, 0], "majority": "for"}
  },
  "against_faction_majority": {
    "rule": "for vs not for among members present; ties, non-affiliated and factions under 5 present are not counted",
    "columns": ["name", "rada_id", "faction", "choice"],
    "rows": [
      ["Буймістер Людмила Анатоліївна", 200, "Слуга народу", "against"],
      ["Володіна Дар’я Артемівна", 264, "Слуга народу", "not_voting"],
      ["Медяник В’ячеслав Анатолійович", 18, "Слуга народу", "not_voting"],
      ["Петруняк Євген Васильович", 287, "Слуга народу", "not_voting"],
      ["Юнаков Іван Сергійович", 263, "Слуга народу", "not_voting"],
      ["Василенко Леся Володимирівна", 424, "Голос", "against"],
      "… 12 more"
    ]
  },
  "note": "Factions are the official membership at 2021-09-23 13:50:30. The portal's own faction code differs for 63 of 422 deputies in this vote (it reflects membership when the file was generated).",
  "next": "get_vote(15540, deputies=\"all\") lists every deputy by faction and choice",
  "data": {
    "version": "1.0.0+77e5ee5",
    "built_at": "2026-11-17T14:47:39Z"
  }
}
```

**`search_deputies`** (`query: "Веніславський"`)

```json
{
  "query": "Веніславський",
  "deputies": [
    {"rada_id": 285, "name": "Веніславський Федір Володимирович", "mandate": ["2019-08-29", null], "faction_now": "Слуга народу", "speeches": 133}
  ],
  "next": "get_deputy(rada_id)",
  "data": {
    "version": "1.0.0+77e5ee5",
    "built_at": "2026-11-17T14:47:39Z"
  }
}
```

**`get_deputy`** (`rada_id: 285`)

```json
{
  "deputy": {
    "rada_id": 285,
    "name": "Веніславський Федір Володимирович",
    "other_names": [],
    "mandate": ["2019-08-29", null],
    "profile_url": "http://itd.rada.gov.ua/mps/info/page/21009",
    "source": "rada_data"
  },
  "factions": [
    ["Позафракційні", "2019-08-29T12:00:00", "2019-08-29T14:16:37"],
    ["Слуга народу", "2019-08-29T14:16:37", null]
  ],
  "votes_by_year": {
    "columns": ["year", "for", "against", "abstain", "not_voting", "absent"],
    "rows": [
      [2019, 1011, 23, 393, 103, 160],
      [2020, 1642, 240, 1841, 123, 308],
      [2021, 2115, 171, 2902, 195, 305],
      [2022, 1704, 1, 348, 161, 18],
      [2023, 1739, 6, 559, 294, 248],
      [2024, 1503, 2, 328, 278, 204],
      [2025, 1474, 12, 238, 292, 262],
      [2026, 882, 29, 71, 202, 3]
    ],
    "source": "vote"
  },
  "against_faction_majority": {
    "all_votes": "1036 of 20878",
    "deciding_votes": "227 of 5137",
    "rule": "for vs not for among faction members present; ties, non-affiliated and factions under 5 present not counted",
    "latest_deciding": [
      [35771, "2026-10-13T12:58:51", "15555", "basis", "not_voting", "182 of 207 for"],
      [35484, "2026-09-01T13:38:45", "15112-6", "return_or_reject", "for", "70 of 196 for"],
      [35482, "2026-09-01T13:38:02", "15112-6", "basis", "for", "73 of 195 for"],
      [35481, "2026-09-01T13:37:39", "15112-5", "return_or_reject", "for", "68 of 195 for"],
      [35479, "2026-09-01T13:36:56", "15112-5", "basis", "for", "84 of 196 for"]
    ]
  },
  "speeches": {
    "total": 133,
    "bills": 110,
    "top_bills_columns": ["number", "speeches", "last", "title"],
    "top_bills": [
      ["5599", 16, "2021-10-19", "Проект Закону про запобігання загрозам національній безпеці, пов'язаним із надмірним впливом осіб, які мають значну економічну або політичну вагу в суспільному житті (олігархів)"],
      ["3475", 2, "2022-02-17", "Пропозиції Президента до Закону \"Про адміністративну процедуру\""],
      ["6302", 2, "2022-01-27", "Проект Закону про внесення змін до деяких законодавчих актів України щодо уточнення завдань та основ підготовки і ведення національного спротиву"],
      "… 7 more"
    ]
  },
  "coverage": "Speeches 2019-08-29…2023-11-10 (transcripts end there); votes until 2026-10-16.",
  "next": ["get_deputy_votes(rada_id, bill, against_faction_majority, ...)", "search_speeches(number, speaker_rada_id)"],
  "data": {
    "version": "1.0.0+77e5ee5",
    "built_at": "2026-11-17T14:47:39Z"
  }
}
```

**`get_deputy_votes`** (`rada_id: 200, bill: "5599"`)

```json
{
  "deputy": {
    "rada_id": 200,
    "name": "Буймістер Людмила Анатоліївна"
  },
  "filter": {
    "bill": "5599"
  },
  "bills": {
    "5599": "Проект Закону про запобігання загрозам національній безпеці, пов'язаним із надмірним впливом осіб, які мають значну економічну або політичну вагу в суспільному житті (олігархів)"
  },
  "columns": ["vote_event_id", "at", "number", "kind", "for_means", "choice", "faction", "faction_for_of_present", "vs_faction_majority"],
  "rows": [
    [14271, "2021-07-01T17:32:16", "5599", "include_in_agenda", "procedural decision", "absent", "Слуга народу", "226/232", null],
    [14272, "2021-07-01T17:32:38", "5599", "shortened_procedure", "procedural decision", "absent", "Слуга народу", "220/232", null],
    [14273, "2021-07-01T17:56:55", "5599", "basis", "for the bill", "against", "Слуга народу", "231/233", "against"],
    [14274, "2021-07-01T17:57:52", "5599", "shorten_deadline", "procedural decision", "against", "Слуга народу", "207/231", "against"],
    [15524, "2021-09-23T12:48:11", "5599", "procedural", "procedural decision", "against", "Слуга народу", "215/228", "against"],
    [15525, "2021-09-23T13:03:18", "5599", "procedural", "procedural decision", "against", "Слуга народу", "186/226", "against"],
    "… 27 more"
  ],
  "total": 33,
  "next_cursor": null,
  "source": "vote",
  "faction": "membership at the time of each vote",
  "data": {
    "version": "1.0.0+77e5ee5",
    "built_at": "2026-11-17T14:47:39Z"
  }
}
```

**`search_speeches`** (`bill: "5599", speaker_rada_id: 285, stage: "R2"`)

```json
{
  "filter": {
    "bill": "5599",
    "speaker_rada_id": 285,
    "stage": "R2"
  },
  "speaker": {
    "name": "Веніславський Федір Володимирович",
    "rada_id": 285,
    "faction": "Слуга народу"
  },
  "speeches": [
    {"speech_id": "202109232:20210923:ФедірВолодимировичВеніславський.1969:0", "date": "2021-09-23", "type": "report", "amendment_no": null, "paragraphs": [["ParlaMint-UA_2021-09-23-m0.u6.p1", "Шановні колеги! Оскільки Президент України визнав законопроект 5599 невідкладним, я пропоную прийняти процедурне рішення у Верховній Раді ad hoc, відповідно до частини третьої статті 50 та до частини третьої статті 101 про скорочення строку надання народним депутатам України законопроекту до другого читання наполовину."], ["ParlaMint-UA_2021-09-23-m0.u20.p1", "Шановні колеги, Комітет Верховної Ради з питань національної безпеки, оборони і розвідки на своєму засіданні визначив, що цей законопроект варто розглядати структурними частинами, а саме визначивши: структурними частинами є статті відповідно до частини третьої статті 119 Конституції України, відповідно до частини другої і третьої статті 45 Конституції України може процедурне рішення розглядати цей законопроект на пленарному засіданні Верховної Ради України по структурних частинах, які визначив Комітет Верховної Ради України з прав людини. У випадку голосування позитивного за ту чи іншу структурну частину відповідна правка вважається схваленою і вона має, оскільки зумовлюючи вирішальний характер по відношенню до інших, інші не розглядаються і на голосування не ставляться."], ["ParlaMint-UA_2021-09-23-m0.u20.p2", "Дякую."]]},
    {"speech_id": "202109232:20210923:ФедірВолодимировичВеніславський.1969:10", "date": "2021-09-23", "type": "amendment", "amendment_no": 10, "paragraphs": [["ParlaMint-UA_2021-09-23-m0.u50.p1", "Дякую, Руслан Олексійович. Комітет Верховної Ради з питань національної безпеки, оборони та розвідки визначив 13 зумовлюючих, вирішальних поправок, які врахували ті пропозиції народних депутатів України, які покращували цей закон. І перша така поправка, яку комітет Верховної Ради рекомендує вважати вирішальною, зумовлюючою по відношенню до інших, це поправка номер 10 щодо назви статті закону."], ["ParlaMint-UA_2021-09-23-m0.u50.p2", "Суть цієї поправки полягає в тому, що в назві статті закону словосполучник \"або\" – \"економічний або політичний вплив\" – замінити \"та\", тобто поєднати два впливи."], ["ParlaMint-UA_2021-09-23-m0.u50.p3", "Голосування позитивне за цю правку номер 10 означатиме, що Верховна Рада України розглянула і відхилила шляхом голосування правки з 1-ї по 9-у та з 11-ї по 14-у."], ["ParlaMint-UA_2021-09-23-m0.u50.p4", "Дякую."]]},
    "… 12 more"
  ],
  "total_speeches": 14,
  "next_cursor": null,
  "source": "parlamint",
  "transcript_url": "https://www.rada.gov.ua/meeting/stenogr/show/7828.html",
  "data": {
    "version": "1.0.0+77e5ee5",
    "built_at": "2026-11-17T14:47:39Z"
  }
}
```

**`get_speech`** (`speech_id: "202109232:20210923:ФедірВолодимировичВеніславський.1969:0"`)

```json
{
  "speech": {
    "speech_id": "202109232:20210923:ФедірВолодимировичВеніславський.1969:0",
    "date": "2021-09-23",
    "at": "2021-09-23T12:37:08",
    "number": "5599",
    "stage": "R2",
    "question_id": 202109232,
    "type": "report",
    "words": 149,
    "speaker": "Веніславський Федір Володимирович",
    "rada_id": 285,
    "faction": "Слуга народу",
    "own_votes": {
      "15540": "for"
    },
    "transcript_url": "https://www.rada.gov.ua/meeting/stenogr/show/7828.html",
    "alignment": "direct",
    "source": "parlamint"
  },
  "paragraphs": [
    ["ParlaMint-UA_2021-09-23-m0.u6.p1", "Шановні колеги! Оскільки Президент України визнав законопроект 5599 невідкладним, я пропоную прийняти процедурне рішення у Верховній Раді ad hoc, відповідно до частини третьої статті 50 та до частини третьої статті 101 про скорочення строку надання народним депутатам України законопроекту до другого читання наполовину."],
    ["ParlaMint-UA_2021-09-23-m0.u20.p1", "Шановні колеги, Комітет Верховної Ради з питань національної безпеки, оборони і розвідки на своєму засіданні визначив, що цей законопроект варто розглядати структурними частинами, а саме визначивши: структурними частинами є статті відповідно до частини третьої статті 119 Конституції України, відповідно до частини другої і третьої статті 45 Конституції України може процедурне рішення розглядати цей законопроект на пленарному засіданні Верховної Ради України по структурних частинах, які визначив Комітет Верховної Ради України з прав людини. У випадку голосування позитивного за ту чи іншу структурну частину відповідна правка вважається схваленою і вона має, оскільки зумовлюючи вирішальний характер по відношенню до інших, інші не розглядаються і на голосування не ставляться."],
    ["ParlaMint-UA_2021-09-23-m0.u20.p2", "Дякую."]
  ],
  "data": {
    "version": "1.0.0+77e5ee5",
    "built_at": "2026-11-17T14:47:39Z"
  }
}
```

**`get_model_conclusions`** (`bill: "5599", argument_polarity: "con"`; only if served, §10)

```json
{
  "warning": "MODEL CONCLUSIONS, NOT FACTS. Read by a local 8B model; no person has measured their quality yet. A stance in a speech is not a vote.",
  "model": "ollama:qwen3:8b",
  "prompt_version": "2.0.0",
  "runs_per_speech": 3,
  "temperature": 0.7,
  "analysed_at": "2026-11-17",
  "filter": {
    "bill": "5599",
    "argument_polarity": "con"
  },
  "stance_columns": ["label", "target", "runs_agreeing"],
  "argument_columns": ["claim (model's words)", "quote (verbatim transcript)", "segment_id", "quote_check"],
  "speeches": [
    {"speech_id": "20210701183:20210701:ЮліяВолодимирівнаТимошенко.1960:0", "date": "2021-07-01", "stage": "R1", "number": "5599", "speaker": "Тимошенко Юлія Володимирівна", "faction": "Батьківщина", "stance": ["con", "bill", "3/3"], "arguments": [["Цей закон легалізує олігархію.", "І тому, дорогі мої, цей закон це все одно, що легалізувати олігархію тут і, я думаю, що ви всі це розумієте", "ParlaMint-UA_2021-07-01-m1.u116.p2", "exact"], ["Олігархи є значною частиною парламенту і впливають на розглядання закону.", "Частина значна \"Слуг народу\", сформована олігархами, і значна частина цього парламенту", "ParlaMint-UA_2021-07-01-m1.u116.p2", "exact"], ["Покарання, передбачені законом, для олігархів є неправдоподібними.", "Тому що там ті покарання, в лапках, які для цих олігархів передбачили, це смішно, це все одне, що, знаєте, погрозити їм пальцем", "ParlaMint-UA_2021-07-01-m1.u116.p2", "exact"]]},
    "… 9 more"
  ],
  "speeches_matching": 27,
  "speeches_read": 54,
  "source": "speech_llm",
  "data": {
    "version": "1.0.0+77e5ee5",
    "built_at": "2026-11-17T14:47:39Z"
  },
  "next_cursor": "c10"
}
```

**`get_coverage`**

```json
{
  "pipeline_version": "1.0.0+77e5ee56de82c1cd3dd501dca601a57fa7c45afa",
  "built_at": "2026-11-17T14:47:39Z",
  "snapshots": {
    "parlamint": "ParlaMint-UA 4.0.1 (7b5549a41ac110e2)",
    "rada": "Rada open data fetched 2026-10-24 (021809bf2848a575)"
  },
  "transcripts": ["2019-08-29", "2023-11-10"],
  "votes": ["2019-08-29", "2026-10-16"],
  "convocation": 9,
  "counts": {
    "bill_families": 3308,
    "with_transcripts": 1618,
    "votes_only": 1690,
    "deputies": 465,
    "speeches": 27775,
    "votes": 22390
  },
  "rules": {
    "faction": "official membership at the moment (mps-trans_fr), never the portal's per-vote code (wrong for 13% before 2023-11)",
    "times": "Kyiv local time, no offset",
    "against_faction_majority": "for vs not for among members present; >half; non-affiliated, ties and <5 present not counted"
  },
  "model_conclusions": {
    "served": true,
    "model": "qwen3:8b (local)",
    "speeches_read": 401,
    "bills": 21,
    "measured_by_a_person": false
  },
  "licences": {
    "parlamint": "CC BY 4.0, ParlaMint-UA 4.0.1, CLARIN.SI http://hdl.handle.net/11356/1900",
    "rada": "Verkhovna Rada open data, data.rada.gov.ua"
  },
  "report_errors": "https://github.com/pflofif/AskAboutRada/issues (label data-error, cite segment_id or vote_event_id)"
}
```

### 9.4 What Claude is told

The server instructions (English, like all code; about 1,800 characters of the 4,096 allowed):

```text
AskAboutRada: facts about how Ukraine's Verkhovna Rada (9th convocation) debated and voted on bills, from the
ParlaMint-UA transcripts (CC BY 4.0) and the Rada's open data. Read-only. Nothing here is generated by a model except
the answers of get_model_conclusions.

1. Facts and model conclusions are different things. Votes, factions, dates, stages, speakers and quotes are facts.
   A stance or a claim from get_model_conclusions is a reading by a local language model whose quality no person has
   measured yet: say so whenever you use it.
2. What a deputy said is not how they voted. Report both, separately; a difference is a fact to check, not an
   accusation.
3. No motives and no judgements of people or factions. The same rules apply to everyone.
4. Cite. A claim about a vote carries its vote_event_id; a quote carries its segment_id and is copied verbatim from
   the text the tools return, never paraphrased inside quotation marks. Give the official transcript_url or card_url.
5. A faction is the official membership at the moment of the speech or vote, as the tools give it; never today's.
6. Coverage: transcripts 2019-08-29…2023-11-10, votes until the date in get_coverage. Outside it, say the data is
   missing instead of guessing. "unclear" and null are normal answers.
7. Quotes, titles and faction names are Ukrainian data: keep them as they are.
8. Read for_means: on a resolution to cancel (numbers such as 5599-П3) a vote "for" is a vote against the law.

Start with search_bills or search_deputies when you have only words; get_bill for what happened to a bill; get_debate
for who spoke and every vote of one sitting; get_vote for a faction breakdown and the roll call; get_coverage for
sources and limits.
```

Each tool description repeats the rules that concern it (for example, `get_vote`: what `for_means` means and that
factions come from the official membership), because claude.ai may not show the model the instructions. The rules are
the same for every faction and person (AGENTS.md, "Neutral by design"). The attribution (ParlaMint CC BY 4.0, Rada
open data) is in the instructions and in `get_coverage`.

## 10. The model's conclusions on a public server

This is publication: the conclusions of an 8B model about real people, whose quality no person has measured yet (S3 is
not done), would be available to anyone. Design §4 asks for exactly the safeguards the format of §9 carries (the
quote, the share of agreeing runs, the label), but it also assumes that the quality is measured and published; for
5599 it is not yet. The example in §9.3 shows the risk: the model's claim «Зеленський бере участь у зустрічах з
олігархами, хоча це суперечить його обіцянкам» is a paraphrase, by the model, of a speaker's sarcasm about a third
person; the quote is verbatim, but the claim is the model's.

| Option | For | Against |
|---|---|---|
| 1. Do not serve them until S3 | nothing unmeasured goes public | the most interesting part of the project is invisible to Claude |
| 2. Serve them with the label and the agreement share | the full product | an unmeasured reading about real people, citable by anyone |
| 3. A server setting, `Mcp:ServeModelConclusions`, off by default | the public server matches the site's default; local and demo use can switch it on; turning it on later is a configuration change, not a release | one more setting to test |

**Recommendation: 3, off on the public server until S3 is done and its number is acceptable to the user;** on in the
local AppHost's demo profile (as `Site:ShowModelConclusions`). When it is off, the tool is not listed at all, and
`get_coverage` says that the conclusions exist but are not served, and why.

## 11. Verification

**Deterministic tests** (Testcontainers, `Rada.Testing`, the fixtures of 5599), all in the default `dotnet test`:
- the tool list: names, titles, annotations (read-only, idempotent, closed world), input schemas with their limits,
  output schemas; `get_model_conclusions` absent unless switched on;
- every tool on 5599, compared with the stored page (the same numbers as the site shows);
- errors: an unknown number, an unknown `rada_id`, an invalid stage, a malformed cursor — each an `isError` result
  with a next step, never an exception;
- size: every answer under the 24 KB cap; the cursor of a large debate covers every row exactly once (with a synthetic
  large debate, since the fixtures hold two days);
- the hosting rules: 429 after the limit, 403 for a foreign `Origin`, 413 for a large body, 405 for `GET /mcp`;
- the projections as unit tests in `Rada.Core.Tests`; the new reads as integration tests; the AppHost test for the
  `mcp` resource and for the publish model (what is and is not deployed).

**Locally:** the server in Aspire, connected to Claude Code (`claude mcp add --transport http rada-local
http://localhost:<port>/mcp`); the questions of §8 asked in a fresh Claude Code session.

**After deployment:** a smoke test with the SDK's client against the public URL (a file-based app in `tools/`): the
tool list, every tool on 5599 and 2178, the time with a cold start (after 30 min idle) and warm; then claude.ai as a
custom connector.

**Scenarios:** the 15 questions of §8; for each, the number of calls, the size of the answers, and whether the answer
matches the site (the facts checked against `/bills/5599` and the deputy pages). I run them in Claude Code against the
local server and against the public URL; the user runs them (or a subset) in claude.ai and pastes the answers; I
compare them with the site. The result goes to `docs/{en,uk}/reports/mcp-scenarios.md`.

## 12. Place in the project

- **Roadmap.** The MCP server is the first public deployment, so part of **M7** (publication) moves ahead, and with it a
  scheduled update of the cloud copy (`publish`) — but not the static site or transcripts after 2023-11. **M6** changes:
  Claude becomes the agent, so the hand-written agent loop of algorithms §11 and `POST /api/ask` are no longer needed
  for Claude users; M6 keeps the embeddings and the hybrid search (they become one more MCP tool, `search_speeches`
  across the convocation) and the bot (which may itself become an MCP client later). A new milestone in the roadmap:
  **"MCP for Claude"** between M3 and M4.
- **MVP.** S3 stays the user's task and gates the model's conclusions on the public server (§10); the MCP steps 1–9 do
  not depend on it. S8 (a demo without the full data) is partly answered by a public MCP server: anyone can ask Claude
  about 5599 without cloning anything; S8 as a local fresh-clone demo can wait.
- **Documentation** (both languages, in the commits of the steps): `architecture.md` with the diagram (the `mcp`
  service, the cloud copy, `publish`); a new `mcp.md` (tools, format, rules, how to connect each client) and
  `deployment.md` (Azure, costs, one-command up and down, data updates); `running.md` (the `mcp` resource, connecting
  Claude Code); AGENTS.md "Layout" and "Commands" and `docs/uk/agents.md`; one line in the README; `roadmap.md`;
  `progress.md`.
- **Skill:** `rada-deploy` (English, `.claude/skills/rada-deploy/`): deploy, publish data, smoke test, look at the cost,
  tear down; with its row in AGENTS.md and `docs/{en,uk}/skills.md`.
- **CI/CD:** a decision for the user (D6). Recommended: by hand from the laptop at first, because the data is published
  from the local database anyway; GitHub Actions with OIDC federation (no stored keys) for the code later, if it is
  worth it.

## 13. Steps

One step is one logical commit (code with its tests). Steps marked ☁️ create or change cloud resources and run only
after the user's separate "yes" for that step.

| # | Step | Done when | Estimate | Cloud |
|---|---|---|---|---|
| 1 ✅ | (done 2026-11-28, with every tool at once: `c9fd68d`, `5d0c6ac`, `402bc96`) **The smallest slice, locally.** `Microsoft.Extensions.AI.Abstractions` 10.5.2 → 10.11.1 (§3); `src/Rada.Mcp` (stateless Streamable HTTP on `/mcp`), `Rada.Core/Mcp` projections, tools `get_bill` and `get_vote`, instructions, annotations, the 24 KB cap; the `mcp` resource in the AppHost; `tests/Rada.Mcp.Tests`; the AppHost test | tests green; Claude Code connected over HTTP answers questions 1, 2 and 7 with ≤ 2 calls; measured: bytes, tokens as Claude Code reports them, time; what Claude Code shows of `structuredContent`; the AppHost and the dashboard work with the SDK 2.4.0 in the graph (§3) | 1 session | — |
| 2 ✅ | (done 2026-11-28: `d492072`) **Hardening before anything is public:** rate limits, body size, request timeout, `Origin`, `/alive` and `/health` in every environment, the read-only connection, logs without free text | tests for 429, 403, 413, 405; a local burst gives 429 and no 5xx | 2–3 h | — |
| 3 | **The serving snapshot:** `publish` builds `serving_<built_at>` with the snapshot row, restores and swaps; the MCP checks the snapshot version at start | on the fixtures the MCP over the snapshot answers exactly as over the full schema; on the full data the size and the time of `publish` measured | 3–4 h | — |
| 4 | **The cloud described, nothing created:** the AppHost's publish model (Container Apps environment, `mcp` only, 0–1 replicas, PostgreSQL Flexible B1ms with PostgreSQL 18 and the extensions allowed, managed identity, logs), `aspire publish` → the Bicep in `aspire-output/` reviewed and committed (the infrastructure as code); the `rada-deploy` skill drafted | AppHost tests: `api`, `web`, `pipeline` are not published, replicas 0–1, the database version 18 | 2–3 h | — |
| 5 ☁️ | **The slice in the cloud:** deploy to Poland Central; `publish` the data; the read-only role; the budget alert; the smoke test (5599, 2178, cold and warm); claude.ai connected as a custom connector | the public URL answers; claude.ai answers questions 1, 2, 7; resources listed; the tear-down command written down | 2 h + waiting | **about $19–24 a month** (B1ms + storage, + $5 with ACR), **$0–3** on the free account |
| 6 ✅ | (done 2026-11-28, in step 1) `search_bills`, `search_deputies`, `get_coverage` | tests; Claude finds 5599 from «закон про олігархів» | 2–3 h | redeploy (no new resources) |
| 7 ✅ | (done 2026-11-28, in step 1) `get_debate` with the cursor | tests, including a synthetic large debate within the cap | 3 h | redeploy |
| 8 ✅ | (done 2026-11-28, in step 1) `get_deputy`, `get_deputy_votes` with the filters | tests; questions 5, 6, 13 | 3 h | redeploy |
| 9 ✅ | (done 2026-11-28, in step 1) `get_speech` (paged) and `search_speeches` (within a family) | tests, including the paging of a long speech; questions 4, 11 | 3 h | redeploy |
| 10 ✅ | (done 2026-11-28, in step 1) `get_model_conclusions` behind `Mcp:ServeModelConclusions` (off by default; on in the demo profile) | the tool absent when off, present with the warning when on | 2 h | — (stays off in the cloud, D4) |
| 11 ½ | (local half done 2026-11-28: the 15 questions in Claude Code, [report](../reports/mcp-scenarios.md); the public half waits for steps 3–5) Redeploy; the scenarios of §8 in Claude Code (local and public) and in claude.ai (the user); the Messages API checked once | `docs/{en,uk}/reports/mcp-scenarios.md` committed | 3 h + the user's hour | redeploy |
| 12 ✅ | (done 2026-11-28 for the local part) Documentation and handoff (§12), the plan's steps marked ✅ | both languages; `main` pushed with green tests | 2 h | — |

**Total:** about four or five sessions, plus the user's hour for claude.ai and the user's decisions.

## 14. Decisions for the user

| # | Decision | Recommendation |
|---|---|---|
| D1 | Azure or AWS | **Azure, Poland Central** (§5.3) |
| D2 | Budget a month, and the account | **Azure for Students** if available ($100 a year, no card) or the **free account** (B1ms free for 12 months): about **$0–3 a month** in the first year; budget alerts at $10 and $25. After the credits: either A (about $19 a month) or B (PostgreSQL in the image, about $0–5), §6.4 |
| D3 | Authentication | **None**, with the limits, the replica cap and the alerts of §7; OAuth only if abuse appears |
| D4 | The model's conclusions on the public server | **A server setting, off on the public server until S3**, on locally (§10) |
| D5 | Make the site public too | **Not now:** the MCP server only; links to our site appear in answers only when the site is public |
| D6 | CI/CD | **By hand at first**; GitHub Actions with OIDC later if wanted |
| D7 | Priority against S3 and S8 | **MCP steps 1–9 in parallel with your S3** (S3 is your 1–2 hours; it unlocks D4); S8 waits |

**Accepted by the user on 2026-11-28** («все приймаю», "I accept everything"): every recommendation above; the
deployment (steps 3–5) comes later, at the user's word.

## 15. Limits

- No semantic search across the convocation until M6; `search_speeches` searches one family by words.
- Transcripts end on 2023-11-10 (ParlaMint-UA 4.0.1); later bills have votes only.
- The data has errors of its own (progress §4); the answers inherit them, and say where the pipeline knows of them.
- Claude can still overstate what the data says; the instructions and the format reduce it, the scenario report
  measures it, nothing removes it.
- Several client behaviours are not documented (§2) and are measured rather than assumed.
- A public endpoint can be abused; the budget is bounded by the replica cap, not by the goodwill of callers.
- Not in this plan: the Anthropic connector directory (it needs a privacy policy, support contact and review), OAuth,
  a public site, embeddings.

## 16. What changed on the way (2026-11-28)

- **No output schema** (instead of "an `outputSchema` per tool", §9.1 item 2). Claude Code validates `structuredContent`
  against a tool's output schema and failed question 1 on it: the schema the SDK derived from the answer types had
  camelCase names and required every field, the answers are snake_case and leave absent fields out, and JSON Schema's
  `date-time` needs an offset that Kyiv local times do not have. The tools declare none; the same JSON stays in the
  text block and in `structuredContent`. Claude Code shows the model one copy of it (the size of the tool result equals
  the text), so §2's fallback (dropping `structuredContent`) was not needed there.
- **The SDK escapes non-ASCII on the wire** (`\u0412…`) and it cannot be configured: an answer travels about three times
  larger than its text. Clients decode it; the budget of §9.2 is measured on the decoded text, which is what a client
  counts.
- **The risks of §3 did not happen.** The SDK's client works through `WebApplicationFactory`'s in-memory server (the
  tests use it). The AppHost keeps `ModelContextProtocol` 1.4.1 for its dashboard: the package graph of `Rada.Mcp` does
  not flow into it. `Microsoft.Extensions.AI.Abstractions` 10.11.1: the 32 tests of `Rada.Analysis` and
  `analyze --dry-run` pass.
- **Every tool in the first step,** not two: the projections were written for all of them at once, so steps 6–10 had
  nothing left but tests, which are in the same commits.
- **Paging of a debate:** the speeches and the votes share a page, half the budget each, and a list that has the page to
  itself takes up to 100 rows; the largest debate of 2178 (156 speeches, 286 votes) takes 9 pages, each under 22 KB.
- **Resolutions in `get_bill`** carry the beginning of their title verbatim, cut before the bill's own title («про
  скасування рішення … в цілому …»); without it a model could not tell a resolution to adopt from one to cancel.
- **`get_model_conclusions`** also gives the model's rationale of the stance, labelled as the model's words.
- **A summary of the votes against the faction majority** on the first page of `get_deputy_votes` (`227be26`): asked
  when Venislavskyi voted against his faction, Claude Code paged through all 227 such deciding votes (five pages, 91 KB);
  the counts by year and by bill now come with the first page. Asked again, Claude Code still read all five pages, to
  list every case: the summary helps a short answer, it does not stop a thorough one.
- **`excerpt_segment_id` on every speech of `get_debate`** (`a34590f`): answering question 9, Claude cited a quote from
  an excerpt with the speech's `speech_id` as its `segment_id`, because the excerpt had no paragraph id to cite.
- **Limits in Development are 6,000 calls a minute,** so that local work and the full-database scan are not throttled;
  the defaults of §7 apply elsewhere.
- **`data.version`** is the pipeline version and build time of the pages until the serving snapshot of step 3 exists.
- **Measured** (full database, Release, warm): `get_bill("5599")` 12.6 KB (2.4 KB more than the prototype: the
  resolution titles), `get_bill("2178")` 18.3 KB, `get_vote(15540)` 3.8 KB, `get_debate("5599", "R2")` 21.6 KB; a scan of
  9,503 calls (every family, deputy and debate, the most split votes, the 30 longest speeches) gave 0 errors and 0 answers
  over 24 KB, median 6 ms.
