# FleetPulse: Real-Time Fleet & Delivery Tracking
![CI](https://github.com/ForamPurohit/fleetpulse/actions/workflows/ci.yml/badge.svg)
FleetPulse is a dispatch console for logistics companies. Dispatchers watch every vehicle move on a live map, get alerts when trucks enter restricted zones, speed, or fall behind schedule, and assign deliveries to the nearest available vehicle. Customers get a public tracking page with a live ETA.

It is a portfolio project built to demonstrate real-time systems, geospatial data, and high-frequency ingestion on .NET 8, Angular, PostgreSQL/PostGIS, and Redis.

![CI](https://github.com/ForamPurohit/fleetpulse/actions/workflows/ci.yml/badge.svg)

![Live map](docs/live-map.png)

| Trip replay | Driver scorecards |
|---|---|
| ![Trip replay](docs/trip-replay.png) | ![Driver scores](docs/driver-scores.png) |
| ![Zone editor](docs/zone-editor.png) | ![Alerts](docs/alerts.png) |

## Architecture

```mermaid
flowchart LR
    SIM[GPS simulator /<br/>in-cab devices] -- "POST /api/telemetry<br/>X-Device-Key" --> API
    subgraph API[FleetPulse.Api .NET 8]
      ING[Ingestion endpoint] --> Q[[Bounded channel<br/>backpressure]]
      Q --> PROC[TelemetryProcessor<br/>batching]
      HUB[SignalR FleetHub]
    end
    PROC -- positions, alerts, ETAs --> PG[(PostgreSQL + PostGIS)]
    PROC -- live state, geofence state --> R[(Redis)]
    PROC --> HUB
    HUB <-- backplane --> R
    HUB -- WebSocket --> WEB[Angular dispatch console]
    WEB -- OIDC + PKCE --> KC[Keycloak]
    CUST[Customer browser] -- "/track/{code}<br/>rate limited" --> API
    API -- secrets --> V[Vault]
    API -- OTLP --> SZ[SigNoz]
```

### What happens on each GPS ping

1. Devices post batches of pings with a device key. The endpoint validates them and drops them into a bounded in-memory channel; if it is full the API returns `503` so devices back off.
2. `TelemetryProcessor` drains up to 500 pings at a time. Every ping is stored as history; the latest ping per vehicle drives the rest.
3. Geofences are checked in memory against cached polygons, comparing with the vehicle's previous "inside" set held in Redis, so only **entries and exits** raise alerts.
4. Speeding (over 100 km/h) and delivery ETAs are evaluated. Late shipments are flagged, and arrivals within 150 m mark a delivery as complete.
5. Live state is written to Redis and pushed to dispatchers over SignalR. The Redis backplane means any number of API replicas can serve WebSocket clients.

## Features

- **Live map** of every vehicle with heading-aware markers, updated over WebSockets.
- **Alerts** for geofence entry and exit, restricted zones, speeding and late deliveries.
- **Smart dispatch.** "Find nearest vehicle" ranks trucks by PostGIS distance to the delivery address.
- **Zone editor.** Dispatchers draw geofences directly on the map (click to add points, undo, save) and delete them; the change takes effect on the next ping.
- **Trip replay.** Select a vehicle to replay its last hour of travel with play/pause, speed control and a scrubber.
- **Driver scorecards.** A 0-100 safety and efficiency score per driver for the last 8 hours, 24 hours or 7 days, computed from distance, time above 100 km/h, safety alerts and excess idling, with a plain-language explanation of every deduction.
- **Customer tracking page** with live ETA, no login required.

## Key design decisions

| Concern | Approach | Why |
|---|---|---|
| High-frequency ingestion | Bounded `Channel<T>` + batched processing | Keeps HTTP latency low and turns hundreds of pings into a handful of DB round-trips. |
| Real-time updates | SignalR with a strongly typed hub (`Hub<IFleetClient>`) and Redis backplane | Compile-time safety for client calls and horizontal scale-out. |
| Geospatial | PostGIS `geography` for positions (distances in metres) and `geometry` for geofence polygons, both GiST indexed | Accurate distances, fast nearest-vehicle queries. |
| Nearest vehicle | `ORDER BY ST_Distance(...)` via EF Core + NetTopologySuite | Dispatchers see the closest trucks when assigning a delivery. |
| Geofencing | Pure `GeofenceEvaluator` over cached shapes, prior state in Redis | No DB hit per ping; transition logic is unit tested. |
| Security | Keycloak roles (`fleet-dispatcher`, `fleet-viewer`); device API key compared in constant time; JWT passed to SignalR via query string only on `/hubs` | Separate trust models for people and devices. |
| Customer privacy | Public tracking is rate limited and shows location rounded to roughly 1 km | Customers see progress without exposing a driver's exact position. |
| Driver analytics | One SQL query with `LAG()` window functions and `ST_Distance` over consecutive pings, then a pure C# scoring policy | Heavy aggregation stays in PostgreSQL; the scoring rules are unit tested and explainable to drivers. |
| Zone editing | Server validates point count, coordinate ranges and polygon validity (no self-intersections); cache invalidated on change | A bad drawing can never corrupt geofence checks. |
| Observability | OpenTelemetry traces (HTTP, Npgsql, custom batch spans) and metrics to SigNoz | Batch sizes and processing time are visible per trace. |

## Tech stack

**Backend:** .NET 8, ASP.NET Core minimal APIs, SignalR, EF Core 8 + Npgsql + NetTopologySuite, StackExchange.Redis, VaultSharp, OpenTelemetry
**Frontend:** Angular 17 (standalone components, signals, signal inputs), Leaflet, @microsoft/signalr, keycloak-js
**Infrastructure:** PostgreSQL 16 + PostGIS 3.4, Redis 7, Keycloak 23, HashiCorp Vault, SigNoz, Docker Compose, Jenkins, GitHub Actions
**Testing:** xUnit, FluentAssertions

## Running locally

Prerequisites: Docker Desktop (or Docker Engine with Compose v2). FleetPulse uses the same host ports as FinTrack (5432, 8080, 5000, 4200), so run one project at a time.

```bash
docker compose up --build
```

The simulator starts automatically and drives six trucks around the Greater Toronto Area at 15x speed.

| Service | URL | Credentials |
|---|---|---|
| Dispatch console | http://localhost:4200 | `dispatch` / `Passw0rd!` (dispatcher) or `viewer` / `Passw0rd!` (read-only) |
| Customer tracking | http://localhost:4200/track/FP7K2M9Q | none |
| API (Swagger) | http://localhost:5000/swagger | Bearer token from Keycloak |
| Keycloak admin | http://localhost:8080 | admin / admin |
| Vault | http://localhost:8200 | token `dev-root-token` |

### Things to try

1. Watch **TRK-105** cross the Pearson airside zone: a restricted-zone alert appears, then a speeding alert as it reaches the highway.
2. **FP5W2N6B** (to Scarborough) was promised in 8 minutes, so it flips to *Running late* with a delay alert.
3. Open the *Deliveries* tab, pick the unassigned Sherway Gardens delivery, and choose **Find nearest vehicle**. The list is ordered by PostGIS distance.
4. Click a truck on the map or in the list to draw its recent route, then press **Replay trip** and drag the slider to scrub through it.
5. In **Zones**, choose **Draw a new zone**, click four or more points around part of a truck's route, save it as *Restricted*, and watch the alert arrive when the truck drives in.
6. Open **Drivers** after a few minutes of simulation. TRK-105 (the speeder that crosses the airport) ranks lowest, with the reasons listed.
7. Open a tracking link in a private window to see the customer view without signing in.
8. Run `docker compose up --scale api=2` behind a load balancer to see the Redis backplane keep both instances in sync (requires adding a proxy; see roadmap).

### Observability with SigNoz

Run SigNoz from its own repository (`deploy/docker`), which listens for OTLP on port 4317. FleetPulse exports to `host.docker.internal:4317` by default; override with `OTEL_EXPORTER_OTLP_ENDPOINT`. Look for the `process telemetry batch` span to see batch size and database time.

### Running without Docker

```bash
docker compose up postgres redis keycloak       # infrastructure only
cd backend && dotnet run --project src/FleetPulse.Api
cd backend && API_URL=http://localhost:5000 dotnet run --project src/FleetPulse.Simulator
cd frontend && npm install && npm start
```

When running the API outside Docker, set `ASPNETCORE_URLS=http://localhost:5000`.

## Testing

The project has three test suites, all run by CI on every push.

| Suite | What it covers | Needs |
|---|---|---|
| `backend/tests/FleetPulse.Tests` | Pure logic: geofence entry/exit, ETA and lateness, haversine distance, driver scoring, telemetry validation, ingestion backpressure, the device-key filter, shipment mapping, and the GPS simulator's movement maths | nothing |
| `backend/tests/FleetPulse.IntegrationTests` | The real API booted in memory against PostGIS and Redis in Docker: telemetry ingestion and validation, geofence/speeding/delay alerts, delivery completion, nearest-vehicle ranking, zone create/delete and enforcement, assignment rules, public tracking (privacy rounding and rate limiting), driver scorecards from real SQL, Redis live state, and real SignalR clients receiving positions, alerts and shipment updates | Docker |
| `frontend` (Jest) | Services (Keycloak auth, interceptor, API client, the SignalR stream with reconnects) and every view: the Leaflet map (markers, zones, trails, replay ghost, zone drawing), the console (all five tabs, trip replay timing, nearest-vehicle assignment, zone editor, scorecards) and the public tracking page (polling, states, errors) | nothing |

```bash
cd backend && dotnet test tests/FleetPulse.Tests              # unit, about a second
cd backend && dotnet test tests/FleetPulse.IntegrationTests   # starts PostGIS + Redis containers via Testcontainers
cd frontend && npm test                                        # Jest; add -- --coverage for a report
```

Integration tests use [Testcontainers](https://dotnet.testcontainers.org/), so Docker must be running. Authentication is swapped for a header-based test scheme, and SignalR tests connect over long polling through the in-memory test server.

Testing surfaced these issues, all now fixed and covered by regression tests:

- **Stored XSS on the map.** Leaflet renders tooltip text and marker HTML with `innerHTML`, bypassing Angular's sanitiser, so a zone named `<img onerror=…>` would have run script for every viewer. All API-supplied text is now escaped before reaching Leaflet.
- **Demo route through restricted airspace.** TRK-103's simulated route clipped the Pearson airside zone, so two trucks raised restricted-zone alerts instead of only TRK-105. It now routes south of the airport.
- **Signal write inside an `effect`.** The tracking page set signals inside an Angular `effect`, which Angular 17 rejects whenever a response arrives synchronously (for example from a cache).

## Project structure

```
backend/
  src/
    FleetPulse.Api/         ingestion, processor, SignalR hub, endpoints, PostGIS model
      Geo/                  pure geospatial logic (haversine, geofences, ETA)
      Reports/              driver scoring policy
      Telemetry/            queue, batch processor, Redis live state, geofence cache
    FleetPulse.Simulator/   GPS device simulator
  tests/FleetPulse.Tests/             unit tests (no dependencies)
  tests/FleetPulse.IntegrationTests/  API, realtime and PostGIS tests (Testcontainers)
frontend/                   Angular 17 dispatch console and public tracking page
keycloak/                   realm import (roles, client, demo users)
vault/                      dev secret seeding
Jenkinsfile, .github/       CI/CD
```

## Roadmap

- Move ingestion to a broker (RabbitMQ streams, Kafka or Azure Event Hubs) so processing scales independently of the API.
- Replace straight-line ETAs with a routing engine such as OSRM, and add traffic-aware predictions.
- Partition `vehicle_positions` by day (or use TimescaleDB) with a retention policy.
- Per-device credentials or mTLS for telematics units.
- Edit existing geofence shapes by dragging vertices.
- Tableau dashboards for on-time delivery rate and fleet utilisation, built on the scorecard query.
- Kubernetes manifests with an NGINX ingress and two API replicas to showcase the SignalR backplane.
