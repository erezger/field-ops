# FieldOps – Field Event Management System: Architecture

Stack: .NET 10 (ASP.NET Core, SignalR, EF Core) · SQL Server · Angular 19 · SQLite (Agent outbox).

> Scope: the required flow **source → Agent → server → DB → real-time dispatcher notification** is implemented end-to-end and verified.
> Beyond it, the following are also implemented: assignment and transfer between technicians, status changes through the state machine with history,
> dispatcher close / cancel / priority, technician notes and claim requests, live "available events" and live technician presence,
> server-side role enforcement, and Web Push for users whose browser is closed.
> Production hardening items (marked **[HARDENING]**) are described but not built.

---

## 1. System architecture

```mermaid
flowchart LR
  subgraph Sources
    S1[Sensor / external system]
    S2[Manual report]
  end
  subgraph Agent["Agent (.NET service, HTTPS)"]
    IN[Ingest endpoint<br/>per-source key] --> AD[Source adapters<br/>normalise payload]
    AD --> OB[(SQLite outbox<br/>durable queue)]
    OB --> FW[Forwarder<br/>retry + backoff]
  end
  subgraph Server["Central server (ASP.NET Core)"]
    ING[POST /api/ingest/events<br/>Agent key] --> SVC[EventService<br/>+ State Machine]
    API[REST API<br/>JWT + roles] --> SVC
    SVC --> DB[(SQL Server)]
    SVC --> RT[SignalR hub<br/>connected users]
    SVC --> PUSH["IPushNotifier<br/>Web Push (VAPID)"]
  end
  subgraph Web["Angular app"]
    D[Dispatcher UI]
    T[Technician UI]
    SW[Service worker<br/>push]
  end
  S1 & S2 -->|HTTPS + X-Source-Key| IN
  FW -->|HTTPS + X-Agent-Key, idempotent| ING
  RT -- WebSocket --> D & T
  D & T -- REST --> API
  PUSH -. Web Push .-> SW
```

## 2. Components and responsibilities

| Component | Responsibility | Explicitly NOT its responsibility |
|---|---|---|
| **Agent** | Expose an entry point to the outside world, authenticate sources, normalise payloads, never lose an accepted event, deliver to the server | Business rules, users, state, notifications |
| **Server** | Persist, state machine, authn/authz, assignment, real-time + push notification, history | Talking to sources, parsing source formats |
| **Angular app** | Two role-specific areas, live updates over SignalR, REST for commands | Security decisions (UX only – the server enforces) |
| **SQL Server** | Source of truth for events, history, users, push subscriptions | – |

**Who can create an event?** In the product design **nobody does it through the UI**: events enter only through the Agent from authenticated external sources (sensors, systems, manual reports). A *dispatcher* triages and assigns; a *technician* only handles events assigned to him. Creating events by hand is therefore not in either role.

**Demo exception (decision):** to make the system demonstrable without `curl`, a dev-only *Event simulator* lets a **dispatcher** play an external source. Reasoning: (1) dispatcher is the privileged operational role, a technician must never be able to inject events into the system he works on; (2) it does **not** bypass the architecture – `DevSimulatorController` forwards to the real Agent with the source key held server-side, so authentication, adapters, the outbox, idempotency and real-time delivery are all exercised exactly as for a real source; (3) it is a feature flag (`DevSimulator:Enabled`) that is off in production, where the endpoints answer `404`. *Alternatives rejected:* a normal "create event" form (contradicts the requirement that events come from sources and would need its own validation, audit and permission model); letting the browser call the Agent directly (would expose a source key to the client); seeding fake rows in the DB (would skip the very flow being demonstrated).

Server layering (`src/`): `Domain` (entities, state machine – no dependencies) → `Application` (use cases, ports/interfaces) → `Infrastructure` (EF Core + migrations, hashing, Web Push sender) → `Api` (controllers, SignalR, auth). Dependencies point inward; SignalR and Web Push are *adapters* behind `IRealtimeNotifier` / `IPushNotifier`.

## 3. The Agent

**Shape chosen: standalone ASP.NET Core process = HTTP ingest endpoint + SQLite outbox + background forwarder.**

