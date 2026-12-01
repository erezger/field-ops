import { Component, inject } from '@angular/core';
import { ToastService } from './toast.service';

@Component({
  selector: 'app-toasts',
  template: `
    <div class="stack" aria-live="polite">
      @for (t of toasts.toasts(); track t.id) {
        <div class="toast" role="alert" [style.border-left-color]="t.style.color" [style.background]="t.style.bg">
          <span class="icon">{{ t.style.icon }}</span>
          <div class="body">
            <div class="title" [style.color]="t.style.color">{{ t.style.title }}</div>
            <div class="text">{{ t.text }}</div>
            @if (t.detail) { <div class="detail">{{ t.detail }}</div> }
          </div>
          <button class="x" (click)="toasts.dismiss(t.id)" aria-label="Dismiss">×</button>
        </div>
      }
    </div>
  `,
  styles: [`
    .stack { position:fixed; bottom:1rem; right:1rem; display:flex; flex-direction:column-reverse; gap:.6rem; z-index:50; width:min(360px,92vw) }
    .toast { display:flex; gap:.7rem; align-items:flex-start; padding:.7rem .8rem; border-radius:8px; border-left:6px solid;
             box-shadow:0 3px 12px #0003; animation:in .18s ease-out }
    .icon { font-size:1.4rem; line-height:1.2 } .body { flex:1; min-width:0 }
    .title { font-weight:700; font-size:.82rem; text-transform:uppercase; letter-spacing:.03em }
    .text { font-size:.95rem; color:#1f2937; word-break:break-word } .detail { font-size:.8rem; color:#4b5563; margin-top:.15rem }
    .x { background:none; border:0; font-size:1.2rem; line-height:1; cursor:pointer; color:#555 }
    @keyframes in { from { opacity:0; transform:translateX(20px) } to { opacity:1; transform:none } }
  `]
})
export class ToastContainerComponent {
  toasts = inject(ToastService);
}
