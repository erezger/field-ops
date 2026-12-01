# FieldOps – Field Event Management System

Home assignment. Full design, decisions and trade-offs: **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**.

```
src/FieldOps.Domain          entities + EventStateMachine (no dependencies)
src/FieldOps.Application     use cases (EventService) and ports (interfaces)
src/FieldOps.Infrastructure  EF Core / SQL Server, password hasher, push stub
src/FieldOps.Api             REST, JWT, SignalR hub, Agent-key auth     :5199
src/FieldOps.Agent           ingest endpoint + SQLite outbox + forwarder :5300
tests/FieldOps.Domain.Tests  state machine unit tests (xUnit)
web/                         Angular 19 (dispatcher + technician)        :4200
```

## Prerequisites
.NET SDK 10, Node 20+, Docker (for SQL Server). Angular CLI is run through `npx`.

## Run
```powershell
docker compose up -d                                   # SQL Server on localhost:14333
dotnet run --project src/FieldOps.Api --urls http://localhost:5199
dotnet run --project src/FieldOps.Agent                # second terminal
cd web; npm install; npx ng serve                      # third terminal
```
The database and demo users are created automatically on first start.

| User | Password | Role |
|---|---|---|
| dispatcher1 | Disp@12345 | Dispatcher |
| tech1 / tech2 | Tech@12345 | Technician |

(Demo credentials for local development only.)

## Try the implemented flow (source → Agent → server → DB → dispatcher in real time)
1. Open http://localhost:4200 and log in as `dispatcher1`.
2. Send an event to the Agent:
```powershell
curl.exe -X POST http://localhost:5300/ingest/manual-report -H "X-Source-Key: dev-source-key-manual" -H "Content-Type: application/json" -d '{\"title\":\"Pump failure\",\"description\":\"Pressure drop\",\"location\":\"Haifa\",\"priority\":\"High\"}'
```
3. The event appears on the dispatcher screen immediately, with a toast, without a refresh.

Also try: a wrong key (`401`); stop the API, send an event, check `http://localhost:5300/health` (`pending: 1`), start the API again (`pending: 0`); assign an event to a technician and log in as `tech1` in another browser profile; use a technician token on `/assign` (`403`).

A second source type: `POST /ingest/sensor-grid` with `X-Source-Key: dev-source-key-sensor` and `{"deviceId":"S-1","reading":"98C","severity":"Critical","site":"Eilat"}`.

## Tests
```powershell
dotnet test
```
16 tests cover every legal/illegal transition and terminal states.

## What is implemented vs. skeleton
Implemented: ingestion flow, idempotency, outbox, source and user auth, role enforcement, assignment, status changes through the state machine with history, SignalR real-time for both roles, presence, Angular UIs.
Skeleton (interfaces/stubs): Web Push sending (`IPushNotifier`, `push.service.ts`, `push-sw.js`), transfer / claim-request / notes (`501`), refresh tokens, dead-letter queue.

## AI tools used
See section 11 of the architecture document.