- **Exposure to the outside world:** `POST /ingest/{source}` over HTTPS. Each source has its own name, API key and adapter (config). One endpoint style works for sensors, other systems and manual reports.
- **Receiving:** the event is normalised by the source's `ISourceAdapter` and written to the outbox **before** the Agent answers `202`. Acceptance therefore means "durably stored".
- **Sending:** a background forwarder drains the outbox to `POST /api/ingest/events` with `X-Agent-Key`. Failures use exponential backoff + jitter (max 60 s). 5xx/timeouts retry; 4xx (except 408/429) is treated as a poison message and dropped with an error log **[HARDENING: dead-letter table]**.
- **Delivery semantics:** at-least-once from Agent to server + idempotency on the server (unique `ExternalId`) = effectively-once.
- **Adding a new source:** (a) new type of payload → one class implementing `ISourceAdapter` + one DI line; (b) another source with an existing format → only a config entry (name + key + adapter). No other code changes.

**Alternatives considered for the Agent**

| Option | Why not (for this task) |
|---|---|
| Worker service **polling/subscribing** to each source (pull model) | Needs per-source connectivity and credentials inside the Agent; the problem statement says sources *report to* the Agent, which is a push model |
| Agent as a **message-broker consumer** (RabbitMQ/Kafka/Azure Service Bus) | Excellent durability, but adds infrastructure for tiny messages and a low volume; sources must speak the broker's protocol. Kept as the evolution path if volume or fan-in grows |
| Serverless function (Azure Function / Lambda) | No durable local buffer when the server is down without adding a queue service; harder to run in a restricted/on-prem environment |

**Agent → server transport: HTTPS REST (JSON).** Chosen because it is simple to secure (TLS + key), trivially testable with curl, passes firewalls/proxies, and the retry/idempotency logic lives in the outbox anyway. *Alternatives:* gRPC (typed, streaming – unneeded for tiny one-way messages), SignalR/WebSocket (persistent connection makes the Agent stateful toward the server; reconnect logic duplicates what the outbox already does), message broker (see above). *Trade-off:* HTTP is request/response; no back-pressure signal beyond status codes – acceptable at this volume.

**Source authentication:** pre-shared per-source key, SHA-256-hashed and compared in constant time; unknown source or key → `401`. *Production hardening [HARDENING]:* keys stored hashed in a store with rotation, mTLS or HMAC-signed bodies with timestamp (replay protection), per-source rate limiting.

## 4. Event State Machine

```mermaid
stateDiagram-v2
  [*] --> New
  New --> Assigned
  New --> Cancelled
  Assigned --> InProgress
  Assigned --> Assigned: reassign
  Assigned --> Cancelled
  InProgress --> WaitingForInfo
  WaitingForInfo --> InProgress
  InProgress --> Closed
  WaitingForInfo --> Closed: dispatcher closes
  InProgress --> Assigned: hand back / transfer
  WaitingForInfo --> Assigned
  InProgress --> Cancelled
  WaitingForInfo --> Cancelled
  Closed --> [*]
  Cancelled --> [*]
```

- Defined in code, in one place: `EventStateMachine` (pure, static, no I/O) – `src/FieldOps.Domain/Events/`.
- `FieldEvent.ChangeStatus` is the only way to mutate status; it calls `EnsureCanTransition` and records an `EventStatusHistory` row (from, to, actor id/name, UTC timestamp, note). Illegal moves throw `InvalidStateTransitionException` → HTTP **409**.
- `Closed` and `Cancelled` are terminal. An event can only be closed after work on it has started (`InProgress`, or `WaitingForInfo` – a dispatcher may close an event whose information never arrives), never straight from `New`/`Assigned`, so work cannot be closed unseen.
- 16 unit tests (`tests/FieldOps.Domain.Tests`): legal transitions, illegal transitions, terminal states, table completeness. A further 15 tests (`tests/FieldOps.Application.Tests`, in-memory fakes for the ports) cover the service layer: idempotent ingestion, push-only-when-offline, transfer, ownership checks, notes and claim requests, status-change alerts, priority, free-event notifications. `scripts/e2e-check.js` adds ~55 end-to-end checks against the running system.
- Concurrency: `RowVersion` on the event row (optimistic concurrency) so two simultaneous changes cannot both win.

