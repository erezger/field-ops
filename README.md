# FieldOps – Field Event Management System

Home assignment: a central system that receives field events from external sources and handles them in real time, from arrival until closure, between a **dispatcher** (סדרן) and **technicians** (טכנאים).

**For the reviewers – where to start**

| If you want to… | Go to |
|---|---|
| Read the design, decisions, alternatives and trade-offs | [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) |
| Run it (≈ 10 minutes, first start is slower) | [Section 3](#3-run-the-system) |
| See the required flow work (source → Agent → server → DB → dispatcher live) | [Section 4](#4-see-it-working-the-required-flow) |
| Run the tests | [Section 2](#2-get-the-code-build-and-test) |

Stack: .NET 10 (ASP.NET Core, SignalR, EF Core) · SQL Server · Angular 19 · SQLite (Agent outbox) · Web Push (VAPID).

```
src/FieldOps.Domain          entities + EventStateMachine (no dependencies)
src/FieldOps.Application     use cases (EventService) and ports (interfaces)
src/FieldOps.Infrastructure  EF Core + migrations (SQL Server), password hasher, Web Push sender
src/FieldOps.Api             REST, JWT, SignalR hub, Agent-key auth        http://localhost:5199
src/FieldOps.Agent           ingest endpoint + SQLite outbox + forwarder   http://localhost:5300
web/                         Angular 19 (dispatcher + technician)          http://localhost:4200
tests/                       xUnit: state machine (16) + service layer (15)
scripts/                     run-all.ps1, send-event.ps1, e2e-check.js
docker-compose.yml           SQL Server                                    localhost:14333
```

## 0. How it works (in plain words)

| Who / what | Role |
|---|---|
| **External source** (sensor, another system, a person reporting) | Reports an event. Never uses the UI. Talks only to the Agent. |
| **Agent** | Receives reports, checks the source's key, converts the format, stores the event safely on disk, forwards it to the server (even after a server outage). |
| **Server** | Saves the event, owns the lifecycle (state machine), permissions, and pushes real-time updates. |
| **Dispatcher** (סדרן) | Control-room user. Sees **all** active events, gets an immediate alert on each new one, assigns / transfers events to technicians, marks priority, closes or cancels events, sees which technicians are online. |
| **Technician** (טכנאי) | Field user. Sees **only** events assigned to him (plus the list of free events), updates their status, sends messages to the dispatcher, may ask to take a free event. |

```
external source ──► Agent ──► Server ──► SQL Server
                                  │
                                  ├──► SignalR  ──► browser is open   (live update)
                                  └──► Web Push ──► browser is closed (system notification)
```

> **Important – why the screens are empty at first:** nobody creates events in the UI. That is by design: events come from external sources. After a fresh start every screen is empty until a source reports something. For demonstrations there is a dispatcher-only **+ Add test event** button that plays an external source (see section 4).

## 1. Prerequisites

| Tool | Version | Check with |
|---|---|---|
| .NET SDK | **10.0.100 or newer** (any 10.x) | `dotnet --version` |
| Node.js | **20.11+ or 22** (tested with 20.17), with npm | `node -v` |
| Docker | any recent version, **running** (it hosts SQL Server) | `docker version` |
| Git | any | `git --version` |

Notes:
- **Windows** is the tested platform. The two `.ps1` helper scripts need PowerShell; on macOS/Linux use the manual commands in section 3 (every step is also given as plain commands).
- The SQL Server image is x64. On Apple Silicon enable "Use Rosetta for x86/amd64 emulation" in Docker Desktop.
- Do **not** rely on a globally installed Angular CLI (`ng`). Always use `npx ng …` as shown, which uses the version in the project.
- On Windows **clone into a short path** (e.g. `C:\dev\field-ops`). `npm install` can fail when the path is very long.
- These ports must be free: **5199** (API), **5300** (Agent), **4200** (web), **14333** (SQL Server).

## 2. Get the code, build and test

```powershell
git clone https://github.com/erezger/field-ops.git
cd field-ops

dotnet build                 # restores packages and builds all projects: expect "0 Warning(s), 0 Error(s)"
dotnet test                  # expect 2 test projects, 31 tests passed (no Docker needed)

cd web
npm ci                       # installs the web dependencies (first time: a few minutes)
npx ng build                 # compiles the Angular app: expect "Application bundle generation complete."
cd ..
```

## 3. Run the system

**Start order:** SQL Server → API → Agent → web. (The Agent may also start before the API: it keeps events safely and delivers them when the API is up.)

### Option A – one command (Windows / PowerShell)
```powershell
powershell -ExecutionPolicy Bypass -File scripts\run-all.ps1
```
It starts SQL Server (and waits until it is healthy), then opens three windows: API, Agent and web. **Do not close those windows** while using the system.

### Option B – manually, four terminals, all from the repository root
```powershell
# Terminal 1 – SQL Server (waits until healthy, ~1 minute the first time)
docker compose up -d --wait

# Terminal 2 – API (applies the database migrations and creates the demo users on first start)
dotnet run --project src/FieldOps.Api --urls http://localhost:5199

# Terminal 3 – Agent
dotnet run --project src/FieldOps.Agent

# Terminal 4 – web UI (the first compile takes ~1 minute)
cd web
npx ng serve
```

### Check that everything is up
| What | Address | Expected |
|---|---|---|
| API | http://localhost:5199/health | `{"status":"ok"}` |
| Agent | http://localhost:5300/health | `{"status":"ok","pending":0}` |
| Web UI | http://localhost:4200 | the login page |

### Demo users (local development only)
| User | Password | Role |
|---|---|---|
| `dispatcher1` | `Disp@12345` | Dispatcher |
| `tech1` | `Tech@12345` | Technician (Tom) |
| `tech2` | `Tech@12345` | Technician (Tali) |

### Stopping and resetting
- Stop the API / Agent / web with `Ctrl+C` in their terminals (or close the windows).
- Stop SQL Server: `docker compose down`. To also **delete all data** (clean start): `docker compose down -v`.

## 4. See it working (the required flow)

**Source → Agent → server → database → the dispatcher is notified in real time.**

1. Open http://localhost:4200 and log in as **`dispatcher1`**. The page is empty – expected.
2. Open a **second browser window** (a private/incognito window or another browser; the login is kept per tab, so a second tab also works) and log in as **`tech1`**. Also empty.
3. In the dispatcher window press **+ Add test event** (next to "Active events"). A dialog explains what it is. Click **Fill sample**, then **Send via Agent**.
4. Within a second the event appears in the dispatcher's list with a notification, **without refreshing**. In the technician window it appears under **Available events** at the same moment.
5. As the dispatcher choose **Tom Technician** in the row and press **Assign**. In the technician window the event moves to **My events** with a notification.
6. As the technician press **Start**, then **Waiting for info**, then **Close**: the dispatcher gets a differently coloured notification for each step. The closed event leaves the dispatcher's active list.

**The same thing without the button** (acting as the external source, from a terminal):
```powershell
powershell -File scripts\send-event.ps1 -Title "Pump failure" -Priority High
```
or
```powershell
curl.exe -X POST http://localhost:5300/ingest/manual-report -H "X-Source-Key: dev-source-key-manual" -H "Content-Type: application/json" -d "{\"title\":\"Pump failure\",\"priority\":\"High\"}"
```

### Things worth trying
- **Wrong source key** → the Agent answers `401`. A second source type: `POST http://localhost:5300/ingest/sensor-grid` with header `X-Source-Key: dev-source-key-sensor` and body `{"deviceId":"S-1","reading":"98C","severity":"Critical","site":"Eilat"}`.
- **Server outage – no event is lost:** stop the API (`Ctrl+C`), send an event, open http://localhost:5300/health (`"pending": 1`), start the API again: `"pending": 0` and the event appears.
- **Transfer** an assigned event to the other technician: both technicians update immediately.
- **Enable notifications** (button in the header, then allow in the browser), close the tab completely, create an event from another window/terminal: a system notification appears; clicking it opens the relevant screen. Needs `localhost` or HTTPS and internet access (delivery goes through the browser vendor's push service). If two users are logged in the same browser, the notification goes to the one who enabled it last – use two browsers to try both roles.
- **Permissions are enforced by the server:** a technician token on `POST /api/events/{id}/assign` returns `403`; an illegal transition (e.g. `New → Closed`) returns `409`.
- **Restart the API while the pages are open:** the header shows *reconnecting…* and the pages recover by themselves.

### The "+ Add test event" button (demo tool, not part of the requirements)
- **Dispatchers only.** Technicians cannot create events; the endpoint answers `403` for them.
- It does **not** write to the database. The UI calls `POST /api/dev/simulate-event`, and the **server forwards the event to the real Agent** using that source's key (the key never reaches the browser). So the complete flow is exercised: Agent authentication → adapter → outbox → server → DB → SignalR.
- Controlled by `DevSimulator:Enabled` in `src/FieldOps.Api/appsettings.json` (`true` for this demo; must be `false` in production, e.g. `DevSimulator__Enabled=false`: the endpoints then answer `404` and the button disappears).

### Automated end-to-end check
With the system running (section 3) and `npm ci` done in `web` (the script reuses the SignalR client installed there):
```powershell
node scripts\e2e-check.js
```
It runs ~55 checks against the real API, Agent and SignalR and ends with `ALL PASSED`. Use the environment variables `API_URL` / `AGENT_URL` if the services run on other ports.

## 5. Troubleshooting

| Symptom | Cause | What to do |
|---|---|---|
| `docker compose …` fails / "cannot connect to the Docker daemon" | Docker is not running | Start Docker Desktop, wait until it is ready, retry |
| API log: `Database not reachable yet (attempt n/36)` or *"pre-login handshake … connection forcibly closed"* | SQL Server is still starting (30–90 s, longer after a reboot) | Wait. The API retries by itself for ~3 minutes. `docker ps` should show `(healthy)` |
| API crashes with a migration / "table already exists" error | The Docker volume holds a database from an older version | `docker compose down -v`, then start again |
| "address already in use" on 5199 / 5300 / 4200 / 14333 | Another program uses the port (or an older copy of this system is still running) | Close it, or see "Changing ports" below |
| Login says "Invalid username or password" | The demo users do not exist yet: the API has not finished its first start, or it runs against another database | Wait for the API to print "Application started", check http://localhost:5199/health |
| The pages are empty | Expected – no events yet | Use **+ Add test event** (section 4) |
| Header shows **reconnecting…** | The API is not running / not reachable on 5199 | Start the API; the page recovers by itself |
| No **+ Add test event** button | You are logged in as a technician, or `DevSimulator:Enabled` is `false` | Log in as `dispatcher1`; check the setting |
| "The Agent is not reachable" when sending a test event | The Agent is not running | Start it (terminal 3 / `run-all.ps1`) |
| `npm ci` fails with ENOENT / path errors | The folder path is too long (Windows) | Clone into a short path such as `C:\dev\field-ops` |
| `ng: command not found`, or Angular complains about the Node version | Global Angular CLI / old Node | Use `npx ng …`, Node 20.11+ or 22 |
| 🔕 "notifications blocked" | The browser denied the permission | Allow notifications for `localhost` in the browser's site settings, then reload |
| `node scripts\e2e-check.js` → "fetch failed" / "Cannot find module" | The system is not running, or `npm ci` was not run in `web` | Start everything (section 3); run `npm ci` in `web` |
| The `.ps1` scripts do not run (macOS/Linux) | They need PowerShell | Use the manual commands (Option B) |

**Changing ports:** the API port (5199) is also written in `web/src/app/core/auth.service.ts` (`API`) and in `src/FieldOps.Agent/appsettings.json` (`Agent:ServerBaseUrl`) and `src/FieldOps.Api/appsettings.json` (`DevSimulator:AgentUrl`, `Cors:Origins`); the Agent port (5300) in the Agent's `Urls`. Change them together.

## 6. Who gets notified about what

| Happens | Dispatcher | Technician |
|---|---|---|
| New event arrives | live notification + new row (browser closed: push) | – |
| Dispatcher assigns / transfers an event | – | live notification (offline: push); the previous owner is told it moved |
| Technician starts / pauses ("waiting for info") / closes an event | live notification (browser closed: push) | – |
| Technician sends a message or asks to take a free event | live notification (browser closed: push) | – |
| Dispatcher closes / cancels an event of a technician | the event leaves the active list | live update + notification (offline: push) |
| A new free event arrives / a free event gets assigned or cancelled | – | the **Available events** list changes live |
| A technician connects / disconnects (last tab closed) | the technician board flips online / offline live | – |
| Dispatcher changes the priority of an event | – | live update of the card |

Each kind of in-app notification has its own colour, icon and title: 🆕 new event (blue), 📌 assignment (indigo), 🔀 moved to another technician (orange), ▶️ work started (teal), ⏸️ needs information (amber, stays until dismissed), ✅ closed (green), 🚫 cancelled (red), 💬 message from technician (purple), ✋ request to take an event (pink, stays until dismissed). Push notifications carry the same icon in their title. When a window of the app is visible the push is suppressed (the live update already showed it), so there are no duplicates.

**"Enable notifications":** the permission and the push subscription belong to the browser, so they survive a refresh; the app restores the state at every start (🔔 *notifications on*, or 🔕 *blocked*). On logout the subscription is detached from the user so the next user of the same browser does not inherit it.

## 7. Implemented vs. described only

**Implemented:** the ingestion flow with idempotency and a durable outbox; source and user authentication; server-side role enforcement; assignment, transfer, priority, close and cancel; status changes through the state machine with full history; technician messages and claim requests; SignalR real time for both roles; live presence and live available-events list; Web Push (VAPID + service worker); Angular UIs; EF Core migrations; unit tests and an end-to-end script.

**Described in the architecture document only:** offline mode (bonus question), refresh tokens, rate limiting, dead-letter queue, multi-node scale-out (Redis backplane), transactional outbox on the server, mTLS between Agent and server.

## 8. Configuration notes
Development secrets (JWT key, Agent and source keys, VAPID keys, SQL password) are committed in `appsettings.json` / `docker-compose.yml` **for local development only**; production values come from environment variables or a secret store. The local setup uses plain HTTP; outside Development the API redirects to HTTPS and enables HSTS (see "Security" in the architecture document).

## 9. AI tools used
See section 11 of the architecture document.
