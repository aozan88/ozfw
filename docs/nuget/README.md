# OzFW

Model-driven modular backend framework for .NET 10. Modules are libraries; a topology file decides whether they run
together in one process (modular monolith) or as separate services (microservices). The code of the modules does not
change between the two.

| Package | Purpose |
|---|---|
| `OzFw.Tool` | `ozfw` command: `init`, `gen`, `check`, `import --from-db`, `parola-ozeti` |
| `OzFw.Modular` | Modular core: module contract, per-module DbContext, outbox/inbox, permissions, JWT, OpenAPI per module |
| `OzFw.Modular.Abstractions` | Dependency-free building blocks used by modules and their Contracts |
| `OzFw.Modular.Testing` | Architecture rules for module boundaries |
| `OzFw.Modular.RabbitMq` | RabbitMQ transport for microservice topologies |

```bash
dotnet tool install --global OzFw.Tool
ozfw init --namespace Erp --module Satis
ozfw gen
dotnet test --solution Projects/backend/Erp/Erp.sln
dotnet run --project Projects/backend/Erp/Hosts/Erp.Hosts.Api
```

Documentation, samples and source: https://github.com/aozan88/ozfw (MIT license).
