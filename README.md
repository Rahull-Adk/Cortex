<div align="center">

# Cortex Back-End Api

**An AI shopping assistant for any website, powered by the business's own data.**

B2B RAG as a Service &nbsp;·&nbsp; Senior Project 1

![.NET](https://img.shields.io/badge/.NET_10-512BD4?logo=dotnet&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-4169E1?logo=postgresql&logoColor=white)
![Next.js](https://img.shields.io/badge/Next.js-000000?logo=nextdotjs&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-2496ED?logo=docker&logoColor=white)

[About](#about) · [Features](#features) · [Status](#status) · [Tech stack](#tech-stack) · [Getting started](#getting-started)

</div>

---

## About

Cortex puts an AI assistant on a business's existing website. The business uploads what it knows (product catalog, FAQs, policies), and the assistant answers customers from that material.

Customers don't have to search by keyword or dig through an FAQ page. They describe what they want in plain language, and the assistant finds products, compares options and can act for them, like adding an item to the cart.

> This repo is the **backend API** only. The Next.js frontend is in a separate repository, and [FRONTEND_INTEGRATION.md](FRONTEND_INTEGRATION.md) explains how the two connect.

### How it works

For a business, setup is four steps:

1. Subscribe and create an organization
2. Invite the team and upload documents
3. Customize how the assistant looks and talks
4. Paste a JavaScript snippet into the website

Behind the scenes (planned design):

```mermaid
flowchart LR
    A[Business uploads<br/>documents] --> B[Contextual<br/>chunking]
    B --> C[(PostgreSQL<br/>+ pgvector)]
    D[Customer asks<br/>in the widget] --> E[Retrieve<br/>relevant chunks]
    C --> E
    E --> F[LLM writes<br/>the answer]
```

## Features

| Feature | What it does |
| --- | --- |
| **Product discovery** | Customers describe what they want in their own words and get matching products back. |
| **RAG** | The assistant answers from the documents each business uploaded. |
| **Contextual chunking** | Before a chunk is embedded, an LLM adds a short note on where it sits in the full document. This is Anthropic's Contextual Retrieval technique, and it makes retrieval more accurate. |
| **Embeddable widget** | One JavaScript snippet adds the assistant to an existing site. |
| **Knowledge management** | Businesses upload and manage catalogs, FAQs, policies and other documents. |
| **Shopping in the chat** | Customers compare products and use store functions like the cart inside the conversation. |
| **Organizations and roles** | Each business gets a workspace with team invitations and role-based access control. |
| **Subscriptions** | Plans and billing are handled per organization. |
| **Customization** | The business controls the assistant's appearance, tone and behavior. |

## Status

The backend supports accounts, organizations, billing, document uploads, ingestion queues, product catalogs and widget configuration. The API serves an embeddable chat widget and forwards paid visitor questions to the separate Python retrieval service.

| Feature | Status |
| --- | :---: |
| Registration, email verification, login, Google sign-in | ✅ Done |
| JWT access tokens with rotating refresh tokens | ✅ Done |
| Organizations, members and role-based permissions | ✅ Done |
| Document upload and ingestion queue integration | ✅ Backend implemented; Python worker runs separately |
| Contextual chunking and embeddings | Separate Python ingestion worker |
| Widget entity, management API, and public configuration | ✅ Done |
| Backend-hosted JavaScript loader and chat UI | Implemented |
| Visitor sessions and document answers | Implemented through the Python retrieval service |
| Widget appearance and allowed website origins | ✅ Done |
| Assistant tone and behavior customization | 🚧 Planned |
| [Product API and JSON feed integration](CATALOG_INTEGRATION.md) | Sync, local search and live price and inventory checks |
| [Product recommendations](CATALOG_INTEGRATION.md#product-recommendations) | Background indexing, widget chat and an authenticated preview |
| [Website recommendations](CATALOG_INTEGRATION.md#website-recommendations) | URL ingestion, job management, refresh and widget recommendations |
| Cart and checkout | 🚧 Planned |
| Per-organization subscriptions and Stripe billing | ✅ Backend implemented |

## Product catalogs

Owners and Admins can connect one merchant API or JSON feed per organization. All members can search the synchronized catalog. Owners and Admins can also verify current prices and stock with the merchant. See the [catalog guide](CATALOG_INTEGRATION.md) for the local HTTPS simulator, Scalar walkthrough, field mappings and deployment settings for encrypted credentials.

## Widget backend

Each organization can configure one website widget. Owners and Admins can create and update it, enable or disable it, and rotate its public ID. Settings include the display name, greeting, primary color, launcher position, and allowed website origins.

| Method | Endpoint | Purpose |
| --- | --- | --- |
| POST | /api/organizations/{organizationId}/widget | Create the organization's widget |
| GET | /api/organizations/{organizationId}/widget | Read its management settings |
| PUT | /api/organizations/{organizationId}/widget | Update settings or enable/disable |
| POST | /api/organizations/{organizationId}/widget/rotate-public-id | Replace the public ID and invalidate the old one |
| GET | /api/public/widgets/{publicId}/config | Read public appearance settings from an allowed website origin |

Management endpoints require a signed-in Owner or Admin. The public configuration endpoint checks the browser's Origin against exact configured origins, rejects disabled widgets and inactive organizations, and limits requests to 60 per minute per remote IP per API process. HTTPS origins are required, except for HTTP loopback development sites. Origin checks control embedding; they are not visitor authentication.

Owners and admins can call GET /api/organizations/{organizationId}/widget/embed for the install snippet. The backend serves widget.js, which opens a visitor session from an allowed website and renders the chat in a shadow root. Set Widget__PublicBaseUrl to the externally reachable API base URL and Widget__AiBaseUrl to the Python service address.

The AddWidgets migration creates the widget table and enforces one widget per organization. Apply it using the database migration command below. Request examples, response fields, origin rules, and frontend integration details are in [FRONTEND_INTEGRATION.md](FRONTEND_INTEGRATION.md#website-widget-configuration).

## Tech stack

| Area | Technology |
| --- | --- |
| Backend | C#, ASP.NET Core (.NET 10), Entity Framework Core |
| Frontend | Next.js, NextAuth, TypeScript, Tailwind CSS |
| Database | PostgreSQL, pgvector* |
| Caching | Redis* |
| Storage | AWS S3; MinIO for local development |
| AI | LLMs, embedding models, RAG with contextual chunking* |
| Observability | OpenTelemetry (traces, metrics, logs over OTLP), .NET Aspire Dashboard |
| DevOps | Docker, GitHub Actions |
| Testing | xUnit, Moq |

<sub>* Not in the code yet. These come in with the planned features.</sub>

### Project structure

The backend follows Clean Architecture, so dependencies only point inward, toward the Domain.

```
src/
├── Cortex.Domain/           Entities and business rules
├── Cortex.Application/      Use-case services, DTOs, validators, interfaces
├── Cortex.Infrastructure/   Database, migrations, JWT, password hashing, email
└── Cortex.Api/              Controllers and app startup
test/
├── Cortex.Application.Tests/
└── Cortex.Infrastructure.Tests/
```

## Getting started

**You need:** the [.NET 10 SDK](https://dotnet.microsoft.com/download), PostgreSQL with the [pgvector](https://github.com/pgvector/pgvector) extension, and the EF Core tools. The easiest PostgreSQL is the one in Docker Compose: `docker compose up postgres` starts it on `localhost:5433`.

```sh
dotnet tool install --global dotnet-ef --version 10.0.14
```

### 1. Configure settings

Settings live in user secrets, which keeps passwords and keys out of git.

<details>
<summary>Show the commands</summary>

<br/>

Run these from the repo root with your own values:

```sh
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=cortex;Username=postgres;Password=your_password" --project src/Cortex.Api
dotnet user-secrets set "Jwt:Secret" "a-random-secret-at-least-32-characters-long" --project src/Cortex.Api
dotnet user-secrets set "Jwt:Issuer" "cortex-api" --project src/Cortex.Api
dotnet user-secrets set "Jwt:Audience" "cortex-frontend" --project src/Cortex.Api
dotnet user-secrets set "GoogleAuth:ClientId" "your-google-client-id" --project src/Cortex.Api
dotnet user-secrets set "Brevo:ApiKey" "your-brevo-api-key" --project src/Cortex.Api
dotnet user-secrets set "Brevo:SenderEmail" "verified-sender@example.com" --project src/Cortex.Api
dotnet user-secrets set "Brevo:SenderName" "Cortex" --project src/Cortex.Api
dotnet user-secrets set "Frontend:BaseUrl" "http://localhost:3000" --project src/Cortex.Api
dotnet user-secrets set "S3:BucketName" "cortex-documents" --project src/Cortex.Api
dotnet user-secrets set "S3:Region" "us-east-1" --project src/Cortex.Api
dotnet user-secrets set "S3:AccessKeyId" "your-access-key" --project src/Cortex.Api
dotnet user-secrets set "S3:SecretAccessKey" "your-secret-key" --project src/Cortex.Api
```

For local storage, start MinIO with `docker compose up minio minio-init` and also set `S3:ServiceUrl` to `http://localhost:9000`, using the MinIO keys from `.env`. For AWS, leave `S3:ServiceUrl` unset. You can also leave the keys unset and use the default AWS credentials instead.

Confirmed uploads are queued for the Python ingestion worker over SQS. Locally, start ElasticMQ with `docker compose up elasticmq` and set:

```sh
dotnet user-secrets set "Sqs:ServiceUrl" "http://localhost:9324" --project src/Cortex.Api
dotnet user-secrets set "Sqs:AccessKeyId" "local" --project src/Cortex.Api
dotnet user-secrets set "Sqs:SecretAccessKey" "local" --project src/Cortex.Api
dotnet user-secrets set "Sqs:JobsQueueUrl" "http://localhost:9324/000000000000/cortex-ingestion-jobs" --project src/Cortex.Api
dotnet user-secrets set "Sqs:ResultsQueueUrl" "http://localhost:9324/000000000000/cortex-ingestion-results" --project src/Cortex.Api
```

For AWS SQS, use the real queue URLs and `Sqs:Region`, and leave `Sqs:ServiceUrl` unset. Without the queue URLs the API still runs, but documents stay `Pending`. The message format is in [INGESTION_CONTRACT.md](INGESTION_CONTRACT.md).

</details>

### 2. Create the database

```sh
dotnet ef database update --project src/Cortex.Infrastructure/Cortex.Infrastructure.csproj --startup-project src/Cortex.Infrastructure/Cortex.Infrastructure.csproj
```

### 3. Run the API

```sh
dotnet run --project src/Cortex.Api
```

The API runs at `http://localhost:5203`. Open `http://localhost:5203/scalar` to try the endpoints in the browser.

### Observability

The API sends traces, metrics and logs over OTLP with OpenTelemetry. It traces incoming requests, outgoing HTTP calls (Brevo, Google, Stripe) and every PostgreSQL query.

`docker compose up` also starts the .NET Aspire Dashboard. Open `http://localhost:18888` to see the telemetry. When you use `dotnet run` instead, the launch profile sends telemetry to `http://localhost:4317`, so start only the dashboard with `docker compose up aspire-dashboard`.

Export is off when `OTEL_EXPORTER_OTLP_ENDPOINT` is not set. To send telemetry somewhere else, set that variable to any OTLP collector.

### Other commands

| Task | Command |
| --- | --- |
| Run the tests | `dotnet test Cortex.slnx` |
| Run with Docker | `docker compose up --build` |

For Docker, copy `.env.example` to `.env` and fill in the values first. Docker Compose starts the API, MinIO for document storage, ElasticMQ for the ingestion queues and PostgreSQL with pgvector. The API container still uses the connection string from `.env`, so point it at the compose database (`Host=postgres;Port=5432`) or at your own PostgreSQL with pgvector.

---

<div align="center">
<sub>Built as our Senior Project 1.</sub>
</div>
