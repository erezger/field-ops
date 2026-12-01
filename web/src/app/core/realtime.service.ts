import { Injectable, signal, inject } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { API, AuthService } from './auth.service';

export interface EventDto {
  id: string; title: string; description: string; source: string; location?: string;
  priority: string; status: string; assignedTechnicianId?: string | null; createdAtUtc: string;
}

export interface NoteDto { id: string; eventId: string; kind: 'Note' | 'ClaimRequest'; authorName: string; text: string; atUtc: string; }

/**
 * Live channel for a CONNECTED user (SignalR/WebSocket). Components subscribe with on().
 * Automatic reconnect is enabled; on reconnect the page re-fetches state via REST, so nothing is missed.
 * Offline/closed-browser delivery is a different mechanism (Web Push) - see PushService.
 */
@Injectable({ providedIn: 'root' })
export class RealtimeService {
  private auth = inject(AuthService);
  private hub?: signalR.HubConnection;
  connected = signal(false);

  async start(onReconnected?: () => void) {
    if (this.hub) return;
    this.hub = new signalR.HubConnectionBuilder()
      .withUrl(`${API}/hubs/events`, { accessTokenFactory: () => this.auth.token() ?? '' })
      .withAutomaticReconnect()
      .build();
    for (const [name, cb] of this.handlers) this.hub.on(name, cb);
    this.hub.onreconnecting(() => this.connected.set(false));
    this.hub.onreconnected(() => { this.connected.set(true); onReconnected?.(); });
    this.hub.onclose(() => this.connected.set(false));
    await this.hub.start();
    this.connected.set(true);
  }

  /** Handlers are kept and attached when the connection is built, so on() may be called before start(). */
  on(event: 'EventCreated' | 'EventAssigned' | 'EventUpdated' | 'EventTransferredAway', cb: (e: EventDto) => void) {
    this.handlers.push([event, cb as (...a: any[]) => void]);
    this.hub?.on(event, cb);
  }

  /** A technician started / closed / paused an event: alert for dispatchers. */
  onTechnicianStatus(cb: (e: EventDto, technicianName: string) => void) {
    this.handlers.push(['TechnicianStatusChanged', cb as (...a: any[]) => void]);
    this.hub?.on('TechnicianStatusChanged', cb);
  }

  /** Technician note or claim request, delivered to dispatchers. */
  onNote(cb: (n: NoteDto, e: EventDto) => void) {
    this.handlers.push(['NoteAdded', cb as (...a: any[]) => void]);
    this.hub?.on('NoteAdded', cb);
  }
  private handlers: [string, (...a: any[]) => void][] = [];

  async stop() { await this.hub?.stop(); this.hub = undefined; this.handlers = []; this.connected.set(false); }
}
