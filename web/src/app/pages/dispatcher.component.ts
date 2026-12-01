import { Component, OnInit, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { ActivatedRoute } from '@angular/router';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { API } from '../core/auth.service';
import { EventDto, NoteDto, RealtimeService } from '../core/realtime.service';
import { ToastKind, ToastService } from '../core/toast.service';

interface Technician { id: string; displayName: string; online: boolean; }
interface HistoryItem { from?: string; to: string; actorName: string; note?: string; atUtc: string; }

@Component({
  selector: 'app-dispatcher',
  imports: [DatePipe, FormsModule],
  template: `
    <h2>Technicians</h2>
    <div class="board">
      @for (t of technicians(); track t.id) {
        <div class="tech"><span class="dot" [class.on]="t.online"></span>{{ t.displayName }}
          <small>{{ t.online ? 'online' : 'offline' }} · {{ countFor(t.id) }} events</small></div>
      }
    </div>

    <div class="head">
      <h2>Active events ({{ events().length }})</h2>
      @if (simulator()) { <button class="primary" (click)="openSim()" title="Demo tool: plays an external source">+ Add test event</button> }
    </div>
    <table>
      <thead><tr><th>Time</th><th>Title</th><th>Source</th><th>Priority</th><th>Status</th><th>Technician</th><th></th></tr></thead>
      <tbody>
        @for (e of events(); track e.id) {
          <tr [class.fresh]="fresh().has(e.id)">
            <td>{{ e.createdAtUtc | date:'HH:mm:ss' }}</td>
            <td>{{ e.title }}<br><small>{{ e.location }}</small></td>
            <td>{{ e.source }}</td>
            <td>
              <select class="pri" [class]="'pri ' + e.priority.toLowerCase()" [ngModel]="e.priority" (ngModelChange)="setPriority(e, $event)" title="Mark priority">
                @for (p of priorities; track p) { <option [value]="p">{{ p }}</option> }
              </select>
            </td>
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
            <td class="acts">
              @if (e.status === 'InProgress' || e.status === 'WaitingForInfo') { <button (click)="changeStatus(e, 'Closed')" title="Close this event">Close</button> }
              <button class="danger" (click)="cancel(e)" title="Cancel this event">Cancel</button>
              <button (click)="showHistory(e)">History</button>
            </td>
          </tr>
        }
      </tbody>
    </table>

    @if (!rt.connected()) {
      <p class="hint warn">⚠️ Waiting for the server. This page updates by itself as soon as the connection is back.</p>
    } @else if (events().length === 0) {
      <p class="hint">No active events. In the real system events are not created here: they arrive automatically from
        <strong>external sources</strong> (sensors, other systems, manual reports) through the Agent.
        @if (simulator()) { To try the system, press <strong>+ Add test event</strong>. }</p>
    }

    @if (showSim()) {
      <div class="backdrop" (click)="showSim.set(false)">
        <div class="modal" (click)="$event.stopPropagation()" role="dialog" aria-modal="true">
          <h3>Add test event</h3>
          <p class="explain">
            <strong>Demo tool.</strong> In the real system nobody types events in by hand – they are reported by
            external sources (a sensor, another system, a person calling in) and received by the <em>Agent</em>.
            This form plays such a source: your event is sent <strong>through the real Agent</strong>, saved, and then
            appears in the list within a second, exactly like a real report. Technicians cannot do this.
          </p>
          <div class="form">
            <label>Source type
              <select [(ngModel)]="sim.source">
                <option value="manual-report">Manual report (free text)</option>
                <option value="sensor-grid">Sensor alert (device reading)</option>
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
          </div>
          @if (simMessage()) { <p class="err">{{ simMessage() }}</p> }
          <div class="actions">
            <button (click)="sample()">Fill sample</button>
            <span class="spacer"></span>
            <button (click)="showSim.set(false)">Cancel</button>
            <button class="primary" (click)="simulate()">Send via Agent</button>
          </div>
        </div>
      </div>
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
    .board { display:flex; gap:1rem; flex-wrap:wrap } .tech { border:1px solid #ccd; padding:.6rem .9rem; border-radius:6px; display:flex; flex-direction:column }
    .dot { display:inline-block; width:.65rem; height:.65rem; border-radius:50%; background:#999; margin-right:.4rem } .dot.on { background:#1db954 }
    .err { color:#b00020 } .ok { color:#0a7d32 }
    .acts button { margin-right:.25rem } .danger { color:#991b1b }
    .pri { padding:.2rem .3rem; border-radius:4px; border:1px solid #bbb } .pri.critical { background:#fde4e4; border-color:#e49a9a } .pri.high { background:#fdeedd; border-color:#e3b27e }
    .hint.warn { background:#fff6d6; border-color:#e8d48a }
    .hint { background:#eef4fb; border:1px solid #c9dcef; padding:.7rem 1rem; border-radius:6px }
    .head { display:flex; align-items:center; justify-content:space-between }
    .primary { background:#12324a; color:#fff; border:0; padding:.5rem .9rem; border-radius:5px; cursor:pointer }
    .backdrop { position:fixed; inset:0; background:#0007; display:flex; align-items:center; justify-content:center; z-index:10 }
    .modal { background:#fff; border-radius:10px; padding:1.25rem 1.5rem; width:min(560px,92vw); max-height:90vh; overflow:auto }
    .explain { background:#eef4fb; border:1px solid #c9dcef; padding:.6rem .8rem; border-radius:6px; font-size:.9rem; line-height:1.4 }
    .form { display:grid; grid-template-columns:1fr 1fr; gap:.7rem } .form label { display:flex; flex-direction:column; font-size:.85rem }
    .form input, .form select { padding:.4rem }
    .actions { display:flex; gap:.5rem; margin-top:1rem } .spacer { flex:1 }
  `]
})
export class DispatcherComponent implements OnInit {
  private http = inject(HttpClient);
  protected rt = inject(RealtimeService);
  private route = inject(ActivatedRoute);
  events = signal<EventDto[]>([]);
  technicians = signal<Technician[]>([]);
  fresh = signal(new Set<string>());
  private toasts = inject(ToastService);
  error = signal('');
  history = signal<HistoryItem[] | null>(null);
  notes = signal<NoteDto[]>([]);
  choice: Record<string, string> = {};

