import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../core/auth.service';

@Component({
  selector: 'app-login',
  imports: [FormsModule],
  template: `
    <form (ngSubmit)="submit()" class="card">
      <h2>Sign in</h2>
      <input name="u" [(ngModel)]="username" placeholder="Username" autocomplete="username" required />
      <input name="p" [(ngModel)]="password" type="password" placeholder="Password" autocomplete="current-password" required />
      <button type="submit">Login</button>
      @if (error()) { <p class="err">{{ error() }}</p> }
      <small>Demo: dispatcher1 / Disp&#64;12345 · tech1 / Tech&#64;12345</small>
    </form>
  `,
  styles: [`
    .card { display:flex; flex-direction:column; gap:.75rem; max-width:320px; margin:3rem auto; padding:1.5rem; border:1px solid #ccd; border-radius:8px }
    .err { color:#b00020 } input,button { padding:.55rem }
  `]
})
export class LoginComponent {
  private auth = inject(AuthService);
  private router = inject(Router);
  username = ''; password = '';
  error = signal('');

  submit() {
    this.auth.login(this.username, this.password).subscribe({
      next: r => this.router.navigateByUrl(r.role === 'Dispatcher' ? '/dispatcher' : '/technician'),
      error: () => this.error.set('Invalid username or password')
    });
  }
}
