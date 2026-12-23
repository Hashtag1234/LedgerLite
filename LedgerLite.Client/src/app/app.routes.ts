import { Routes } from '@angular/router';
import { accountSelectionGuard } from './core/guards/account-selection.guard';
import { authGuard } from './core/guards/auth.guard';

export const routes: Routes = [
  {
    path: '',
    redirectTo: 'dashboard',
    pathMatch: 'full'
  },
  {
    path: 'dashboard',
    loadComponent: () =>
      import('./features/dashboard/dashboard.component').then(m => m.DashboardComponent),
    canActivate: [authGuard, accountSelectionGuard]
  },
  {
    path: 'transactions',
    loadComponent: () =>
      import('./features/transactions/transaction-shell.component').then(m => m.TransactionShellComponent),
    canActivate: [authGuard, accountSelectionGuard]
  },
  {
    path: 'accounts',
    loadComponent: () =>
      import('./features/accounts/account-creation.component').then(m => m.AccountCreationComponent),
    canActivate: [authGuard]
  },
  {
    path: 'login',
    loadComponent: () =>
      import('./features/auth/login.component').then(m => m.LoginComponent)
  },
  {
    path: 'register',
    loadComponent: () =>
      import('./features/auth/register.component').then(m => m.RegisterComponent)
  },

  {
    path: '**',
    redirectTo: 'dashboard'
  }
];
