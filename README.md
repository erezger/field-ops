# FieldOps – Field Event Management System

Home assignment. Design, decisions, alternatives and trade-offs: **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**.

```
src/FieldOps.Domain          entities + EventStateMachine (no dependencies)
src/FieldOps.Application     use cases (EventService) and ports (interfaces)
src/FieldOps.Infrastructure  EF Core + migrations (SQL Server), password hasher, Web Push sender
src/FieldOps.Api             REST, JWT, SignalR hub, Agent-key auth        http://localhost:5199
src/FieldOps.Agent           ingest endpoint + SQLite outbox + forwarder   http://localhost:5300
web/                         Angular 19 (dispatcher + technician)          http://localhost:4200
tests/                       xUnit: state machine (16) + service layer (15)
scripts/                     run-all.ps1, send-event.ps1
```

## How it works (in plain words)
| Who / what | Role |
|---|---|
| **External source** (sensor, another system, a person reporting) | Reports an event. Never uses the UI. Talks only to the Agent. |
| **Agent** | Receives reports, checks the source's key, converts the format, stores the event safely, forwards it to the server (even after a server outage). |
| **Server** | Saves the event, owns the lifecycle (state machine), permissions, and pushes real-time updates. |
| **Dispatcher** (סדרן) | Control-room user. Sees **all** active events, gets an immediate alert on each new one, assigns/transfers events to technicians, sees which technicians are online. |
| **Technician** (טכנאי) | Field user. Sees **only** events assigned to him, updates their status, sends messages to the dispatcher, may ask to take a free event. |

```
external source ──► Agent ──► Server ──► SQL Server
                                  │
                                  ├──► SignalR  ──► browser is open   (live update)
                                  └──► Web Push ──► browser is closed (system notification)
```
**Nobody creates events in the UI.** That is by design: events come from external sources. So after a fresh start every screen is empty until a source reports something. For demonstrations there is a dispatcher-only **+ Add test event** button (see section 4) that plays an external source.

## 1. Prerequisites
| Tool | Version |
|---|---|
| .NET SDK | 10.x |
| Node.js | 20.19+ (or 22) with npm |
| Docker | any recent version (runs SQL Server) |
| Git | any |

> **Windows tip:** clone into a **short path** (e.g. `C:\dev\field-ops`). `npm install` can fail when the path is very long.

## 2. Get the code, build and test
```powershell
git clone https://github.com/erezger/field-ops.git
cd field-ops

dotnet restore
dotnet build
dotnet test                      # 31 tests

cd web
npm ci
npx ng build
cd ..
```

## 3. Run
Quickest (starts SQL Server, API, Agent and web in separate windows):
```powershell
powershell -ExecutionPolicy Bypass -File scripts\run-all.ps1
```

Or manually, in four terminals:
```powershell
docker compose up -d --wait                                     # 1) SQL Server on localhost:14333 (waits until healthy)
dotnet run --project src/FieldOps.Api --urls http://localhost:5199   # 2) API (applies migrations + seeds demo users)
dotnet run --project src/FieldOps.Agent                          # 3) Agent
cd web; npx ng serve                                             # 4) UI
```
Check: `http://localhost:5199/health` and `http://localhost:5300/health` return `ok`, UI at http://localhost:4200.

**SQL Server start-up time:** the SQL container needs 30–90 s (longer after a reboot) before it accepts connections. `--wait` handles this; the API also retries for up to ~3 minutes and logs `Database not reachable yet` instead of crashing. If you see connection errors such as *"pre-login handshake / connection forcibly closed"*, SQL Server is still starting (check `docker ps` for `healthy`) – just wait or restart the API.

If you ran an earlier version of this project against the same Docker volume, reset the database first: `docker compose down -v` and start again.

Demo users (local development only):

| User | Password | Role |
|---|---|---|
| dispatcher1 | Disp@12345 | Dispatcher |
| tech1 / tech2 | Tech@12345 | Technician |

## 4. The required flow: source → Agent → server → DB → dispatcher in real time

### Easiest: the "+ Add test event" button (demo tool, not part of the requirements)
1. Open http://localhost:4200, log in as `dispatcher1`. The page is empty at first – that is expected.
2. Open a second browser profile/window and log in as `tech1` (empty too).
3. On the dispatcher page press **+ Add test event** (next to "Active events"). A dialog explains what it is; click *Fill sample* and *Send via Agent*.
4. The event appears on the dispatcher screen immediately (toast + new row, no refresh). Pick `Tom Technician` and click **Assign**: it appears in `tech1`'s window live.

How the simulator works and who may use it:
- **Dispatchers only.** Technicians cannot create events (not in their role) and the endpoint returns `403` for them.
- It does **not** insert into the database. The UI calls `POST /api/dev/simulate-event`, and the **server forwards the event to the real Agent** using that source's key (the key stays on the server, never in the browser). So the complete flow is exercised: Agent authentication → adapter → outbox → server → DB → SignalR.
- It is a development tool: controlled by `DevSimulator:Enabled` in `appsettings.json` (set it to `false`, e.g. `DevSimulator__Enabled=false`, in production – the endpoints then return `404` and the button is hidden).

