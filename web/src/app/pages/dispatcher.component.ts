import { Component, OnInit, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { API } from '../core/auth.service';
import { EventDto, RealtimeService } from '../core/realtime.service';

interface Technician { id: string; displayName: string; online: boolean; }
interface HistoryItem { from?: string; to: string; actorName: string; note?: string; atUtc: string; }

@Component({
  selector: 'app-dispatcher',
  imports: [DatePipe, FormsModule],
  template: `
    @if (toast()) { <div class="toast" role="alert">{{ toast() }}</div> }

    <h2>Technicians</h2>
    <div class="board">
      @for (t of technicians(); track t.id) {
        <div class="tech"><span class="dot" [class.on]="t.online"></span>{{ t.displayName }}
          <small>{{ t.online ? 'online' : 'offline' }} · {{ countFor(t.id) }} events</small></div>
      }
    </div>

    <h2>Active events ({{ events().length }})</h2>
    <table>
      <thead><tr><th>Time</th><th>Title</th><th>Source</th><th>Priority</th><th>Status</th><th>Assign</th><th></th></tr></thead>
      <tbody>
        @for (e of events(); track e.id) {
          <tr [class.fresh]="fresh().has(e.id)">
            <td>{{ e.createdAtUtc | date:'HH:mm:ss' }}</td>
            <td>{{ e.title }}<br><small>{{ e.location }}</small></td>
            <td>{{ e.source }}</td>
            <td>{{ e.priority }}</td>
            <td>{{ e.status }}</td>
            <td>
              <select [ngModel]="choice[e.id]" (ngModelChange)="choice[e.id] = $event">
                <option value="">— technician —</option>
                @for (t of technicians(); track t.id) { <option [value]="t.id">{{ t.displayName }}{{ t.online ? '' : ' (offline)' }}</option> }
              </select>
              <button (click)="assign(e)" [disabled]="!choice[e.id]">Assign</button>
            </td>
            <td><button (click)="showHistory(e)">History</button></td>
          </tr>
        }
      </tbody>
    </table>

    @if (history(); as h) {
      <h3>History</h3>
      <ul>@for (i of h; track i.atUtc) { <li>{{ i.atUtc | date:'HH:mm:ss' }} — {{ i.from ?? '∅' }} → {{ i.to }} by {{ i.actorName }} {{ i.note ? '(' + i.note + ')' : '' }}</li> }</ul>
    }
    @if (error()) { <p class="err">{{ error() }}</p> }
  `,
  styles: [`
    table { width:100%; border-collapse:collapse } th,td { text-align:left; padding:.45rem; border-bottom:1px solid #e3e3ea }
    .fresh { background:#fff6d6; transition: background 3s }
    .toast { position:fixed; top:1rem; right:1rem; background:#0a7d32; color:#fff; padding:.8rem 1.1rem; border-radius:6px; box-shadow:0 2px 8px #0004 }
    .board { display:flex; gap:1rem; flex-wrap:wrap } .tech { border:1px solid #ccd; padding:.6rem .9rem; border-radius:6px; display:flex; flex-direction:column }
    .dot { display:inline-block; width:.65rem; height:.65rem; border-radius:50%; background:#999; margin-right:.4rem } .dot.on { background:#1db954 }
    .err { color:#b00020 }
  `]
})
export class DispatcherComponent implements OnInit {
  private http = inject(HttpClient);
  private rt = inject(RealtimeService);
  events = signal<EventDto[]>([]);
  technicians = signal<Technician[]>([]);
  fresh = signal(new Set<string>());
  toast = signal('');
  error = signal('');
  history = signal<HistoryItem[] | null>(null);
  choice: Record<string, string> = {};

  async ngOnInit() {
    await this.refresh();
    this.rt.on('EventCreated', e => {
      this.events.update(l => l.some(x => x.id === e.id) ? l : [e, ...l]);
      this.fresh.update(s => new Set(s).add(e.id));
      this.notify(`New event: ${e.title}`);
    });
    this.rt.on('EventUpdated', e => this.events.update(l => l.map(x => x.id === e.id ? e : x)));
    await this.rt.start(() => this.refresh());   // after a reconnect, re-sync via REST so nothing is missed
  }

  refresh() {
    this.http.get<EventDto[]>(`${API}/api/events`).subscribe(l => this.events.set(l));
    this.http.get<Technician[]>(`${API}/api/technicians`).subscribe(l => this.technicians.set(l));
  }

  countFor(id: string) { return this.events().filter(e => e.assignedTechnicianId === id).length; }

  assign(e: EventDto) {
    this.http.post<EventDto>(`${API}/api/events/${e.id}/assign`, { technicianId: this.choice[e.id] }).subscribe({
      next: u => { this.events.update(l => l.map(x => x.id === u.id ? u : x)); this.error.set(''); },
      error: err => this.error.set(err.error?.error ?? 'Assign failed')
    });
  }

  showHistory(e: EventDto) {
    this.http.get<HistoryItem[]>(`${API}/api/events/${e.id}/history`).subscribe(h => this.history.set(h));
  }

  private notify(msg: string) {
    this.toast.set(msg);
    document.title = '● ' + msg;
    setTimeout(() => { this.toast.set(''); document.title = 'FieldOps'; }, 5000);
  }
}
