import { Component, inject } from '@angular/core';
import { CurrencyPipe } from '@angular/common';
import { ImportStatusService } from '../../core/services/ImportStatus.service';
import { TransactionService } from '../../core/services/transaction.service';

@Component({
  selector: 'app-dashboard',
  standalone: true,
  imports: [CurrencyPipe],
  templateUrl: './dashboard.component.html',
  styleUrls: ['./dashboard.component.scss']
})
export class DashboardComponent {
  private readonly transactionService = inject(TransactionService);
  protected readonly importStatusService = inject(ImportStatusService);

  readonly totalIncome = this.transactionService.totalIncome;
  readonly totalExpenses = this.transactionService.totalExpenses;
  readonly balance = this.transactionService.balance;
}