## 5. Data model

```mermaid
erDiagram
  Users ||--o{ PushSubscriptions : has
  Users ||--o{ Events : "assigned to (technician)"
  Events ||--o{ EventStatusHistory : has
  Events ||--o{ EventNotes : has
  Users { guid Id PK  string Username UK  string PasswordHash  string DisplayName  string Role }
  Events { guid Id PK  guid ExternalId UK  string Title  string Description  string Source  string Location  string Priority  string Status  guid AssignedTechnicianId FK  datetime2 CreatedAtUtc  datetime2 UpdatedAtUtc  rowversion RowVersion }
  EventStatusHistory { bigint Id PK  guid EventId FK  string FromStatus  string ToStatus  guid ActorUserId  string ActorName  string Note  datetime2 AtUtc }
  EventNotes { guid Id PK  guid EventId FK  string Kind  guid AuthorUserId  string AuthorName  string Text  datetime2 AtUtc }
  PushSubscriptions { guid Id PK  guid UserId FK  string Endpoint UK  string P256dh  string Auth }
```

Notes: enums stored as strings (readable, safe against reordering). `ExternalId` unique index = idempotent ingestion enforced by the database even under concurrent deliveries. Index on `(AssignedTechnicianId, Status)` for the technician's list. Schema is managed with EF Core migrations (`src/FieldOps.Infrastructure/Persistence/Migrations`), applied on start-up in development; a production pipeline would apply them as a separate deployment step. Technician *presence* is deliberately **not** persisted (see section 6).

## 6. Real-time vs. notifications for offline users

Two separate channels with a single decision point in `EventService`.

| | Connected user (browser open) | Disconnected user (browser closed) |
|---|---|---|
| Mechanism | **SignalR / WebSocket** (`/hubs/events`) | **Web Push** (VAPID) via a service worker (`web/public/push-sw.js`) |
| Port | `IRealtimeNotifier` | `IPushNotifier` (`WebPushNotifier`; a log-only stub is used if no VAPID keys are configured) |
| Addressing | Groups: `dispatchers`, `technicians`, `user:{id}` | Stored `PushSubscription` rows per user |
| Latency | immediate, UI updates without refresh | handled by the browser's push service |

**What triggers which notification** (all decided in `EventService`, after the change is committed):

| Trigger | Live (SignalR) | Push (user offline / browser closed) |
|---|---|---|
| Event ingested | dispatchers: `EventCreated` | dispatchers |
| Assign / transfer | new technician: `EventAssigned`; previous: `EventTransferredAway`; dispatchers: `EventUpdated` | new technician if offline (and the previous one) |
| Technician changes status | dispatchers: `TechnicianStatusChanged` + `EventUpdated` | dispatchers |
| Technician note / claim request | dispatchers: `NoteAdded` | dispatchers |
| Free event appears / is assigned / is cancelled | technicians: `AvailableEventAdded` / `AvailableEventRemoved` (the *available* list; free events are visible to all technicians by design) | – |
| Technician connects / last connection closes | dispatchers: `PresenceChanged` (live technician board) | – |
| Dispatcher changes priority | dispatchers + owning technician: `EventUpdated` | – |
| Dispatcher changes status | technician and dispatchers: `EventUpdated` | assigned technician if offline |

Rationale: the brief requires that the dispatcher is alerted when a technician sends an update on an active event; a status change is such an update, so it is alerted in both channels rather than silently refreshing a table row.

