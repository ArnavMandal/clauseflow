# ClauseFlow

An agreement review API built with ASP.NET Core. You submit an agreement and ClauseFlow pulls out
renewal terms, payment obligations, termination conditions, deadlines and liability clauses. For
each one it produces a recommendation with a risk level, the reasoning behind it, and the exact
sentence it came from. A person then approves or rejects every recommendation; nothing is final
until a person has reviewed it.

**Stack:** C# / .NET 10 · ASP.NET Core minimal APIs · EF Core + PostgreSQL · Claude (Anthropic SDK,
structured outputs) · Azure App Service + Application Insights (OpenTelemetry) · xUnit v3 + Testcontainers · GitHub Actions

```mermaid
flowchart LR
    C[Client / Swagger UI] -->|POST /agreements| API[ASP.NET Core API]
    API -->|POST /agreements/id/analyze| AN{IAgreementAnalyzer}
    AN -->|default| R[Rule-based analyzer]
    AN -->|Analysis:Provider=claude| L[Claude: structured JSON]
    L --> V[Excerpt verifier]
    R --> DB[(PostgreSQL)]
    V --> DB
    C -->|PATCH /insights/id/review| API
    API --> DB
    API -. traces, logs, metrics .-> AI[Azure Application Insights]
```

## Example

Analyzing [`samples/service-agreement.txt`](samples/service-agreement.txt) (rule-based analyzer, output trimmed):

```json
{
  "title": "Service Agreement",
  "status": "analyzed",
  "reviewRequired": true,
  "insights": [
    {
      "category": "autoRenewal",
      "risk": "medium",
      "title": "Automatic renewal",
      "summary": "Agreement renews automatically unless cancelled at least 30 days before expiration.",
      "excerpt": "This Agreement renews annually for successive one-year terms unless either party provides written notice of cancellation at least 30 days before expiration of the then-current term.",
      "reasoning": "Automatic renewal commits the organization to another term by default; the 30-day notice window must be tracked to avoid an unintended renewal.",
      "suggestedAction": "Schedule a renewal review before the cancellation deadline.",
      "reviewStatus": "pending"
    },
    {
      "category": "payment",
      "risk": "low",
      "title": "Payment obligations",
      "summary": "Payment is due within 30 days of invoice receipt.",
      "reviewStatus": "pending"
    }
  ]
}
```

`reviewRequired` stays `true` until a person has approved or rejected every medium- and high-risk insight.

## API

| Method | Endpoint | Purpose |
|---|---|---|
| `POST` | `/agreements` | Submit agreement text as JSON: `{ "title", "content" }` |
| `POST` | `/agreements/upload` | Submit a `.txt` / `.md` file (multipart, max 1 MB) |
| `GET` | `/agreements/{id}` | Agreement metadata and status |
| `POST` | `/agreements/{id}/analyze` | Extract clauses and generate recommendations |
| `GET` | `/agreements/{id}/insights` | Recommendations and their review status |
| `PATCH` | `/insights/{id}/review` | Approve or reject: `{ "decision": "approved" \| "rejected", "reviewer", "note" }` |
| `GET` | `/health` | Liveness, including a PostgreSQL check |

Interactive docs are at `/swagger` and the OpenAPI document is at `/openapi/v1.json`. Errors come
back as RFC 7807 `application/problem+json`: 400 for validation errors, 404 when something doesn't
exist, 409 for conflicts, and 502 when the analyzer fails.

## Design decisions

- **Two analyzers behind one interface.** `RuleBasedAnalyzer` is deterministic and needs no API
  key, so local runs, demos and tests work offline. `ClaudeAnalyzer` handles clauses that keyword
  matching misses. You choose one with `Analysis:Provider`; startup fails fast on an unknown value.
- **Explainability is enforced.** Claude returns schema-constrained JSON (structured outputs), and
  every insight must include a verbatim excerpt. `ClaudeResponseParser` checks each excerpt against
  the agreement, ignoring whitespace, case and curly-quote differences, and **drops insights whose
  quote isn't in the text**. The drops are logged and counted in the
  `clauseflow.excerpts.rejected` metric. A reviewer never sees a justification that can't be traced
  back to the document.
