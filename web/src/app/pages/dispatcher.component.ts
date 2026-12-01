import { Component, OnInit, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { ActivatedRoute } from '@angular/router';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { API } from '../core/auth.service';
import { EventDto, NoteDto, RealtimeService } from '../core/realtime.service';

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
      <thead><tr><th>Time</th><th>Title</th><th>Source</th><th>Priority</th><th>Status</th><th>Technician</th><th></th></tr></thead>
      <tbody>
        @for (e of events(); track e.id) {
          <tr [class.fresh]="fresh().has(e.id)">
            <td>{{ e.createdAtUtc | date:'HH:mm:ss' }}</td>
            <td>{{ e.title }}<br><small>{{ e.location }}</small></td>
            <td>{{ e.source }}</td>
            <td>{{ e.priority }}</td>
            <td>{{ e.status }}</td>
            <td>
              <small>{{ nameOf(e.assignedTechnicianId) }}</small><br>
              <select [ngModel]="choice[e.id]" (ngModelChange)="choice[e.id] = $event">
                <option value="">— technician —</option>
                @for (t of technicians(); track t.id) { <option [value]="t.id">{{ t.displayName }}{{ t.online ? '' : ' (offline)' }}</option> }
              </select>
              @if (e.assignedTechnicianId) {
                <button (click)="act(e, 'transfer')" [disabled]="!choice[e.id] || choice[e.id] === e.assignedTechnicianId">Transfer</button>
              } @else {
                <button (click)="act(e, 'assign')" [disabled]="!choice[e.id]">Assign</button>
              }
            </td>
            <td><button (click)="showHistory(e)">History</button></td>
          </tr>
        }
      </tbody>
    </table>

    @if (events().length === 0) {
      <p class="hint">No active events. In the real system events arrive from <strong>external sources</strong> (sensors, other systems,
        manual reports) through the Agent. Use the simulator below to play such a source.</p>
    }

    @if (simulator()) {
      <section class="sim">
        <h3>Event simulator <small>(demo tool – plays an external source; the event goes through the real Agent)</small></h3>
        <div class="row">
          <label>Source
            <select [(ngModel)]="sim.source">
              <option value="manual-report">manual-report (free text report)</option>
              <option value="sensor-grid">sensor-grid (device alert)</option>
            </select>
          </label>
          @if (sim.source === 'sensor-grid') {
            <label>Device id <input [(ngModel)]="sim.deviceId" placeholder="e.g. S-42" /></label>
            <label>Reading <input [(ngModel)]="sim.reading" placeholder="e.g. 98C" /></label>
          } @else {
            <label>Title <input [(ngModel)]="sim.title" placeholder="e.g. Pump failure" /></label>
            <label>Description <input [(ngModel)]="sim.description" /></label>
          }
          <label>Location <input [(ngModel)]="sim.location" placeholder="e.g. Haifa" /></label>
          <label>Priority
            <select [(ngModel)]="sim.priority">
              @for (p of priorities; track p) { <option [value]="p">{{ p }}</option> }
            </select>
          </label>
          <button (click)="simulate()">Send via Agent</button>
          <button (click)="sample()">Fill sample</button>
        </div>
        @if (simMessage()) { <p [class.err]="simFailed()" [class.ok]="!simFailed()">{{ simMessage() }}</p> }
      </section>
    }

    @if (history(); as h) {
      <h3>History</h3>
      <ul>@for (i of h; track i.atUtc) { <li>{{ i.atUtc | date:'HH:mm:ss' }} — {{ i.from ?? '∅' }} → {{ i.to }} by {{ i.actorName }} {{ i.note ? '(' + i.note + ')' : '' }}</li> }</ul>
      <h3>Technician messages</h3>
      <ul>@for (n of notes(); track n.id) { <li>{{ n.atUtc | date:'HH:mm:ss' }} — {{ n.authorName }}: {{ n.text }}</li> } @empty { <li>none</li> }</ul>
    }
    @if (error()) { <p class="err">{{ error() }}</p> }
  `,
  styles: [`
    table { width:100%; border-collapse:collapse } th,td { text-align:left; padding:.45rem; border-bottom:1px solid #e3e3ea }
    .fresh { background:#fff6d6 }
    .toast { position:fixed; top:1rem; right:1rem; background:#0a7d32; color:#fff; padding:.8rem 1.1rem; border-radius:6px; box-shadow:0 2px 8px #0004 }
    .board { display:flex; gap:1rem; flex-wrap:wrap } .tech { border:1px solid #ccd; padding:.6rem .9rem; border-radius:6px; display:flex; flex-direction:column }
    .dot { display:inline-block; width:.65rem; height:.65rem; border-radius:50%; background:#999; margin-right:.4rem } .dot.on { background:#1db954 }
    .err { color:#b00020 } .ok { color:#0a7d32 }
    .hint { background:#eef4fb; border:1px solid #c9dcef; padding:.7rem 1rem; border-radius:6px }
    .sim { margin-top:1.5rem; border:1px dashed #9aa; border-radius:8px; padding:.5rem 1rem 1rem }
    .row { display:flex; gap:.75rem; flex-wrap:wrap; align-items:flex-end } .row label { display:flex; flex-direction:column; font-size:.85rem }
    .row input, .row select { padding:.35rem }
  `]
})
export class DispatcherComponent implements OnInit {
  private http = inject(HttpClient);
  private rt = inject(RealtimeService);
  private route = inject(ActivatedRoute);
  events = signal<EventDto[]>([]);
  technicians = signal<Technician[]>([]);
  fresh = signal(new Set<string>());
  toast = signal('');
  error = signal('');
  history = signal<HistoryItem[] | null>(null);
  notes = signal<NoteDto[]>([]);
  choice: Record<string, string> = {};

  // ---- demo event simulator (only shown when the server has DevSimulator:Enabled) ----
  simulator = signal(false);
  simMessage = signal('');
  simFailed = signal(false);
  priorities = ['Low', 'Normal', 'High', 'Critical'];
  sim = { source: 'manual-report', title: '', description: '', location: '', priority: 'Normal', deviceId: '', reading: '' };

  private samples = [
    { title: 'Pump failure at site 7', description: 'Pressure drop on line B', location: 'Haifa', priority: 'High' },
    { title: 'Gate stuck open - Building C', description: 'Reported by security guard', location: 'Tel Aviv', priority: 'Critical' },
    { title: 'Network cabinet door open', description: 'Alarm contact triggered', location: 'Beer Sheva', priority: 'Normal' }
  ];

  sample() {
    const s = this.samples[Math.floor(Math.random() * this.samples.length)];
    if (this.sim.source === 'sensor-grid') {
      this.sim.deviceId = 'S-' + Math.floor(10 + Math.random() * 90);
      this.sim.reading = Math.floor(70 + Math.random() * 40) + 'C';
      this.sim.location = s.location; this.sim.priority = s.priority;
    } else {
      Object.assign(this.sim, s);
    }
  }

  simulate() {
    this.http.post<{ message: string }>(`${API}/api/dev/simulate-event`, this.sim).subscribe({
      next: r => { this.simFailed.set(false); this.simMessage.set(r.message); },
      error: err => { this.simFailed.set(true); this.simMessage.set(err.error?.error ?? 'Could not send the event'); }
    });
  }

  async ngOnInit() {
    this.http.get(`${API}/api/dev/simulator`).subscribe({ next: () => this.simulator.set(true), error: () => this.simulator.set(false) });
    const target = this.route.snapshot.queryParamMap.get('event');   // arrived by clicking a push notification
    if (target) this.fresh.update(s => new Set(s).add(target));
    this.refresh();
    this.rt.on('EventCreated', e => {
      this.events.update(l => l.some(x => x.id === e.id) ? l : [e, ...l]);
      this.fresh.update(s => new Set(s).add(e.id));
      this.notify(`New event: ${e.title}`);
    });
    this.rt.on('EventUpdated', e => this.events.update(l => l.map(x => x.id === e.id ? e : x)));
    this.rt.onNote((n, e) => this.notify(n.kind === 'ClaimRequest' ? `${n.text}: ${e.title}` : `Update from ${n.authorName} on "${e.title}": ${n.text}`));
    await this.rt.start(() => this.refresh());   // after a reconnect, re-sync via REST so nothing is missed
  }

  refresh() {
    this.http.get<EventDto[]>(`${API}/api/events`).subscribe(l => this.events.set(l));
    this.http.get<Technician[]>(`${API}/api/technicians`).subscribe(l => this.technicians.set(l));
  }

  countFor(id: string) { return this.events().filter(e => e.assignedTechnicianId === id).length; }
  nameOf(id?: string | null) { return id ? (this.technicians().find(t => t.id === id)?.displayName ?? '') : 'unassigned'; }

  act(e: EventDto, kind: 'assign' | 'transfer') {
    this.http.post<EventDto>(`${API}/api/events/${e.id}/${kind}`, { technicianId: this.choice[e.id] }).subscribe({
      next: u => { this.events.update(l => l.map(x => x.id === u.id ? u : x)); this.error.set(''); this.choice[e.id] = ''; },
      error: err => this.error.set(err.error?.error ?? `${kind} failed`)
    });
  }

  showHistory(e: EventDto) {
    this.http.get<HistoryItem[]>(`${API}/api/events/${e.id}/history`).subscribe(h => this.history.set(h));
    this.http.get<NoteDto[]>(`${API}/api/events/${e.id}/notes`).subscribe(n => this.notes.set(n));
  }

  private notify(msg: string) {
    this.toast.set(msg);
    document.title = '● ' + msg;
    setTimeout(() => { this.toast.set(''); document.title = 'FieldOps'; }, 5000);
  }
}