### Same thing from the command line
1. Open http://localhost:4200 and log in as `dispatcher1`.
2. Send an event to the Agent as an external source:
```powershell
powershell -File scripts\send-event.ps1 -Title "Pump failure" -Priority High
```
or with curl:
```powershell
curl.exe -X POST http://localhost:5300/ingest/manual-report -H "X-Source-Key: dev-source-key-manual" -H "Content-Type: application/json" -d "{\"title\":\"Pump failure\",\"priority\":\"High\"}"
```
3. The event appears on the dispatcher screen immediately, with a toast, without a refresh.

Other things worth trying:
- Wrong source key → `401`. A second source type: `POST /ingest/sensor-grid` with `X-Source-Key: dev-source-key-sensor` and `{"deviceId":"S-1","reading":"98C","severity":"Critical","site":"Eilat"}`.
- **Server outage:** stop the API, send an event, open `http://localhost:5300/health` (`"pending": 1`), start the API again (`"pending": 0`, the event appears).
- Assign an event to a technician; log in as `tech1` in a second browser profile and see it live. Change status, send a message to the dispatcher, request a free event.
- Transfer an assigned event to the other technician: both technicians update immediately.
- Click **Enable notifications** (header), close the tab, create an event: a system notification appears; clicking it opens the relevant screen. (Web Push needs `localhost` or HTTPS; delivery is performed by the browser vendor's push service and needs internet access.)
- Permissions are enforced by the server: a technician token on `/api/events/{id}/assign` returns `403`; an illegal transition (e.g. `New → Closed`) returns `409`.

### Automated end-to-end check
With the stack running (section 3), this script runs ~55 checks against the real API, Agent and SignalR (source→Agent→server→dispatcher, assignment, transfer, notes, priority/close/cancel, live available-events and presence updates, permissions, state-machine rejections, history, push subscription). It needs the web dependencies installed (`npm ci` in `web`, it reuses the SignalR client from there):
```powershell
node scripts\e2e-check.js
```
Use `API_URL` / `AGENT_URL` environment variables if the services run on other ports.

### Who gets notified about what
| Happens | Dispatcher | Technician |
|---|---|---|
| New event arrives | live toast + row (browser closed: push) | – |
| Dispatcher assigns / transfers an event | – | live toast (offline: push); the previous owner is told it moved |
| Technician starts / pauses (waiting for info) / closes an event | live toast "Tom changed … to InProgress" (browser closed: push) | – |
| Technician sends a message or asks to take a free event | live toast (browser closed: push) | – |
| Dispatcher closes/cancels an event of a technician | the event leaves the active list | live update + toast (offline: push) |
| A new free event arrives / a free event gets assigned or cancelled | – | the **Available events** list changes live |
| A technician connects / disconnects (last tab closed) | the technician board flips online/offline live | – |
| Dispatcher changes the priority of an event | – | live update of the card |

Each kind of in-app notification has its own colour, icon and title so it can be recognised at a glance: 🆕 new event (blue), 📌 assignment (indigo), 🔀 moved to another technician (orange), ▶️ work started (teal), ⏸️ needs information (amber, stays until dismissed), ✅ closed (green), 🚫 cancelled (red), 💬 message from technician (purple), ✋ request to take an event (pink, stays until dismissed). Browser push notifications carry the same icon in their title.

When a window of the app is visible the push is suppressed (the live update already showed it), so nobody gets duplicates.

### What each role can do in the UI
- **Dispatcher:** sees all active events (closed/cancelled ones leave the list), marks **priority**, **assigns / transfers**, **closes** (while in progress or waiting for information) or **cancels** an event, reads the history and technician messages, sees the live online/offline technician board.
- **Technician:** sees only his own events plus the list of free ones; starts / pauses ("waiting for info") / closes his events, sends messages to the dispatcher, asks to take a free event.

### Notifications and "Enable notifications"
The notification permission and the push subscription belong to the **browser**, so they survive a page refresh. On every start of a signed-in session the app silently restores the state (🔔 *notifications on*); if the browser blocked notifications it shows 🔕 *notifications blocked*. On logout this browser's subscription is detached from the user, so the next user of the same browser does not receive the previous user's notifications (and gets his own after pressing / restoring).

### If the server is restarted
Pages stay open: the header shows *reconnecting…* and a notice appears; the connection retries with back-off (1 s … 15 s) forever, then the page reloads its data by itself. The browser's own red `net::ERR_CONNECTION_REFUSED` lines in the console during that time cannot be suppressed by a web page; the application itself logs no errors.

## 5. Implemented vs. described only
Implemented: ingestion flow with idempotency and durable outbox, source and user authentication, server-side role enforcement, assignment, transfer, status changes through the state machine with history, technician notes and claim requests, SignalR real-time for both roles, presence tracking, Web Push (VAPID + service worker), Angular UIs, EF migrations, tests.
Described in the architecture document only: offline mode (bonus question), refresh tokens, rate limiting, dead-letter queue, multi-node scale-out, transactional outbox on the server.

## 6. Configuration notes
Dev secrets (JWT key, agent/source keys, VAPID keys, SQL password) are committed in `appsettings.json` / `docker-compose.yml` **for local development only**; production values come from environment variables or a secret store. Local development runs on plain HTTP; non-Development environments redirect to HTTPS and enable HSTS (see "Security" in the architecture document).

## 7. AI tools used
See section 11 of the architecture document.
