# FactoryPulse — Smart Factory Floor Monitor

A small but realistic **manufacturing execution system (MES)** built as microservices with
**.NET 9, gRPC, RabbitMQ (MassTransit), SQL Server, Docker, Kubernetes and Ingress NGINX**.

A factory has production lines with machines on them. FactoryPulse:

- plans **work orders** ("make 500 bottles on LINE-1") and reserves the raw material they need,
- receives a **live telemetry stream** from every machine (temperature, vibration, units produced),
- tracks **work-order progress** from the units the machines report,
- detects **overheating / high vibration**, **pauses the line** and **opens a maintenance ticket** automatically,
- **resumes the line** when a technician closes the ticket,
- **consumes the raw material** when the order completes, and unblocks orders when stock is refilled.

---

## Architecture

```mermaid
flowchart LR
    client([Planner / Technician<br/>curl · Postman])
    subgraph k8s[Kubernetes namespace: factorypulse]
        ingress{{Ingress NGINX<br/>factorypulse.local}}

        subgraph floor[Factory floor]
            sim1[[Simulator pod<br/>machine 1]]
            sim2[[Simulator pod<br/>machine 2]]
            simN[[Simulator pod<br/>machine N]]
        end

        telemetry[Telemetry Service<br/>gRPC server]
        production[Production Service<br/>work orders · REST]
        inventory[Inventory Service<br/>REST + gRPC server]
        maintenance[Maintenance Service<br/>tickets · REST]
        rabbit[(RabbitMQ)]
        sql[(SQL Server<br/>3 databases)]
    end

    client -->|HTTP| ingress
    ingress -->|/api/workorders| production
    ingress -->|/api/inventory| inventory
    ingress -->|/api/maintenance| maintenance

    sim1 & sim2 & simN ==>|gRPC client stream<br/>MachineReading every 1s| telemetry
    production -->|gRPC unary<br/>ReserveMaterials| inventory

    telemetry -. UnitsProduced<br/>MachineFault .-> rabbit
    maintenance -. MachineRepaired .-> rabbit
    production -. WorkOrderCompleted .-> rabbit
    inventory -. MaterialsRestocked .-> rabbit

    rabbit -. events .-> production
    rabbit -. MachineFault .-> maintenance
    rabbit -. WorkOrderCompleted .-> inventory
    rabbit -. MachineRepaired .-> telemetry

    production --- sql
    inventory --- sql
    maintenance --- sql
```

| Service | Business role | Talks via | Database |
|---|---|---|---|
| **Simulator** | Fake machines. Each pod is one machine; normally 60–75 °C producing 1–3 units/s, sometimes overheats | gRPC **client-streaming** → Telemetry | — |
| **Telemetry** | Receives readings, checks limits (temp > 90 °C, vibration > 8 mm/s) | gRPC server, publishes events | — (stateless) |
| **Production** | Work orders: create → reserve material → track progress → pause / resume → complete | REST, gRPC client, consumer | `FactoryPulse_Production` |
| **Inventory** | Raw material stock and reservations | REST, gRPC server, consumer | `FactoryPulse_Inventory` |
| **Maintenance** | Machines Up/Down and repair tickets | REST, consumer | `FactoryPulse_Maintenance` |

### Why each technology is used where it is

- **gRPC unary**: Production must know *right now* whether material is available before starting an order, so it calls Inventory synchronously.
- **gRPC client streaming**: every machine keeps one long-lived HTTP/2 stream open and pushes a reading per second. That is cheaper than one HTTP request per reading.
- **RabbitMQ**: everything that only *reacts* to something (progress, faults, repairs, completion, restock) is an asynchronous event, so services stay decoupled. MassTransit creates one exchange per event type, and each consuming service gets its own queue, so one `MachineFault` reaches both Production and Maintenance.
- **Ingress NGINX**: one public entry point that routes by path. gRPC stays internal to the cluster.
- **Kubernetes**: one Deployment + Service per microservice. The simulator Deployment *is* the factory floor (`kubectl scale` adds machines), and Telemetry scales horizontally because it is stateless.
- **SQL Server**: one database per service (database-per-service pattern) on one SQL Server instance. EF Core creates the schema and seed data on first start.

---

## Business flow