- **How the server knows who is online:** `PresenceTracker` counts live SignalR connections per user (several tabs/devices supported). Online = ≥1 connection. The hub notifies dispatchers on the **transition** online→offline / offline→online only (a second browser tab or closing one of two tabs produces no event). In-memory is enough for one node; multiple nodes need a Redis backplane + shared presence (trade-off noted below).
- **Transition between the modes:** the server always **persists first, notifies second**. For an assignment it sends over SignalR and, if the technician has no connection, also pushes. For new events the dispatcher role receives both channels; the service worker **suppresses the notification when any window of the app is visible** (SignalR already updated it) and uses a `tag` so repeated pushes for the same event collapse into one. When the app reopens or SignalR reconnects, the client re-fetches state over REST, so nothing depends on any notification being delivered.
- **Subscription storage:** the browser registers `push-sw.js`, subscribes with the VAPID public key, and posts `{endpoint, p256dh, auth}` to `POST /api/push/subscribe` (implemented), stored per user in SQL Server. Endpoints returning 404/410 are deleted. The VAPID public key is served by `GET /api/push/public-key`; the private key stays on the server (dev keys in `appsettings.json` are for local use only).
- **Lifecycle:** permission and subscription live in the browser, so they survive a refresh; at every start of a signed-in session the app silently re-registers the existing subscription for the *current* user (`PushService.init`), which also moves it to the next user if the browser is shared. On logout the subscription is detached (`POST /api/push/unsubscribe`, only the owner can remove it).
- **Click-through:** `notificationclick` in the service worker opens/focuses the URL sent in the payload (e.g. `/technician?event={id}`; the page highlights that event) – implemented in `web/public/push-sw.js`.
- **Why Web Push instead of FCM/SMS/e-mail:** standard, works with the browser closed, no third-party SDK dependency or phone numbers; FCM would be the transport underneath on Chrome anyway. *Trade-off:* iOS Safari requires the PWA to be installed; push delivery is best-effort, hence the REST re-sync.

## 7. Security

