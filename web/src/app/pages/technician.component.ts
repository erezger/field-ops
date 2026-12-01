import { Component, OnInit, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { API } from '../core/auth.service';
import { EventDto, RealtimeService } from '../core/realtime.service';

/** Technician view: shows ONLY events the server returns for this user. Status buttons are UX; the server validates. */
@Component({
  selector: 'app-technician',
  imports: [],
  template: `
    @if (toast()) { <div class="toast" role="alert">{{ toast() }}</div> }
    <h2>My events ({{ events().length }})</h2>
    @for (e of events(); track e.id) {
      <div class="card">
        <strong>{{ e.title }}</strong> — {{ e.status }} · {{ e.priority }}
        <p>{{ e.description }} <small>{{ e.location }}</small></p>
        <button (click)="set(e, 'InProgress')">Start</button>
        <button (click)="set(e, 'WaitingForInfo')">Waiting for info</button>
        <button (click)="set(e, 'Closed')">Close</button>
      </div>
    } @empty { <p>No events assigned to you.</p> }
    @if (error()) { <p class="err">{{ error() }}</p> }
  `,
  styles: [`
    .card { border:1px solid #ccd; border-radius:8px; padding:.8rem 1rem; margin-bottom:.8rem } button { margin-right:.4rem }
    .toast { position:fixed; top:1rem; right:1rem; background:#0a5d9a; color:#fff; padding:.8rem 1.1rem; border-radius:6px }
    .err { color:#b00020 }
  `]
})
export class TechnicianComponent implements OnInit {
  private http = inject(HttpClient);
  private rt = inject(RealtimeService);
  events = signal<EventDto[]>([]);
  toast = signal('');
  error = signal('');

  async ngOnInit() {
    this.refresh();
    this.rt.on('EventAssigned', e => {
      this.events.update(l => l.some(x => x.id === e.id) ? l.map(x => x.id === e.id ? e : x) : [e, ...l]);
      this.toast.set(`New assignment: ${e.title}`);
      setTimeout(() => this.toast.set(''), 5000);
    });
    this.rt.on('EventUpdated', e => this.events.update(l => l.map(x => x.id === e.id ? e : x)));
    await this.rt.start(() => this.refresh());
  }

  refresh() { this.http.get<EventDto[]>(`${API}/api/events`).subscribe(l => this.events.set(l)); }

  set(e: EventDto, status: string) {
    this.http.post<EventDto>(`${API}/api/events/${e.id}/status`, { status }).subscribe({
      next: u => { this.events.update(l => l.map(x => x.id === u.id ? u : x)); this.error.set(''); },
      error: err => this.error.set(err.error?.error ?? 'Update failed')
    });
  }
}