```mermaid
sequenceDiagram
    autonumber
    actor Planner
    actor Technician
    participant P as Production
    participant I as Inventory
    participant M as Machine (Simulator)
    participant T as Telemetry
    participant MQ as RabbitMQ
    participant MT as Maintenance

    Planner->>P: POST /api/workorders {BOTTLE, 500, LINE-1}
    P->>I: gRPC ReserveMaterials(10 kg plastic, 500 caps, 500 labels)
    alt enough stock
        I-->>P: success → order Started
    else shortage
        I-->>P: failure + reason → order Blocked
    end

    loop every second
        M->>T: gRPC stream MachineReading(temp, vibration, units)
        T->>MQ: UnitsProduced
        MQ->>P: progress 320/500
    end

    M->>T: MachineReading(temp = 97 °C)
    T->>MQ: MachineFault (only once per fault)
    par
        MQ->>P: pause all Started orders on LINE-1
    and
        MQ->>MT: machine Down + open ticket
    end
    Note over T: units from the faulted machine are ignored until it is repaired

    Technician->>MT: POST /api/maintenance/tickets/{id}/close
    MT->>MQ: MachineRepaired
    par
        MQ->>P: resume paused orders (when no machine on the line is still down)
    and
        MQ->>T: clear the fault (every Telemetry replica)
    end

    MQ->>P: UnitsProduced … 500/500
    P->>MQ: WorkOrderCompleted
    MQ->>I: reserved material → consumed (logs LOW STOCK if under minimum)

    Planner->>I: POST /api/inventory/PLASTIC-KG/restock {50}
    I->>MQ: MaterialsRestocked
    MQ->>P: retry Blocked orders
```

### Work order states

```mermaid
stateDiagram-v2
    [*] --> Started: material reserved
    [*] --> Blocked: not enough material
    [*] --> Paused: material reserved, but line has a machine down
    Blocked --> Started: MaterialsRestocked / POST retry
    Started --> Paused: MachineFault on the line
    Paused --> Started: MachineRepaired (no machine left down)
    Started --> Completed: produced = quantity
    Completed --> [*]
```

### Events

| Event | Published by | Consumed by |
|---|---|---|
| `UnitsProduced` | Telemetry | Production |
| `MachineFault` | Telemetry | Production, Maintenance |
| `MachineRepaired` | Maintenance | Production, Telemetry (a temporary queue per pod) |
| `WorkOrderCompleted` | Production | Inventory |
| `MaterialsRestocked` | Inventory | Production |

### Products and bill of materials

| Product | Per unit |
|---|---|
| `BOTTLE` | 0.02 kg `PLASTIC-KG` + 1 `CAP` + 1 `LABEL` |
| `JAR` | 0.25 kg `GLASS-KG` + 1 `LID` + 1 `LABEL` |

Seed stock: 50 kg plastic, 100 kg glass, 3000 caps, 1000 lids, 4000 labels.

---

## Project structure

```
FactoryPulse/
├── src/
│   ├── FactoryPulse.Contracts/        # .proto files (gRPC) + event records (RabbitMQ)
│   ├── FactoryPulse.ServiceDefaults/  # MassTransit setup, DB init with retry, health checks
│   ├── FactoryPulse.Inventory/
│   ├── FactoryPulse.Production/
│   ├── FactoryPulse.Telemetry/
│   ├── FactoryPulse.Maintenance/
│   └── FactoryPulse.Simulator/
├── k8s/                               # namespace, SQL Server, RabbitMQ, services, ingress
├── Dockerfile                         # one Dockerfile, --build-arg PROJECT=<project>
├── docker-compose.yml                 # whole system locally
├── deploy-k8s.ps1                     # deploy to the current kubectl context
├── demo.ps1                           # run the business flow (Kubernetes ingress or -Compose)
├── postman/                           # Postman collection + Kubernetes / Compose environments
└── .env.example
```

Ports: every service serves REST + `/healthz` on **8080** (HTTP/1.1); Inventory and Telemetry also serve gRPC on **8081** (HTTP/2).

---

## Run it with Docker Compose

```powershell
Copy-Item .env.example .env      # then set MSSQL_SA_PASSWORD (and DOCKERHUB_USER)
docker compose up --build -d
docker compose logs -f telemetry maintenance production
```

| URL | What |
|---|---|
| http://localhost:5001/api/workorders | Production |
| http://localhost:5002/api/inventory | Inventory |
| http://localhost:5003/api/maintenance/tickets | Maintenance |
| http://localhost:15672 | RabbitMQ UI (guest / guest) |

## Images on Docker Hub

Published images (tags `1.0.0` and `latest`):