- **Human review can't be overwritten.** Re-analysis replaces *pending* insights but returns 409
  once any insight has been reviewed. A second review of the same insight also returns 409. Both
  tables use PostgreSQL's `xmin` as an optimistic-concurrency token, so if two reviewers act at the
  same moment, one wins and the other gets a 409 instead of a lost update.
- **Prompt-injection hygiene.** Agreement text goes into a delimited user message, and the system
  prompt tells the model to treat it as data. Because insights are excerpt-verified and stored for
  human review, a manipulated output can't cause any action by itself.
- **Refusals and truncation are explicit.** The Claude call enables server-side fallback. A refusal
  or a `max_tokens` stop becomes a 502 with a clear message, never a partial result.

### Deliberately not built (yet)

- **Azure Functions + Queue Storage for async analysis.** Analyzing one agreement is a single
  request that finishes in seconds. A queue would add a second deployable, a polling or webhook API
  and retry semantics, and nothing needs them yet. Revisit for bulk imports or very long documents.
- **PDF/DOCX parsing.** Input is plain text, which keeps excerpt verification exact.
- **Authentication.** `reviewer` is a free-text field. In production it would come from the
  authenticated identity (for example Entra ID).

## Running locally

Requirements: .NET 10 SDK, plus Docker (for PostgreSQL and the integration tests). The repo also
includes a devcontainer, so a GitHub Codespace works out of the box.

```bash
docker compose up -d                 # PostgreSQL on localhost:5432
dotnet run --project src/ClauseFlow.Api
# open http://localhost:5080/swagger

curl -F file=@samples/service-agreement.txt http://localhost:5080/agreements/upload
curl -X POST http://localhost:5080/agreements/<id>/analyze
```

The database schema is applied by EF Core migrations at startup (`Database:MigrateOnStartup`, on by default).

### Using Claude

```bash
export ANTHROPIC_API_KEY=...         # from the Claude Console
export Analysis__Provider=claude
dotnet run --project src/ClauseFlow.Api
```

| Setting | Default | |
|---|---|---|
| `Analysis:Provider` | `rules` | `rules` or `claude` |
| `Analysis:Claude:Model` | `claude-opus-5-5` | |
| `Analysis:Claude:Effort` | `high` | `low` … `max`; trades depth for latency and cost |
| `Analysis:Claude:MaxTokens` | `16000` | |
| `Analysis:Claude:ApiKey` | (empty) | Falls back to the `ANTHROPIC_API_KEY` environment variable |

## Tests

```bash
dotnet test
```

- **Unit:** rule classification and day-count parsing, plus Claude output parsing (excerpt
  verification, malformed JSON, unknown enum values).
- **Integration:** the real API through `WebApplicationFactory` against PostgreSQL 17 started by
  Testcontainers. Covers the submit → analyze → review flow, uploads, validation errors, 409
  conflicts and the 502 path when the analyzer fails.

CI (`.github/workflows/ci.yml`) runs the full suite on every push and pull request.

## Observability

When `APPLICATIONINSIGHTS_CONNECTION_STRING` is set, the Azure Monitor OpenTelemetry distro exports
requests (with latency), dependencies (PostgreSQL, Anthropic HTTP calls), logs and exceptions.
Custom metrics from the `ClauseFlow` meter:

| Metric | Tags |
|---|---|
| `clauseflow.analysis.duration` (ms histogram) | `analyzer`, `outcome` |
| `clauseflow.insights.generated` | `category`, `risk` |
| `clauseflow.reviews` | `decision` |
| `clauseflow.excerpts.rejected` | |

## Deploying to Azure

See [docs/azure-deploy.md](docs/azure-deploy.md): App Service (Linux, .NET 10), Azure Database for
PostgreSQL Flexible Server, and Application Insights, all set up with the `az` CLI.
