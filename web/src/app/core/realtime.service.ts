import { Injectable, signal, inject } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { API, AuthService } from './auth.service';

export interface EventDto {
  id: string; title: string; description: string; source: string; location?: string;
  priority: string; status: string; assignedTechnicianId?: string | null; createdAtUtc: string;
}

export interface NoteDto { id: string; eventId: string; kind: 'Note' | 'ClaimRequest'; authorName: string; text: string; atUtc: string; }

type EventName = 'EventCreated' | 'EventAssigned' | 'EventUpdated' | 'EventTransferredAway' | 'AvailableEventAdded';

/**
 * Live channel for a CONNECTED user (SignalR/WebSocket). Components subscribe with on()/onXxx().
 *
 * Resilience: the connection retries forever with a capped back-off (1s, 2s, 4s ... 15s), both for the first
 * connection and after a drop - e.g. while the API is being restarted - and the page is told to re-fetch its
 * state through REST when the connection is back, so no update is missed.
 * Offline/closed-browser delivery is a different mechanism (Web Push) - see PushService.
 */
@Injectable({ providedIn: 'root' })
export class RealtimeService {
  private auth = inject(AuthService);
  private hub?: signalR.HubConnection;
  private handlers: [string, (...a: any[]) => void][] = [];
  connected = signal(false);

  /** Handlers are kept and attached when the connection is built, so on() may be called before start(). */
  on(event: EventName, cb: (e: EventDto) => void) { this.add(event, cb); }

  /** A technician came online / went offline (live technician board). */
  onPresence(cb: (userId: string, online: boolean) => void) { this.add('PresenceChanged', cb); }

  /** A free event is no longer free (assigned to someone, or cancelled). */
  onAvailableRemoved(cb: (eventId: string) => void) { this.add('AvailableEventRemoved', cb); }

  /** A technician started / closed / paused an event: alert for dispatchers. */
  onTechnicianStatus(cb: (e: EventDto, technicianName: string) => void) { this.add('TechnicianStatusChanged', cb); }

  /** Technician note or claim request, delivered to dispatchers. */
  onNote(cb: (n: NoteDto, e: EventDto) => void) { this.add('NoteAdded', cb); }

  private add(name: string, cb: (...a: any[]) => void) {
    this.handlers.push([name, cb]);
    this.hub?.on(name, cb);
  }

  /** Starts the connection in the background (does not block the caller if the server is not reachable yet). */
  start(onReconnected?: () => void) {
    if (this.hub) return;
    const hub = new signalR.HubConnectionBuilder()
      .withUrl(`${API}/hubs/events`, { accessTokenFactory: () => this.auth.token() ?? '' })
      .withAutomaticReconnect({ nextRetryDelayInMilliseconds: ctx => Math.min(15000, 1000 * 2 ** ctx.previousRetryCount) })
      // The library logs every failed retry as an error, which floods the console while the server restarts.
      // The connection state is shown in the header ("live" / "reconnecting…") instead.
      .configureLogging(signalR.LogLevel.None)
      .build();
    this.hub = hub;
    for (const [name, cb] of this.handlers) hub.on(name, cb);
    hub.onreconnecting(() => this.connected.set(false));
    hub.onreconnected(async () => { await this.ready(hub); this.connected.set(true); onReconnected?.(); });
    hub.onclose(() => this.connected.set(false));
    void this.connect(hub, onReconnected);
  }

  /** First connection: keep trying until it works or stop() is called (the API may be starting or restarting). */
  private async connect(hub: signalR.HubConnection, onReconnected?: () => void) {
    for (let attempt = 0; this.hub === hub; attempt++) {
      try {
        await hub.start();
        await this.ready(hub);
        this.connected.set(true);
        onReconnected?.();   // (re)load the state now that live updates are guaranteed to arrive - closes any gap
        return;
      } catch {
        await new Promise(r => setTimeout(r, Math.min(15000, 1000 * 2 ** attempt)));
      }
    }
  }

  /** Waits until the server has finished registering this connection (see EventsHub.Ready). */
  private async ready(hub: signalR.HubConnection) {
    try { await hub.invoke('Ready'); } catch { /* connection dropped meanwhile: the reconnect logic handles it */ }
  }

  async stop() {
    const hub = this.hub;
    this.hub = undefined;
    this.handlers = [];
    this.connected.set(false);
    try { await hub?.stop(); } catch { /* already stopped */ }
  }
}
