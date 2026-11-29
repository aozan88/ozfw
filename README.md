# OzFW

[![CI](https://github.com/aozan88/ozfw/actions/workflows/ci.yml/badge.svg)](https://github.com/aozan88/ozfw/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/OzFw.Tool?label=OzFw.Tool)](https://www.nuget.org/packages/OzFw.Tool)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

**A model-driven, modular backend framework for .NET 10.** You describe a business module in YAML; `ozfw` generates
the module (REST API, EF Core, transactional outbox, permissions, tests) and the hosts that run it. A topology file
decides whether the modules run together in one process (modular monolith) or as separate services (microservices).
The module code is the same in both cases.

> Türkçe: [docs/README.tr.md](docs/README.tr.md) · How to use: [docs/getting-started.md](docs/getting-started.md) ·
> Generator reference (Turkish): [docs/codegen.md](docs/codegen.md)

---

## About this repository

OzFW is backend-heavy by design. I keep it as a personal technical reference: it shows how I approach modular backend
architecture, deployment-independent modules and model-driven code generation. The packages are published on NuGet and
can be used directly in a new project.

### History

**2025 (March–April): first version, built with a small team.** OzFW was the backend foundation of a national-scale
public-sector project during its beta phase, at a point where the technology stack had not been decided yet. It gave the
project three things:

- **Flexibility:** the message broker, logging, cache and database were chosen by configuration, so infrastructure
  could change as technology decisions settled, without touching service code.
- **Standardization:** every service shared the same request/response contract, layer layout and filtering/paging
  engine.
- **Speed:** data models from the analysis team (JSON, CSV, dbdiagram, Mermaid) became DDL and complete service
  layers with a single command.

The classic layer from that period (`OzFw.BaseEssentials`, `OzFw.BaseInfrastructure`, `OzFw.ServiceBase`,
`OzFw.ApiBase`, the event/logging/cache components, the Scriban-based generator and the `classic-usbs` pack) is still in
the repository, with the team's commits in the git history. The project also had a frontend side; the teammate who
built it has since published [BlueprintX](https://blueprintx.space/).

**2026: modernization.** I moved the project to .NET 10 LTS and rebuilt it around deployment-independent modules: the
modular core (`OzFw.Modular`), module/frontend/host generation from YAML, the microservice topology (Contracts HTTP
clients, RabbitMQ, YARP gateway, docker-compose), the `ozfw` tool and the NuGet packages. I used an AI-assisted
development tool (Claude Code) as a pair programmer for this work; the architecture, scope decisions and acceptance
testing are mine. Those commits are marked with a co-author line in the git history.

---

## What it does

```yaml
# samples/modular/stok.yaml (excerpt)
module: Stok
pack: modular-rest
dependsOn: [Organizasyon]
aggregates:
  - name: MalzemeFisi          # a document: header + lines, state machine, numbering
    kind: belge
    numbering: { series: MF, dateField: tarih }
    fields:
      tarih: date!
      depoId: ref(Organizasyon.Depo)!   # validated across modules (in-process or over HTTP)
    lines:
      name: MalzemeFisiSatiri
      fields: { stokKartiId: ref(StokKarti)!, miktar: "decimal(18,4)!" }
    states: [Taslak, Onayli, Iptal]
    commands:
      - onayla: { from: Taslak, to: Onayli, raises: MalzemeFisiOnaylandi }   # event via outbox
```

From a model like this the generator produces:

| Layer | Output |
|---|---|
| Module | Aggregates for three kinds: `tanim` (master data, CRUD), `belge` (document with lines, states, commands, numbering), `defter` (append-only ledger with reversals and balance projections); DTOs, validators, services, REST controllers with an `ApiResponse<T>` envelope; per-module schema and DbContext; integration events through a transactional outbox, idempotent consumers through an inbox; permissions; cross-module reference validation; Contracts project and architecture tests |
| Host | ASP.NET Core host per topology entry: JWT and permissions, per-module OpenAPI (`/openapi/<module>.json`, Scalar UI), health checks, dependency-ordered initialization, development identity |
| Microservices | Contracts HTTP clients for dependencies in another host, service-to-service endpoints, RabbitMQ transport, YARP gateway, docker-compose |
| Frontend | React + PrimeReact + TanStack app: typed API client from the same model, list/form/document/ledger pages, search and filters, login, menus by permission |

Generated `*.g.cs` / `*.gen.ts` files are rewritten on every run; extension points are partial classes and one-time
scaffold files that the generator never overwrites. A manifest detects hand-edited generated files, and `ozfw check`
fails CI when the generated code is out of date.

### One codebase, two topologies

```yaml
# ozfw.topology.yaml: modular monolith
namespace: USBS
models: [organizasyon.yaml, stok.yaml]
hosts:
  - { name: Api, port: 5000, modules: [Organizasyon, Stok] }
```

```yaml
# ozfw.topology.mikroservis.yaml: the same modules as microservices
namespace: USBS
models: [organizasyon.yaml, stok.yaml]
transport: rabbitmq
gateway: { port: 5000 }
hosts:
  - { name: OrganizasyonApi, port: 5001, modules: [Organizasyon] }
  - { name: StokApi,         port: 5002, modules: [Stok] }
```

In the second topology, `Stok` validates `ref(Organizasyon.Depo)` through a generated HTTP client instead of an
in-process validator, events published from the outbox travel over RabbitMQ (publisher confirms, per-service queue,
retry and dead-letter queue), and the frontend talks to the YARP gateway on a single address. Service-to-service calls
use a short-lived service token that only opens the internal `_servis` endpoints (user tokens are rejected there, and
service tokens carry no module permissions); they retry transient failures with backoff, have per-attempt and total
timeouts and a circuit breaker, all configurable. In the generated docker-compose only the gateway is exposed.

All services share one JWT signing key. That is fine for a reference setup; a production deployment should use
asymmetric keys and a secret store.

---

## Quick start

Requirements: .NET 10 SDK and PostgreSQL. Node.js is needed for the frontend, RabbitMQ only for the microservice
topology.

```bash
dotnet tool install --global OzFw.Tool
mkdir erp && cd erp
ozfw init --namespace Erp --module Satis    # topology, sample model, global.json, Directory.*.props, solution
ozfw gen                                    # modules (backend + frontend) and hosts
dotnet test --solution Projects/backend/Erp/Erp.sln
dotnet run --project Projects/backend/Erp/Hosts/Erp.Hosts.Api   # http://localhost:5000/scalar
```

A step-by-step guide (writing a model, extending generated code, starting from an existing database, splitting into
microservices) is in [docs/getting-started.md](docs/getting-started.md).

To work on this repository itself:

```bash
git clone https://github.com/aozan88/ozfw.git && cd ozfw
dotnet build Projects/backend/USBS/USBS.sln
dotnet test --solution Projects/backend/USBS/USBS.sln
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- --topology samples/modular/ozfw.topology.yaml --check
```

## Packages

| Package | Purpose |
|---|---|
| [`OzFw.Tool`](https://www.nuget.org/packages/OzFw.Tool) | The `ozfw` command: `init`, `gen`, `check`, `import --from-db`, `parola-ozeti` |
| [`OzFw.Modular`](https://www.nuget.org/packages/OzFw.Modular) | Modular core: `IOzFwModule` and topology validation, `ModuleDbContext` (schema, unit of work, soft delete), outbox/inbox, JWT and `[HasPermission]`, per-module OpenAPI |
| [`OzFw.Modular.Abstractions`](https://www.nuget.org/packages/OzFw.Modular.Abstractions) | Dependency-free building blocks for modules and Contracts |
| [`OzFw.Modular.Testing`](https://www.nuget.org/packages/OzFw.Modular.Testing) | Architecture rules for module boundaries |
| [`OzFw.Modular.RabbitMq`](https://www.nuget.org/packages/OzFw.Modular.RabbitMq) | RabbitMQ transport for microservice topologies |

All packages share one version. The classic 2025 layer is kept in the repository as source and is not published.

## Repository layout

```
Frameworks/OzFw/
  OzFw.Modular/            Modular core, abstractions, testing rules, RabbitMQ transport (published)
  OzFw.CodeGenerator/      ozfw tool and template packs: modular-rest, modular-host, react-prime, classic-usbs
  OzFw.Base*, ...          Classic 2025 layer: request/response models, filter engine, repositories, base services
Projects/backend/USBS/     Sample solution generated from samples/modular (modules, monolith host, two services,
                           gateway, HTTP client, deploy/) plus the classic sample services and the tests
Projects/frontend/USBS/    Frontend generated from the same models
samples/                   Module models (YAML), topologies, classic input formats (JSON, CSV, DBML, Mermaid)
docs/                      Getting started, generator reference, design notes
```

## Status and scope

Version 1.0.1. The modular core, the generator and both topologies are covered by tests (unit, architecture,
generator snapshot, EF and SQL consistency, PostgreSQL and RabbitMQ integration) and were run end to end. Known gaps:
Kafka transport and Kubernetes output are not implemented, and some classic components (Kafka, Redis, notification,
file management) are skeletons. Model keywords and
generated identifiers are Turkish, because the original project was Turkish.

## Acknowledgements

Thanks to the 2025 team who built the first version with me, and to the teammate behind the frontend side, now
[BlueprintX](https://blueprintx.space/).

## License

[MIT](LICENSE)
