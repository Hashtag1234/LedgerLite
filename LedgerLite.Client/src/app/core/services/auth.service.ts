import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { API_BASE } from '../config/api.config';

export interface AuthRequest {
  email: string;
  password: string;
}

export interface AuthResponse {
  accessToken: string;
  expiresAt: string;
}

interface StoredAuth {
  accessToken: string;
  expiresAt: string;
}

const TOKEN_KEY = 'ledgerlite.auth.token';
const EXPIRY_KEY = 'ledgerlite.auth.expiresAt';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly _auth = signal<StoredAuth | null>(readStoredAuth());

  readonly isAuthenticated = computed(() => {
    const auth = this._auth();
    return auth !== null && Date.parse(auth.expiresAt) > Date.now();
  });

  register(request: AuthRequest): Observable<AuthResponse> {
    return this.http
      .post<AuthResponse>(`${API_BASE}/auth/register`, request)
      .pipe(tap(response => this.storeAuth(response)));
  }

  login(request: AuthRequest): Observable<AuthResponse> {
    return this.http
      .post<AuthResponse>(`${API_BASE}/auth/login`, request)
      .pipe(tap(response => this.storeAuth(response)));
  }

  getAccessToken(): string | null {
    const auth = this._auth();
    if (!auth || Date.parse(auth.expiresAt) <= Date.now()) {
      this.clearAuth();
      return null;
    }

    return auth.accessToken;
  }

  logout(): void {
    this.clearAuth();
  }

  private storeAuth(response: AuthResponse): void {
    const auth = {
      accessToken: response.accessToken,
      expiresAt: response.expiresAt
    };

    localStorage.setItem(TOKEN_KEY, auth.accessToken);
    localStorage.setItem(EXPIRY_KEY, auth.expiresAt);
    this._auth.set(auth);
  }

  private clearAuth(): void {
    localStorage.removeItem(TOKEN_KEY);
    localStorage.removeItem(EXPIRY_KEY);
    this._auth.set(null);
  }
}

function readStoredAuth(): StoredAuth | null {
  const accessToken = localStorage.getItem(TOKEN_KEY);
  const expiresAt = localStorage.getItem(EXPIRY_KEY);

  if (!accessToken || !expiresAt || Number.isNaN(Date.parse(expiresAt))) {
    return null;
  }

  return { accessToken, expiresAt };
}