  // ---- demo event simulator (only shown when the server has DevSimulator:Enabled) ----
  simulator = signal(false);
  showSim = signal(false);
  simMessage = signal('');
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

  openSim() { this.simMessage.set(''); this.showSim.set(true); }

  simulate() {
    this.http.post<{ message: string }>(`${API}/api/dev/simulate-event`, this.sim).subscribe({
      next: () => { this.showSim.set(false); this.toasts.show('success','Test event sent through the Agent','It will appear in the list in a moment'); },
      error: err => this.simMessage.set(err.error?.error ?? 'Could not send the event')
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
      this.toasts.show('new-event', e.title, `${e.priority} priority · from ${e.source}${e.location ? ' · ' + e.location : ''}`);
      this.flashTitle(`New event: ${e.title}`);
    });
    // Closed / cancelled events leave the ACTIVE list; everything else is updated in place
    this.rt.on('EventUpdated', e => this.events.update(l =>
      e.status === 'Closed' || e.status === 'Cancelled' ? l.filter(x => x.id !== e.id) : l.map(x => x.id === e.id ? e : x)));
    this.rt.onPresence((id, online) => this.technicians.update(l => l.map(t => t.id === id ? { ...t, online } : t)));
    this.rt.onTechnicianStatus((e, tech) => {
      const kind = ({ InProgress: 'started', WaitingForInfo: 'waiting', Closed: 'closed', Cancelled: 'cancelled' } as Record<string, ToastKind>)[e.status] ?? 'success';
      const verb = ({ InProgress: 'started working on', WaitingForInfo: 'needs more information about', Closed: 'closed', Cancelled: 'cancelled' } as Record<string, string>)[e.status] ?? 'updated';
      this.toasts.show(kind, `${tech} ${verb} "${e.title}"`);
      if (kind === 'waiting') this.flashTitle(`${tech} needs information`);
    });
    this.rt.onNote((n, e) => {
      if (n.kind === 'ClaimRequest') { this.toasts.show('claim', `${n.authorName} asks to take "${e.title}"`, 'Assign it to accept the request'); this.flashTitle('Request to take an event'); }
      else { this.toasts.show('message', `"${e.title}"`, `${n.authorName}: ${n.text}`); this.flashTitle(`Message from ${n.authorName}`); }
    });
    this.rt.start(() => this.refresh());   // after a reconnect, re-sync via REST so nothing is missed
  }

  refresh() {
    // Failures are expected while the server restarts: the page retries when the live connection returns.
    this.http.get<EventDto[]>(`${API}/api/events`).subscribe({ next: l => this.events.set(l), error: () => {} });
    this.http.get<Technician[]>(`${API}/api/technicians`).subscribe({ next: l => this.technicians.set(l), error: () => {} });
  }

  countFor(id: string) { return this.events().filter(e => e.assignedTechnicianId === id).length; }
  nameOf(id?: string | null) { return id ? (this.technicians().find(t => t.id === id)?.displayName ?? '') : 'unassigned'; }

  act(e: EventDto, kind: 'assign' | 'transfer') {
    this.http.post<EventDto>(`${API}/api/events/${e.id}/${kind}`, { technicianId: this.choice[e.id] }).subscribe({
      next: u => { this.events.update(l => l.map(x => x.id === u.id ? u : x)); this.error.set(''); this.choice[e.id] = ''; },
      error: err => this.error.set(err.error?.error ?? `${kind} failed`)
    });
  }

  changeStatus(e: EventDto, status: string) {
    this.http.post<EventDto>(`${API}/api/events/${e.id}/status`, { status }).subscribe({
      next: u => { this.error.set(''); this.applyUpdate(u); },
      error: err => this.error.set(err.error?.error ?? 'Update failed')
    });
  }

  cancel(e: EventDto) {
    if (confirm(`Cancel "${e.title}"?`)) this.changeStatus(e, 'Cancelled');
  }

  setPriority(e: EventDto, priority: string) {
    this.http.post<EventDto>(`${API}/api/events/${e.id}/priority`, { priority }).subscribe({
      next: u => { this.error.set(''); this.applyUpdate(u); },
      error: err => { this.error.set(err.error?.error ?? 'Could not change priority'); this.refresh(); }
    });
  }

  private applyUpdate(u: EventDto) {
    this.events.update(l => u.status === 'Closed' || u.status === 'Cancelled' ? l.filter(x => x.id !== u.id) : l.map(x => x.id === u.id ? u : x));
  }

  showHistory(e: EventDto) {
    this.http.get<HistoryItem[]>(`${API}/api/events/${e.id}/history`).subscribe({ next: h => this.history.set(h), error: () => this.error.set('Could not load the history') });
    this.http.get<NoteDto[]>(`${API}/api/events/${e.id}/notes`).subscribe({ next: n => this.notes.set(n), error: () => {} });
  }

  /** Marks the browser tab so a dispatcher in another tab notices. */
  private flashTitle(msg: string) {
    document.title = '● ' + msg;
    setTimeout(() => (document.title = 'FieldOps'), 6000);
  }
}