| Concern | Decision |
|---|---|
| User authentication | **JWT bearer** (60 min, HS256, issuer/audience validated). Chosen over cookies: the SPA, REST and SignalR (via `access_token` query param on the WebSocket upgrade) share one mechanism, and no CSRF surface. *Trade-offs:* token revocation needs short lifetimes/refresh tokens **[HARDENING]**; token in `sessionStorage` is exposed to XSS (mitigation: strict CSP, Angular's escaping; alternative: httpOnly cookie + BFF). |
| Passwords | PBKDF2-SHA256, 210k iterations, per-user random salt, constant-time compare. Login errors are identical for unknown user / wrong password. |
| Authorization | Role policies (`Dispatcher`, `Technician`) on every endpoint, enforced **on the server**. Technicians are filtered in the query (`WHERE AssignedTechnicianId = me`), and `ChangeStatus` / `history` re-check ownership (verified: other technician → 403). The Angular guards are UX only. |
| External sources | Per-source key at the Agent (see section 3). |
| Agent → server | Dedicated `Agent` auth scheme (`X-Agent-Key`), separate from user tokens; a leaked user token cannot ingest events and vice versa. |
| Encryption in transit | TLS on every hop (sources→Agent, Agent→server, browser→server, WebSocket as `wss`, server→SQL Server with `Encrypt=True`). In local development the services run on plain HTTP for convenience; non-Development environments use HTTPS redirection + HSTS and TLS is terminated by Kestrel or a reverse proxy. |
| Secrets | Dev keys live in `appsettings.json` and are labelled DEV-ONLY; production uses environment variables / a secret store. |
| Input | Server validates ingest payloads; EF Core parameterises all SQL. |

## 8. Behaviour when a component is unavailable

| Failure | Behaviour |
|---|---|
| **Central server down** | Agent keeps accepting events (`202`), stores them in the SQLite outbox (WAL, `synchronous=FULL`), retries with backoff; on recovery they are delivered in creation order and de-duplicated by `ExternalId`. *Verified manually:* stopped the API, posted an event (`pending: 1`), restarted, `pending: 0` and the event appears. |
| **Agent down** | Sources get connection errors and must retry (documented contract of the source). Agent restart loses nothing already accepted. Run it as a service with auto-restart; run two instances behind a load balancer only with separate outboxes (idempotency makes duplicates harmless). |
| **SQL Server down** | Ingest returns 5xx → Agent keeps the event and retries; EF retry-on-failure covers short blips. |
| **SignalR connection drops / API restarts** | The client retries forever with capped back-off (1 s → 15 s), shows *reconnecting…* and a notice, and re-fetches its state over REST when the connection is back (verified by stopping and restarting the API while pages were open). Push covers users whose browser is closed. |
| **Push service unavailable** | Best-effort; the state is in the DB and visible on next load. |
| **Notification fails after save** | The event is already committed; the failure is logged. *Known gap:* no transactional outbox on the server – a crash between commit and notify loses the notification (not the event). Fix: server-side outbox + dispatcher. |

## 9. Trade-offs and technology choices

| Decision | Chosen | Alternatives considered | Why / cost |
|---|---|---|---|
| Real-time | SignalR | Raw WebSockets, SSE, polling | Built into ASP.NET Core: groups, reconnect, transport fallback. Cost: stateful connections; scale-out needs Redis backplane |
| Backend style | Layered monolith with ports/adapters | Microservices, CQRS/MediatR | Small domain, one team; boundaries kept clean so parts can be split later. Cost: single deployable |
| Persistence | EF Core + SQL Server | Dapper, event sourcing | Required by the brief; history is an explicit table rather than full event sourcing – simpler to explain and query |
| Idempotency | Agent-generated `ExternalId` + unique index | Dedupe by content hash, exactly-once broker | Cheap and DB-enforced; sources that supply their own id get end-to-end idempotency |
| Outbox | SQLite file | Files, in-memory queue, local SQL Server | Transactional, zero-install, survives crashes |
| Presence | In-memory | Redis / DB | Enough for one node; DB-persisted presence would be stale after a crash |
| UI | Plain Angular standalone components + signals | NgRx, Material | Task asks for a working flow, not polish |
| Agent keys | Config file | DB / vault | Simplicity for the exercise; hardening listed |

**Known limitations (honest list):** Web Push: the server send path, subscription storage / rebinding / removal and the permission-restoring logic are implemented and the server side is verified, but the end-to-end delivery of a system notification to a closed browser must be tried in a real browser (delivery depends on the browser/OS and on internet access to the push provider); no refresh tokens; no rate limiting; dev secrets in config; no automated browser/UI tests (state machine and service layer are unit-tested – 31 tests – and `scripts/e2e-check.js` exercises the API, Agent and SignalR; the UI was checked manually); single-node presence; no transactional outbox on the server side; "claim request" is only a message to the dispatcher (the dispatcher still decides and assigns).

## 10. Bonus – Offline support for technicians (high level)

**Local data on the client.** A PWA with a service worker (app shell cache) and **IndexedDB** (via Dexie) holding: the technician's assigned events (snapshot + `rowVersion`/`updatedAt`), their status history, and an **operation queue** (outbox) of pending commands. Each queued command has a client-generated `commandId` (GUID), the event id, the target status/note, the base version the user saw, and a client timestamp. Sensitive data at rest: only this user's events, encrypted with the Web Crypto API key kept non-extractable, cleared on logout.

**Sync on reconnect.** Triggers: `online` event, SignalR reconnect, or Background Sync. Steps: (1) replay the queue **in order** to a new idempotent endpoint (`POST /api/sync` with the `commandId`s – the server ignores commands it has already applied); (2) pull changes since the last sync token (`GET /api/events?since=…`); (3) reconcile the local snapshot. The UI shows each item as "pending / synced / rejected".

**Conflicts.** Each command carries the base version. The server re-validates against the *current* state using the same state machine:
- *No concurrent change* → applied.
- *Concurrent change but the command is still a legal transition* (e.g. dispatcher changed priority, technician moved to `InProgress`) → applied; fields are merged field-by-field since priority/assignment and status are different fields.
- *Conflict on the same thing* (event was reassigned/cancelled/closed while the technician was offline, so the transition is now illegal or the technician no longer owns it) → **server wins**: command rejected with a reason, the technician sees "this event changed – your update was not applied" with the server state, and the note text is kept so it can be re-sent as a comment. Status is never force-applied against the state machine.
- Timestamps are used for audit (`occurredAt` from the device, `receivedAt` from the server) but **not** for ordering decisions, because device clocks cannot be trusted.

What changes in the system: IndexedDB + queue + service worker on the client; `commandId` idempotency, a sync endpoint, a version/`since` mechanism and history entries flagged "applied offline at …" on the server; the dispatcher view should show "last seen" for technicians since "offline" no longer means "not working".

## 11. How I used AI tools

The brief allows AI tools, so I used one: **Claude, through Claude Code**, working next to me for the whole assignment. It scaffolded the solution, wrote most of the first drafts of the code and tests, and drafted this document. Below is what that actually looked like, including what it got wrong, because that is the part that matters.

**How we worked.** I described the assignment and the constraints (.NET is my stack, so .NET 10 and Angular; the repository had to live in my private GitHub account, separate from my work one). Claude proposed the overall design: a standalone Agent with a durable SQLite outbox, REST between the Agent and the server, SignalR for connected users and Web Push for closed browsers, JWT, and a state machine in the domain layer. I went through those proposals and kept them for the reasons written in sections 3, 4, 6 and 7. The alternatives I considered and decided against (message broker, gRPC, cookies, polling, Redis presence) are in the same sections. Then we built it in small steps, and after every step the system was **run and tested**, not just compiled.

**Where I steered it** (these are things that did not come from the first draft):
- I wanted the system to be demonstrable without `curl`. The first version had an always-visible panel for creating test events; I asked for a **button that opens a dialog** that explains what it is, and I asked Claude to decide who may use it. It chose dispatchers only, forwarding through the real Agent, and I accepted that after reading the reasoning (section 2).
- All in-app notifications looked the same. I asked for them to be told apart; they are now **colour-coded with an icon and a title per type**, and the dispatcher is also alerted when a technician starts, pauses or closes an event.
- While using the UI I noticed things that did not behave: the technician's *available events* list did not update live, a closed event stayed in the dispatcher's list, the *Enable notifications* state was lost on refresh, and there were errors in the browser console. I asked for a thorough investigation instead of a patch.
- I tried Web Push myself in Chrome, which the embedded test browser could not do, and it works.

**What was wrong in the AI's output and how it was found** (found by running things, not by reading):
1. The latest NuGet packages (v11) are not compatible with .NET 10. Pinned to 10.x.
2. The Angular page registered its SignalR handlers before the connection existed, so live events silently did not appear.
3. Dates from SQL Server came back without a time zone, so the same event showed two different times. Fixed with a UTC converter.
4. SQLite working files were accidentally committed. Removed and ignored.
5. `npm install` failed on a very long Windows path. The project moved to a short path (also noted in the README).
6. Adding a note to a closed event returned HTTP 500 because business-rule errors were not mapped. They now return 409 / 400 with a clear message.
7. The SignalR client gave up reconnecting after ~40 seconds (library default) and the pages logged unhandled HTTP errors while the API restarted. Replaced with endless back-off reconnection, a re-sync on reconnect and handled errors.
8. Comparing the UI with the brief showed gaps: the dispatcher could not close, cancel or prioritise from the UI, and the technician board showed online/offline only at page load. Both were fixed.
9. A small race: a message sent in the first milliseconds after a client connected could be missed (the server had not finished adding the connection to its groups). The client now confirms with a `Ready` call first.
10. The first schema was created with `EnsureCreated`; I moved it to EF Core migrations so schema changes are versioned.
11. The red `ws://localhost:4200` lines in the console are the Angular dev server's hot-reload socket, not the application; the browser's own `ERR_CONNECTION_REFUSED` lines while the API is down cannot be suppressed by a web page.

**What I verified myself.** I built and ran the whole system, used it in two browsers (dispatcher and technician) and checked: the required flow, the notifications for each action, a server restart with pages open, a server outage with the Agent buffering events, the permission checks, and Web Push. The unit tests (31) and the end-to-end script (`scripts/e2e-check.js`) were run on a fresh clone of the repository.

**What is still missing.** This is a home assignment, not a finished product. The things I know are not there yet (refresh tokens, rate limiting, a dead-letter queue, HTTPS in local development, automatic UI tests and a few more) are listed honestly under "Known limitations" in section 9.
