# Getting started with OzFW

This guide takes you from an empty folder to a running modular backend, then splits the same modules into
microservices. The full generator reference (model syntax, every generated file, all options) is in
[codegen.md](codegen.md) (Turkish).

Requirements: .NET 10 SDK, PostgreSQL. Optional: Node.js 20+ (frontend), RabbitMQ and Docker (microservices).

## 1. Install the tool and create a solution

```bash
dotnet tool install --global OzFw.Tool
mkdir erp && cd erp
ozfw init --namespace Erp --module Satis
```

`init` writes:

| File | Purpose |
|---|---|
| `ozfw.topology.yaml` | Which models belong to the solution and which host runs which modules |
| `model/satis.yaml` | A sample module model to start from |
| `Directory.Build.props`, `Directory.Packages.props` | `net10.0`, central package versions (OzFW packages included) |
| `global.json` | SDK and test runner (Microsoft Testing Platform) |
| `Projects/backend/Erp/Erp.sln`, `.gitignore` | Empty solution |

Existing files are left alone unless you pass `--force`. `--feed <folder|url>` writes a `nuget.config` if you host the
OzFW packages on your own feed.

## 2. Describe a module

A module model is a YAML file. Field types are `string(n)`, `int`, `long`, `decimal(p,s)`, `bool`, `date`,
`datetime`, `Guid` and `ref(Entity)` / `ref(Module.Entity)`; `!` marks a field as required.

```yaml
module: Satis
namespace: Erp
pack: modular-rest
frontend: react-prime        # optional: also generate the React frontend
dependsOn: []                # other modules whose Contracts this module uses

permissions:
  - tanim.okuma: View definitions
  - tanim.yazma: Edit definitions
  - siparis.onay: Approve orders

aggregates:
  - name: Musteri            # tanim: master data with CRUD
    permissions: { read: tanim.okuma, write: tanim.yazma }
    fields:
      kod: string(20)!
      unvan: string(200)!
      aktif: bool!
    unique: [kod]
    ui: { display: unvan, list: [kod, unvan, aktif], title: Customers, item: Customer }

  - name: Siparis            # belge: document with lines, states, commands and numbering
    kind: belge
    permissions: { read: tanim.okuma, write: tanim.yazma }
    numbering: { series: SP, dateField: tarih }
    fields:
      tarih: date!
      musteriId: ref(Musteri)!
    lines:
      name: SiparisSatiri
      fields:
        urun: string(100)!
        miktar: decimal(18,4)!
    states: [Taslak, Onayli, Iptal]
    commands:
      - onayla:
          from: Taslak
          to: Onayli
          permission: siparis.onay
          raises: SiparisOnaylandi   # integration event, written to the outbox in the same transaction
```

The three aggregate kinds:

- **`tanim`** (default): master data. Paged, sortable, searchable list; create, update, soft delete.
- **`belge`**: a document with a header and lines, a state machine, commands (`POST {id}/<command>`) and a yearly
  number series (`SP2026000001`). Only the initial state can be edited or deleted.
- **`defter`**: an append-only ledger. Records cannot be edited; `POST {id}/ters-kayit` writes a reversal.
  `projections` maintain balances (for example stock per item and warehouse).

Modules can also consume events (`events.consumes`, processed once through an inbox) and expose read-only queries to
other modules (`queries`). See the samples in [`samples/modular`](../samples/modular) for all of these together.

## 3. Generate, test, run

```bash
ozfw gen
dotnet test --solution Projects/backend/Erp/Erp.sln
dotnet run --project Projects/backend/Erp/Hosts/Erp.Hosts.Api
```

The connection string is in `Hosts/Erp.Hosts.Api/appsettings.Development.json` (or `ConnectionStrings__Default`). In
the Development environment the host:

- creates the module schemas and tables when a module has no migrations yet
  (`Database:CreateTablesWithoutMigrations`),
- grants every permission to everyone and issues a developer token at `POST /api/dev/token`,
- serves the API reference at `http://localhost:5000/scalar` and per-module OpenAPI at `/openapi/<module>.json`.

Frontend (if `frontend: react-prime` is set):