| Service | Image |
|---|---|
| Inventory | [`aghs/factorypulse-inventory`](https://hub.docker.com/r/aghs/factorypulse-inventory) |
| Production | [`aghs/factorypulse-production`](https://hub.docker.com/r/aghs/factorypulse-production) |
| Telemetry | [`aghs/factorypulse-telemetry`](https://hub.docker.com/r/aghs/factorypulse-telemetry) |
| Maintenance | [`aghs/factorypulse-maintenance`](https://hub.docker.com/r/aghs/factorypulse-maintenance) |
| Simulator | [`aghs/factorypulse-simulator`](https://hub.docker.com/r/aghs/factorypulse-simulator) |

With `DOCKERHUB_USER=aghs` in `.env`, `docker compose pull && docker compose up -d` runs the published images without building.

To build and publish a new version:

```powershell
docker login
# set TAG in .env, e.g. TAG=1.1.0
docker compose build
docker compose push          # pushes $DOCKERHUB_USER/factorypulse-<service>:$TAG
```

## Deploy to Kubernetes

Tested on **Docker Desktop 4.100 Kubernetes (kind, 1 node, v1.36.1)** with Ingress NGINX v1.12.1.
Also works on minikube (`minikube start --memory 6g`, `minikube addons enable ingress`) or plain kind.

```powershell
# 1. Ingress NGINX controller (skip on minikube: use the addon)
kubectl apply -f https://raw.githubusercontent.com/kubernetes/ingress-nginx/controller-v1.12.1/deploy/static/provider/cloud/deploy.yaml
kubectl -n ingress-nginx wait --for=condition=Ready pod -l app.kubernetes.io/component=controller --timeout=300s

# 2. Deploy FactoryPulse (reads .env, creates the secret, applies k8s/ with the Docker Hub images)
./deploy-k8s.ps1
kubectl -n factorypulse get pods -w

# 3. Call it through the ingress (Docker Desktop publishes the ingress on localhost:80).
#    Either send the Host header, or add "127.0.0.1 factorypulse.local" to C:\Windows\System32\drivers\etc\hosts
curl.exe -H "Host: factorypulse.local" http://localhost/api/inventory

# 4. Run the whole business flow through the ingress
./demo.ps1

# Grow the factory floor to 10 machines
kubectl -n factorypulse scale deployment simulator --replicas=10

# RabbitMQ UI (login = RABBITMQ_USER / RABBITMQ_PASSWORD from .env)
kubectl -n factorypulse port-forward svc/rabbitmq 15672:15672
```

### Kubernetes notes

- Every simulator pod is one machine, and the pod name is the machine id (e.g. `simulator-7f8f88dcd5-5hvs2`).
- Inventory, Production and Maintenance have a **startup probe** (up to 5 min), because they wait for SQL Server before listening. Liveness checks only start after it passes, so a slow SQL Server start does not cause restart loops.
- SQL Server uses `imagePullPolicy: IfNotPresent`. The image is 1.7 GB; on a slow connection, the first pull takes a while.
- On Docker Desktop, Kubernetes **1.37.0** failed to start in kind mode (`kubeadm.k8s.io/v1beta3` config rejected). **1.36.1** works.
- Docker Desktop needs several GB free on the drive that holds its disk image (C: by default), or the engine hangs.

---

## Try the demo

The quickest way is the script, which runs every step below and closes tickets as the technician:

```powershell
./demo.ps1            # Kubernetes, through Ingress NGINX
./demo.ps1 -Compose   # Docker Compose
```

### Postman

The [`postman/`](postman) folder has a collection with every REST endpoint and two environments:

| File | Use |
|---|---|
| `FactoryPulse.postman_collection.json` | All endpoints, plus a **0. Business flow** folder with tests |
| `FactoryPulse-Kubernetes.postman_environment.json` | Everything through Ingress NGINX on `http://localhost` (Host `factorypulse.local` is added for you) |
| `FactoryPulse-Compose.postman_environment.json` | Docker Compose ports 5001 / 5002 / 5003 |

1. In Postman, use **Import** and drop in the three files.
2. Pick an environment in the top-right corner.
3. Run the **0. Business flow** folder with the **Collection Runner**. It reserves material over gRPC, blocks an order, restocks to unblock it, and closes an open maintenance ticket. The ids it creates (`workOrderId`, `blockedWorkOrderId`, `ticketId`) are saved as collection variables and reused by the other folders.

Every request also checks for server errors and a response time under 5 s. From the command line, with [Newman](https://www.npmjs.com/package/newman):

```powershell
npx newman run postman/FactoryPulse.postman_collection.json -e postman/FactoryPulse-Kubernetes.postman_environment.json --folder "0. Business flow"
```

Or step by step against Docker Compose:

```powershell
$api = "http://localhost:5001"

# 1. Create a work order: Inventory reserves 10 kg plastic, 500 caps, 500 labels over gRPC
$order = Invoke-RestMethod "$api/api/workorders" -Method Post -ContentType application/json `
         -Body '{"product":"BOTTLE","quantity":500,"lineId":"LINE-1"}'
$order

# 2. Watch the progress climb as the machines on LINE-1 stream their units
Invoke-RestMethod "$api/api/workorders/$($order.id)"

# 3. An order that is too big is Blocked
Invoke-RestMethod "$api/api/workorders" -Method Post -ContentType application/json `
         -Body '{"product":"JAR","quantity":2000,"lineId":"LINE-2"}'

# 4. Wait for a machine to overheat (or set Simulator__FaultProbability higher), then:
Invoke-RestMethod "http://localhost:5003/api/maintenance/tickets?status=Open"
Invoke-RestMethod "$api/api/workorders?status=Paused"

# 5. The technician fixes it, and the line resumes
Invoke-RestMethod "http://localhost:5003/api/maintenance/tickets/<ticket-id>/close" -Method Post `
         -ContentType application/json -Body '{"technician":"Omar","notes":"Replaced cooling fan"}'

# 6. Restock glass, and the blocked JAR order starts by itself
Invoke-RestMethod "http://localhost:5002/api/inventory/GLASS-KG/restock" -Method Post `
         -ContentType application/json -Body '{"quantity":500}'
Invoke-RestMethod "http://localhost:5002/api/inventory"
```

### REST API

| Method | Path | Service |
|---|---|---|
| `GET` | `/api/workorders?status=Started` | Production |
| `GET` | `/api/workorders/{id}` | Production |
| `GET` | `/api/workorders/products` · `/api/workorders/lines` | Production |
| `POST` | `/api/workorders` `{product, quantity, lineId}` | Production |
| `POST` | `/api/workorders/{id}/retry` | Production |
| `GET` | `/api/inventory` · `/api/inventory/reservations` | Inventory |
| `POST` | `/api/inventory/{sku}/restock` `{quantity}` | Inventory |
| `GET` | `/api/maintenance/machines` | Maintenance |
| `GET` | `/api/maintenance/tickets?status=Open` | Maintenance |
| `POST` | `/api/maintenance/tickets/{id}/close` `{technician, notes}` | Maintenance |

### Configuration knobs

| Setting | Default | Where |
|---|---|---|
| `Telemetry__MaxTemperature` / `Telemetry__MaxVibration` | 90 / 8 | Telemetry |
| `Telemetry__FaultReminderSeconds` | 60 (republish `MachineFault` while the machine is still down) | Telemetry |
| `Simulator__FaultProbability` | 0.003 per reading | Simulator |
| `Simulator__IntervalMs` | 1000 | Simulator |
| `Simulator__Lines` | `LINE-1,LINE-2` (each machine picks one from its name) | Simulator |

---

## Design notes and simplifications

- Production processes all its events on one queue, **one message at a time**, so progress, pause and resume updates to the same order never race. That is also why Production runs with 1 replica.
- Telemetry is stateless except for an in-memory "faulted machines" set. Every replica gets its own temporary queue for `MachineRepaired`, so all replicas clear the fault.
- Reservations are idempotent per work order, so retrying `ReserveMaterials` never double-reserves.
- While a machine is down, Telemetry republishes `MachineFault` every 60 s. Consumers ignore repeats (one open ticket per machine), so a fault raised before Maintenance or Production had created their queues (e.g. on the very first start) is still handled.
- Schema is created with `EnsureCreated` (no migrations) to keep the project small.

## Security notes

This is a learning project. What is in place:

- No default credentials: SQL Server and RabbitMQ logins come from `.env` (git-ignored) or the Kubernetes secret, and the services fail at startup if the RabbitMQ login is missing.
- With Docker Compose, SQL Server and the RabbitMQ UI listen on `127.0.0.1` only.
- gRPC stays inside the cluster; only the REST paths go through the ingress.
- Inventory rejects empty or non-positive reservation lines, merges duplicate SKUs, and checks idempotency inside the serializable transaction.
- Telemetry rejects readings without a machine or line id, or with more than `Telemetry__MaxUnitsPerReading` (10) units.

Not done yet (needed before anything like production):

- **API authentication / roles**: JWT or OIDC on every REST group (for example a Technician role to close tickets), or oauth2-proxy in front of the ingress.
- **Least-privilege SQL logins**: one login per service limited to its own database; `sa` only for provisioning.
- **Machine identity**: mTLS client certificates or per-device tokens, so a machine cannot report as another one.
- **NetworkPolicies**: only Production may reach Inventory's gRPC port, and only the simulators may reach Telemetry.
- TLS on the ingress.

## Ideas for next steps

- **OEE** (Overall Equipment Effectiveness = availability × performance × quality) calculated from the events
- Dead-letter queue handling and an outbox for publish-after-save
- HPA on Telemetry, a small dashboard UI, OpenTelemetry tracing across gRPC + RabbitMQ
- A saga that releases reservations when a work order is cancelled
