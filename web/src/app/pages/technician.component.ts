import { Component, OnInit, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { ActivatedRoute } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { API } from '../core/auth.service';
import { EventDto, RealtimeService } from '../core/realtime.service';

/** Technician view: shows ONLY events the server returns for this user. Buttons are UX; the server validates everything. */
@Component({
  selector: 'app-technician',
  imports: [FormsModule],
  template: `
    @if (toast()) { <div class="toast" role="alert">{{ toast() }}</div> }
    <h2>My events ({{ events().length }})</h2>
    @for (e of events(); track e.id) {
      <div class="card" [class.hl]="e.id === highlight">
        <strong>{{ e.title }}</strong> — {{ e.status }} · {{ e.priority }}
        <p>{{ e.description }} <small>{{ e.location }}</small></p>
        @if (e.status === 'Closed' || e.status === 'Cancelled') {
          <small class="done">This event is {{ e.status.toLowerCase() }}; no further actions are possible.</small>
        } @else {
          <button (click)="set(e, 'InProgress')">Start</button>
          <button (click)="set(e, 'WaitingForInfo')">Waiting for info</button>
          <button (click)="set(e, 'Closed')">Close</button>
          <div class="note">
            <input [ngModel]="draft[e.id]" (ngModelChange)="draft[e.id] = $event" placeholder="Message to dispatcher" />
            <button (click)="sendNote(e)" [disabled]="!draft[e.id]">Send</button>
          </div>
        }
      </div>
    } @empty { <p class="hint">No events are assigned to you yet. A dispatcher assigns events to technicians; they appear here immediately.
      Free events you may ask to take are listed below.</p> }

    <h2>Available events ({{ available().length }})</h2>
    @for (e of available(); track e.id) {
      <div class="card"><strong>{{ e.title }}</strong> — {{ e.priority }} <small>{{ e.location }}</small>
        <button (click)="claim(e)">Request to take</button></div>
    } @empty { <p>No free events.</p> }
    @if (error()) { <p class="err">{{ error() }}</p> }
  `,
  styles: [`
    .card { border:1px solid #ccd; border-radius:8px; padding:.8rem 1rem; margin-bottom:.8rem } button { margin-right:.4rem }
    .hl { border-color:#e0a800; background:#fff9e0 } .note { margin-top:.5rem } .note input { width:60%; padding:.35rem }
    .toast { position:fixed; top:1rem; right:1rem; background:#0a5d9a; color:#fff; padding:.8rem 1.1rem; border-radius:6px }
    .err { color:#b00020 } .done { color:#666 }
    .hint { background:#eef4fb; border:1px solid #c9dcef; padding:.7rem 1rem; border-radius:6px }
  `]
})
export class TechnicianComponent implements OnInit {
  private http = inject(HttpClient);
  private rt = inject(RealtimeService);
  private route = inject(ActivatedRoute);
  events = signal<EventDto[]>([]);
  available = signal<EventDto[]>([]);
  toast = signal('');
  error = signal('');
  draft: Record<string, string> = {};
  highlight = this.route.snapshot.queryParamMap.get('event');   // set when arriving from a push notification

  async ngOnInit() {
    this.refresh();
    this.rt.on('EventAssigned', e => {
      this.events.update(l => l.some(x => x.id === e.id) ? l.map(x => x.id === e.id ? e : x) : [e, ...l]);
      this.available.update(l => l.filter(x => x.id !== e.id));
      this.notify(`New assignment: ${e.title}`);
    });
    this.rt.on('EventTransferredAway', e => {
      this.events.update(l => l.filter(x => x.id !== e.id));
      this.notify(`Event moved to another technician: ${e.title}`);
    });
    this.rt.on('EventUpdated', e => this.events.update(l => l.map(x => x.id === e.id ? e : x)));
    await this.rt.start(() => this.refresh());
  }

  refresh() {
    this.http.get<EventDto[]>(`${API}/api/events`).subscribe(l => this.events.set(l));
    this.http.get<EventDto[]>(`${API}/api/events/available`).subscribe(l => this.available.set(l));
  }

  set(e: EventDto, status: string) {
    this.http.post<EventDto>(`${API}/api/events/${e.id}/status`, { status }).subscribe({
      next: u => { this.events.update(l => l.map(x => x.id === u.id ? u : x)); this.error.set(''); },
      error: err => this.error.set(err.error?.error ?? 'Update failed')
    });
  }

  sendNote(e: EventDto) {
    this.http.post(`${API}/api/events/${e.id}/notes`, { text: this.draft[e.id] }).subscribe({
      next: () => { this.draft[e.id] = ''; this.notify('Message sent to dispatcher'); this.error.set(''); },
      error: err => this.error.set(err.error?.error ?? 'Send failed')
    });
  }

  claim(e: EventDto) {
    this.http.post(`${API}/api/events/${e.id}/claim-request`, {}).subscribe({
      next: () => { this.notify('Request sent to dispatcher'); this.error.set(''); },
      error: err => this.error.set(err.error?.error ?? 'Request failed')
    });
  }

  private notify(msg: string) { this.toast.set(msg); setTimeout(() => this.toast.set(''), 5000); }
}