```bash
cd Projects/frontend/Erp && npm install && npm run dev    # http://localhost:5180, /api is proxied to :5000
```

## 4. Write your own code

Files ending in `.g.cs` / `.gen.ts(x)` are regenerated on every run. Your code goes into the one-time scaffold files
next to them (the generator creates them once and never overwrites them) through partial methods:

| Hook | File |
|---|---|
| `partial void <Command>Kurallari(ref Result sonuc)`, `<Command>Sonrasi()` | `Domain/<Entity>.cs`: rules before a state change, actions after it |
| `partial void KaydetKurallari(Guid? id, <Entity>Kaydet istek, ref Error? hata)` | `Application/<Entity>Servisi.cs`: save rules that need the database |
| `partial void KurallariEkle()` | a separate partial validator file: extra FluentValidation rules |
| `private partial Task IsleAsync(<Event> olay, CancellationToken ct)` | `Application/Handlers/<Handler>.cs`: event handler body |
| `public partial Task<T> <Query>Async(...)` | `Application/<Module>Sorgulari.cs`: query bodies |
| `partial void RegisterModule(...)` | `<Module>Module.cs`: extra services |

If a generated file was edited by hand, the next run skips it and reports it instead of overwriting it. In CI, run
`ozfw check`: it exits with code 3 when the generated code does not match the models.

## 5. Database migrations

For anything beyond a prototype, switch to migrations per module:

```bash
dotnet ef migrations add Ilk --project Projects/backend/Erp/Modules/Satis/Erp.Modules.Satis
```

The host applies pending migrations at startup in dependency order (`Database:MigrateOnStartup`, on by default).

## 6. Users and login

Until you plug in a real identity module, the host can read users from configuration and issue JWTs at
`POST /api/auth/giris`. Store a password hash, never the password:

```bash
ozfw parola-ozeti 'a-strong-password'
```

```json
"Kimlik": { "Kullanicilar": [ { "KullaniciAdi": "ayse", "ParolaOzeti": "AQAAAAIAAYag...", "Izinler": ["satis.tanim.okuma"] } ] }
```

Outside Development, set `Jwt:SecretKey` (32+ characters); the host refuses to start without it.

## 7. Start from an existing database

```bash
export OZFW_DB="Host=localhost;Database=legacy;Username=postgres;Password=..."
ozfw import --from-db env:OZFW_DB --out model/
```

This writes one draft model per schema: it guesses the aggregate kind (master data, document with lines, ledger),
number series, projections and references, and marks what needs review with `# UYARI:` comments. Review the drafts,
add them to `ozfw.topology.yaml`, then run `ozfw gen`.

## 8. Split into microservices

Add a second module, then change only the topology:

```yaml
namespace: Erp
models: [model/satis.yaml, model/stok.yaml]
transport: rabbitmq
gateway: { port: 5000 }
hosts:
  - { name: SatisApi, port: 5001, modules: [Satis] }
  - { name: StokApi,  port: 5002, modules: [Stok] }
```

`ozfw gen` now also produces:

- a Contracts HTTP client for each module that is called from another host (reference validation and queries over
  HTTP with a short-lived service token; retries, timeouts and a circuit breaker, tunable under
  `Servisler:Dayaniklilik`),
- RabbitMQ wiring in each host (outbox publishing with confirms, a per-service queue, one retry, a dead-letter queue),
- a YARP gateway at `:5000` that routes `/api/<module>/**` to the right host,
- `deploy/docker-compose.yml` with the services, the gateway, PostgreSQL and RabbitMQ (only the gateway is exposed).

```bash
docker compose -f Projects/backend/Erp/deploy/docker-compose.yml up --build
```

The validator explains what is missing: for example, consuming an event that is published in another host requires
`transport: rabbitmq`. Going back to a single host is the same edit in reverse.

## 9. Upgrading

```bash
dotnet tool update --global OzFw.Tool
```

Update the `OzFw.*` versions in `Directory.Packages.props` to the tool version (`ozfw --version`), then run
`ozfw gen`. Scaffold files are yours and are not touched; check the release notes for changes you may want to copy
into them.
