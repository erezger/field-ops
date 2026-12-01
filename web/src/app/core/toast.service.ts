import { Injectable, signal } from '@angular/core';

/**
 * Every kind of notification has its own colour, icon and title so the user can tell what happened
 * at a glance, without reading the text.
 */
export type ToastKind =
  | 'new-event' | 'assigned' | 'transferred'
  | 'started' | 'waiting' | 'closed' | 'cancelled'
  | 'message' | 'claim' | 'success' | 'error';

export interface ToastStyle { icon: string; title: string; color: string; bg: string; sticky?: boolean; }

export const TOAST_STYLES: Record<ToastKind, ToastStyle> = {
  'new-event':   { icon: '🆕', title: 'New event',            color: '#0b5cad', bg: '#e7f1fc' },
  'assigned':    { icon: '📌', title: 'New assignment',       color: '#4338ca', bg: '#ebebfd' },
  'transferred': { icon: '🔀', title: 'Event moved',          color: '#c2570c', bg: '#fdeedd' },
  'started':     { icon: '▶️', title: 'Work started',         color: '#0f766e', bg: '#e0f5f2' },
  'waiting':     { icon: '⏸️', title: 'Needs information',    color: '#a16207', bg: '#fdf3cf', sticky: true },
  'closed':      { icon: '✅', title: 'Event closed',         color: '#166534', bg: '#dff5e5' },
  'cancelled':   { icon: '🚫', title: 'Event cancelled',      color: '#991b1b', bg: '#fde4e4' },
  'message':     { icon: '💬', title: 'Message from technician', color: '#7e22ce', bg: '#f3e8fd' },
  'claim':       { icon: '✋', title: 'Request to take event', color: '#be185d', bg: '#fde7f1', sticky: true },
  'success':     { icon: '✔️', title: 'Done',                 color: '#374151', bg: '#eef0f3' },
  'error':       { icon: '⚠️', title: 'Error',                color: '#b00020', bg: '#fdeaea' }
};

export interface Toast { id: number; kind: ToastKind; style: ToastStyle; text: string; detail?: string; }

@Injectable({ providedIn: 'root' })
export class ToastService {
  toasts = signal<Toast[]>([]);
  private next = 1;

  /** Normal toasts disappear after 6 s; "needs attention" ones (waiting for info, claim request) stay until closed. */
  show(kind: ToastKind, text: string, detail?: string) {
    const style = TOAST_STYLES[kind];
    const t: Toast = { id: this.next++, kind, style, text, detail };
    this.toasts.update(l => [t, ...l].slice(0, 5));
    if (!style.sticky) setTimeout(() => this.dismiss(t.id), 6000);
  }

  dismiss(id: number) { this.toasts.update(l => l.filter(t => t.id !== id)); }
}
