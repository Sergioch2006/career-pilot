# CareerPilot

**CareerPilot** is a local-first, privacy-focused career platform that helps a
single user manage a professional profile, evaluate job postings against it,
generate tailored ATS résumés, and prepare for interviews — with AI routing,
evaluation, and cost control treated as first-class engineering concerns.

Built with **.NET 10 (ASP.NET Core)**, **React + TypeScript**, **SQLite**, and
**Microsoft.Extensions.AI**, it demonstrates production-style AI engineering
patterns in a personal-scale system: provider-neutral contracts, per-task
model routing, deterministic guards around LLM output, automated evaluation
gates, token/cost observability, and a fully mocked, deterministic E2E suite.

> **Local-first by design.** Your profile, vacancies, résumés, and preparation
> data live in a local SQLite database. The backend binds to loopback only.
> The only data that leaves the machine is what you explicitly send to the AI
> providers you configure.

<!-- Screenshots: add docs/screenshots/*.png and uncomment.
![Vacancy pipeline](docs/screenshots/pipeline.png)
![ATS coverage report](docs/screenshots/ats-coverage.png)
![Study plan and interview preparation](docs/screenshots/preparation.png)
-->

## Why this project exists

Job searching generates a lot of unstructured work: reading postings, judging
fit, tailoring a résumé per vacancy, tracking applications, and closing skill
gaps. CareerPilot turns that into a pipeline with explicit rules:

- The profile is a **master inventory** — a deliberately comprehensive record
  of everything true about a career. It is never shrunk to fit one vacancy.
- The résumé sent per application is an **ATS cut** tailored to that vacancy,
  generated from the inventory.
- **Factual accuracy is a hard rule.** Generated résumés must never invent or
  exaggerate experience, and must not understate it either. Skills without
  evidence in the inventory are removed deterministically; unconfirmed gaps
  are labeled as unconfirmed, never as established weaknesses.
- **Economize AI queries, not résumé content.** ATS output targets two full
  pages with all professional experiences and the vacancy's exact terminology
  wherever the inventory supports it.

## Features

- **Master-inventory profile** — import a résumé (PDF, DOCX, or plain text)
  with structured extraction. Exactly one profile is active at a time, and
  every flow names which profile it used.
- **Job-fit analysis** — each vacancy is scored against the active profile
  (match score, strengths, gaps with severity, study suggestions), optionally
  enriched with market research via MCP search tools.
- **Application pipeline** — vacancies move through explicit funnel states
  (evaluating, ready to apply, applied, in process, rejected, discarded) with
  transition history, so decisions are auditable and closed roles never
  resurface as pending.
- **Rich ATS résumé generator** — single-column PDF/DOCX targeting two full
  pages, 24–32 skills, all experiences in reverse-chronological order, and the
  vacancy's exact terminology when evidenced. The résumé title is always the
  candidate's professional title, never the vacancy title or company.
  - **Résumé language is decided deterministically, not by the model**: a
    vacancy written in English, or one requiring fluent or advanced
    English (even when the posting itself is in Portuguese), produces an
    English résumé; otherwise it stays in Portuguese. The claimed level
    follows the required/evidenced level: an advanced-only requirement
    claims "Advanced English", never fluency. Technical terms keep the
    vacancy's exact spelling, while natural-language phrases follow the
    résumé language ("Inglês fluente" ↔ "Fluent English", "Inglês
    avançado" ↔ "Advanced English") in generation, keyword injection,
    and the coverage report.
  - **Deterministic guards** inject evidenced keywords the model omitted
    (with the vacancy's exact spelling) and strip invented skills, correcting
    near-miss variants to the evidenced one.
  - **Coverage report** separates terms that are simply absent from terms
    that are *absent from the cut but present in the inventory* — an omission
    the user can fix — and flags both.
  - **Cache fingerprinting** so format/model changes regenerate stale résumés
    on next open instead of silently serving old output.
- **Interview preparation module (isolated)** — practice questions (including
  mock sessions generated from a vacancy's gaps), answer editor, rubric
  evaluation, and immutable attempt history. Preparation never alters the
  profile or résumé automatically: a fact enters the profile only through
  explicit, reviewed promotion.
- **Study plan** — gap topics with study links, manual status
  (not started / studying / attested), and progress derived from linked
  preparation questions. Seeded idempotently by slug; re-seeding preserves
  the user's status. Studying is framed as studying until it is attested —
  only then can it be promoted to the profile.
- **Cascade re-analysis** — updating the profile asynchronously re-evaluates
  tracked vacancies so scores reflect newly closed gaps.
- **Inbox/outbox integration** — external automation can deliver shortlisted
  vacancies (full description + origin metadata) via API or a watched folder,
  idempotently by external ID, and read back match, gaps, and the generated
  ATS PDF. Malformed items are quarantined per item without failing the batch.
- **ATS Checker** — deterministic, AI-free audit of an existing résumé PDF
  (extractable text, contact info, sections, layout heuristics labeled as
  heuristics, clichés, personal-data categories, and optional keyword
  comparison against a tracked vacancy). The uploaded PDF is audited in
  memory and never persisted.
- **Cover letter per vacancy** — generated in the vacancy's language from
  profile evidence only, with deterministic guards (unevidenced skills
  removed and reported, honest English level), persisted next to the
  analysis for reuse, editable with copy/download. Nothing is sent
  automatically.
- **Bilingual UI** — PT-BR / EN-US switching (`react-i18next`), with the active
  language propagated to backend AI prompts.

## AI engineering highlights

### Per-task model routing, chosen by evals

Models are routed per task through `Microsoft.Extensions.AI` (`IChatClient`),
not hardcoded per feature. Current routing:

| Task | Primary | Fallback |
|---|---|---|
| Job-fit analysis | DeepSeek `deepseek-flash` | paid fallback chain |
| ATS résumé generation | Qwen `qwen4-35b-a3b`, reasoning disabled | Gemini Helium (`minimal` thinking) → `qwen-plus` → DeepSeek |
| Market research | `qwen-plus` | paid fallback chain |
| Interview guide | Google `gemini-3.8-flash` | paid fallback chain |
| Prep evaluation / profile interviewer | Local model via Magnitude | retries/backoff, then paid fallback |

No model is adopted on price lists or benchmarks alone. A change requires a
comparative eval on identical real inputs — deterministic keyword coverage,
inventory fidelity (invented skills must not appear; evidenced terms must),
completeness, cost per output, and latency — before routing changes.

One example from the ATS evals: the previous primary model was the only one
that invented skills and produced the leanest cut. Switching to a newer model
with reasoning disabled cut cost per résumé by roughly 75%, reduced latency,
and produced zero inventions across the eval set. A different vendor's model
was then evaluated and adopted as first fallback specifically to break the
single-vendor failure mode (primary and fallback on the same provider), even
at a higher per-call price — fallbacks run rarely, so diversity is worth more
than unit cost.

### Local decision provider (Kev)

Not every AI call needs text generation. A local decision provider
(`IDecisionProvider`) returns typed decisions (yes/no, choice, score) with
calibrated probabilities and generates no text. It is currently wired as an
**advisory** evidence pre-check in ATS coverage: it never blocks a download,
never rejects a vacancy, and never replaces deterministic coverage. An
eligibility policy (decide only outside a probability band, otherwise fall
back to the primary judgment; a deterministic guard so technical-mentoring
mentions are never read as people leadership) is implemented and tested but
deliberately not yet wired into a live flow.

### Sequential GPU orchestration

Two local models (the decision provider and the local LLM) cannot be resident
in VRAM at the same time. A GPU orchestrator serializes access with a
semaphore and use counting: lazy-start on first use, idle-stop to free VRAM,
it only stops processes it started itself, never kills manually started
processes, and conflicts degrade to fallback with a recorded reason instead of
contending for the GPU.

### Resilience and observability

- Polly-based resilience (retries, circuit breaker, multi-provider fallback)
  around AI calls.
- Every AI call records operation, provider, model, latency, token usage,
  estimated cost, and fallback usage (`AiExecutionLogs`), plus OpenTelemetry
  instrumentation. Cost rates are maintained next to the routing config.
- Generated results are reused instead of re-paid when inputs have not
  changed.

## Architecture

```mermaid
flowchart LR
    UI["React + TypeScript<br/>(Vite, loopback)"] --> API["ASP.NET Core API<br/>.NET 10, loopback"]
    API --> DB[("SQLite<br/>local database")]
    API --> ROUTER["Per-task AI routing<br/>Microsoft.Extensions.AI"]
    ROUTER --> PAID["Paid providers<br/>DeepSeek · Qwen · Google"]
    ROUTER --> LOCAL["Local models<br/>Magnitude · Kev"]
    LOCAL --> GPU["GPU orchestrator<br/>(sequential VRAM)"]
    API --> MCP["MCP search tools<br/>(fetch/browser not offered)"]
    API --> GUARD["Deterministic guards<br/>keyword injection ·<br/>invented-skill removal ·<br/>coverage report"]
    EXT["External automation"] -->|"inbox / import API"| API
    API -->|"outbox results + ATS PDF"| EXT
```

- **Backend:** ASP.NET Core Web API (.NET 10), EF Core with migrations,
  SQLite. No embeddings/vector store in the current code — retrieval is
  deterministic where correctness matters.
- **Frontend:** React, TypeScript, Vite, Tailwind CSS, `react-i18next`.
- **Documents:** PdfPig and DocumentFormat.OpenXml for extraction;
  Playwright/Chromium for HTML-to-PDF rendering.
- **MCP:** native C# MCP client for search/research tools. External MCP
  fetch/browser-navigation tools are deliberately **not** offered to the
  model (see Security).

## Security posture

- **Loopback only.** The backend binds `http://127.0.0.1:5050` in code and
  the Vite servers bind `127.0.0.1`. There is no authentication yet — do not
  expose either port beyond the local machine without adding auth first.
- **Anti-SSRF research.** Job descriptions are untrusted input that can steer
  LLM tool calls, so page fetching always goes through a local guard
  (`PublicUrlGuard`): public http/https only; loopback, private, link-local,
  and reserved addresses are refused, including after DNS resolution and
  redirects.
- **Sandboxed preview.** The résumé preview iframe renders with an empty
  `sandbox` attribute, so generated HTML cannot run scripts or reach the app
  origin.
- **Secrets stay local.** Provider keys live in git-ignored local config
  (`appsettings.Development.json`, `mcp-servers.json`). Never commit real keys.
- **Pinned MCP servers.** MCP server versions are pinned in configuration,
  never `@latest`: an MCP server is code the model can invoke, so upgrades are
  deliberate and re-tested.

## Testing

Deterministic suites first; real-model quality is evaluated separately and
never gates the build.

- **Backend (xUnit):** contract, model, security-guard, import/outbox, routing
  and fallback tests with stubbed LLM responses. These validate pipeline
  behavior and structured outputs, not model quality.
- **Frontend (Vitest):** component tests, including the study-plan card and
  preparation flows.
- **E2E (Playwright):** API fully mocked by route interception — deterministic,
  zero cost, no real data read or changed, dedicated port, semantic locators
  (role/label/text), web-first assertions, no fixed sleeps, retries off so
  flakiness surfaces. A real-AI smoke test exists but is opt-in and skipped by
  default.

```bash
dotnet test tests/CareerPilot.Evals

cd src/frontend
npm test
npm run test:e2e        # deterministic E2E suite
npm run test:e2e:ui     # interactive mode
```

## Getting started

### Prerequisites

- [Git](https://git-scm.com/)
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Node.js](https://nodejs.org/) v20+ LTS (frontend and MCP servers via `npx`)

### 1. Clone

```bash
git clone https://github.com/Sergioch2006/career-pilot.git
cd career-pilot
```

### 2. Configure AI providers

Create `src/backend/appsettings.Development.json` (git-ignored) with
per-provider entries and per-task routing under the `AI` section (`Providers`
dictionary + `TaskRouting`). Provider types: `Google`, `OpenAI`,
`OpenAICompatible` (DeepSeek/Qwen/DashScope/local endpoints), and `Ollama`
(legacy). Each provider entry supports `Model`, `Endpoint`, `ApiKey`, cost
rates (`InputCostPerMillion` / `OutputCostPerMillion`), `EnableThinking`
(Qwen/DashScope), and `ThinkingLevel` (Google/Gemini).

```jsonc
{
  "AI": {
    "Providers": {
      "Example": {
        "Type": "OpenAICompatible",
        "Model": "your-model-id",
        "Endpoint": "https://provider.example/v1",
        "ApiKey": "YOUR_KEY_HERE",
        "InputCostPerMillion": 0.0,
        "OutputCostPerMillion": 0.0
      }
    },
    "TaskRouting": {
      "JobFitAndCascade": "Example",
      "AtsResumeGenerator": "Example",
      "AtsFallbackChain": ["Example"],
      "FallbackChain": ["Example"]
    }
  }
}
```

### 3. Configure MCP search (optional)

Create `src/backend/mcp-servers.json` (git-ignored) to enable market search.
Only search tools are offered to the model; fetch/browser tools are filtered
out.

```json
{
  "mcpServers": {
    "brave-search": {
      "command": "npx",
      "args": ["-y", "@modelcontextprotocol/server-brave-search@0.6.2"],
      "env": { "BRAVE_API_KEY": "YOUR_BRAVE_API_KEY_HERE" }
    }
  }
}
```

### 4. Run the backend

The backend must run with the Development environment, otherwise it falls
back to legacy local defaults:

```powershell
cd src/backend
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet restore
dotnet run
```

This creates the local SQLite database, applies migrations, and listens on
`http://127.0.0.1:5050`.

### 5. Run the frontend

```bash
cd src/frontend
npm install
npm run dev
```

The UI is served at `http://127.0.0.1:5173`.

## Repository layout

```
src/backend/     ASP.NET Core API: controllers, services, EF Core data,
                 AI routing, deterministic guards, GPU orchestrator
src/frontend/    React + TypeScript UI, Vitest tests, Playwright E2E (e2e/)
tests/           xUnit evaluation gates and deterministic backend tests
docs/            GPU orchestrator notes, integration example, eval tooling
inbox/ outbox/   Local integration folders (git-ignored, personal data)
```

## Limitations

- Single-user, local-only, no authentication. This is a personal platform,
  not a hosted product.
- AI quality depends on the providers and models you configure; routing
  defaults reflect one user's evals and budget.
- Local-model features assume a GPU that can host them sequentially; without
  one, those tasks fall back to paid providers.
- Eligibility/relevance decisions from the local decision provider are
  implemented and tested but not yet wired into a live flow, by design.

## Roadmap

- Wire the decision provider's eligibility policy into vacancy triage behind
  its probability band and deterministic guards.
- Retrieval over the growing preparation/learnings corpus for smarter ATS
  selection — with deterministic coverage remaining the guarantee, never the
  retrieval layer.
- Screenshots and a short demo walkthrough in this README.

## License

This project is licensed under the MIT License — see [LICENSE](./LICENSE) for details.

---

Built by [Sergio Chaves](https://github.com/Sergioch2006) — senior full-stack
software engineer (.NET/C#, React/Angular, Azure) working on AI-assisted
software engineering.
