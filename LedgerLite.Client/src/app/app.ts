import { Component, effect, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Router, RouterOutlet, RouterLink, RouterLinkActive } from '@angular/router';
import { AccountContextService } from './core/services/account-context.service';
import { AccountService } from './core/services/account.service';
import { AuthService } from './core/services/auth.service';

@Component({
  selector: 'app-root',
  imports: [CommonModule, RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './app.html',
  styleUrls: ['./app.scss']
})
export class App {
  private readonly accountService = inject(AccountService);
  private readonly accountContext = inject(AccountContextService);
  private readonly authService = inject(AuthService);
  private readonly router = inject(Router);

  readonly accounts = this.accountService.accounts;
  readonly selectedAccountId = this.accountContext.selectedAccountId;
  readonly isAuthenticated = this.authService.isAuthenticated;

  constructor() {
    effect(() => {
      if (this.authService.isAuthenticated()) {
        this.accountService.list().subscribe();
      }
    });
  }

  onAccountChange(accountId: string): void {
    this.accountContext.select(accountId || null);
  }

  onLogout(): void {
    this.authService.logout();
    void this.router.navigate(['/login']);
  }
}
