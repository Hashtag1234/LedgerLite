import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { AuthService } from './auth.service';

export interface ImportStatusUpdate {
  importBatchId: string;
  status: string;
  processedRows: number;
  totalRows: number;
  errorMessage: string | null;
  completedAt: string | null;
}

@Injectable({ providedIn: 'root' })
export class ImportStatusService {
  readonly latestStatus = signal<ImportStatusUpdate | null>(null);

  private readonly connection: signalR.HubConnection;
  private readonly destroyRef = inject(DestroyRef);
  private readonly authService = inject(AuthService);

  constructor() {
    this.connection = new signalR.HubConnectionBuilder()
      .withUrl('http://localhost:5265/import-status', {
        accessTokenFactory: () => this.authService.getAccessToken() ?? ''
      })
      .withAutomaticReconnect()
      .build();

    this.connection.on('ImportStatusChanged', (update: ImportStatusUpdate) => {
      console.log('[SignalR] ImportStatusChanged received:', update);
      this.latestStatus.set(update);
    });

    this.startConnection();

    this.destroyRef.onDestroy(() => {
      void this.connection.stop();
    });
  }

  private startConnection(): void {
    this.connection
      .start()
      .catch((err) => {
        console.error('SignalR connection failed', err);
      });
  }
}
