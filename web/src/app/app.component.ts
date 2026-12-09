import { Component, OnInit, signal, computed } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule, ReactiveFormsModule, FormBuilder, Validators } from '@angular/forms';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { environment } from '../environments/environment';

interface Customer {
  id: number;
  name: string;
  email: string;
}

interface Recipient {
  id: number;
  customerId: number;
  name: string;
  accountNumber: string;
}

interface Transfer {
  id: number;
  customerId: number;
  recipientId: number;
  amount: number;
  fee: number;
  total: number;
  status: string;
  createdAt: string;
}

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [CommonModule, FormsModule, ReactiveFormsModule],
  templateUrl: './app.component.html',
  styleUrl: './app.component.css'
})
export class AppComponent implements OnInit {
  customers = signal<Customer[]>([]);
  recipients = signal<Recipient[]>([]);
  transfers = signal<Transfer[]>([]);
  error = signal<string | null>(null);
  loading = signal(false);
  statusFilter = signal<string>('');

  form = this.fb.group({
    customerId: [null as number | null, Validators.required],
    recipientId: [null as number | null, Validators.required],
    amount: [null as number | null, [Validators.required, Validators.min(10), Validators.max(1000)]]
  });

  /** Client-side fee preview (API remains source of truth). */
  feePreview = computed(() => {
    const amount = this.form.get('amount')?.value;
    if (amount == null || amount < 10 || amount > 1000) return null;
    // Mirror FeeCalculator: 3%, min 2.00, round half away from zero to 2 dp
    const raw = amount * 0.03;
    const scaled = raw * 100;
    const rounded = (scaled >= 0 ? Math.floor(scaled + 0.5) : Math.ceil(scaled - 0.5)) / 100;
    const fee = Math.max(2, rounded);
    return { fee, total: amount + fee };
  });

  constructor(private http: HttpClient, private fb: FormBuilder) {}

  ngOnInit(): void {
    this.loadCustomers();
    this.form.get('customerId')?.valueChanges.subscribe(id => {
      this.recipients.set([]);
      this.transfers.set([]);
      this.form.patchValue({ recipientId: null }, { emitEvent: false });
      if (id) {
        this.loadRecipients(id);
        this.loadTransfers(id);
      }
    });
  }

  loadCustomers(): void {
    this.http.get<Customer[]>(`${environment.apiUrl}/customers`).subscribe({
      next: c => this.customers.set(c),
      error: e => this.showError(e)
    });
  }

  loadRecipients(customerId: number): void {
    this.http.get<Recipient[]>(`${environment.apiUrl}/customers/${customerId}/recipients`).subscribe({
      next: r => this.recipients.set(r),
      error: e => this.showError(e)
    });
  }

  loadTransfers(customerId: number): void {
    const status = this.statusFilter();
    let url = `${environment.apiUrl}/customers/${customerId}/transfers`;
    if (status) url += `?status=${status}`;
    this.http.get<Transfer[]>(url).subscribe({
      next: t => this.transfers.set(t),
      error: e => this.showError(e)
    });
  }

  onStatusFilterChange(value: string): void {
    this.statusFilter.set(value);
    const customerId = this.form.get('customerId')?.value;
    if (customerId) this.loadTransfers(customerId);
  }

  createTransfer(): void {
    if (this.form.invalid) return;
    this.error.set(null);
    this.loading.set(true);
    const body = {
      customerId: this.form.value.customerId,
      recipientId: this.form.value.recipientId,
      amount: this.form.value.amount
    };
    this.http.post<Transfer>(`${environment.apiUrl}/transfers`, body).subscribe({
      next: () => {
        this.loading.set(false);
        this.form.patchValue({ amount: null, recipientId: this.form.value.recipientId });
        this.loadTransfers(body.customerId!);
      },
      error: e => {
        this.loading.set(false);
        this.showError(e);
      }
    });
  }

  cancelTransfer(id: number): void {
    this.error.set(null);
    this.http.patch<Transfer>(`${environment.apiUrl}/transfers/${id}/cancel`, {}).subscribe({
      next: () => {
        const customerId = this.form.get('customerId')?.value;
        if (customerId) this.loadTransfers(customerId);
      },
      error: e => this.showError(e)
    });
  }

  private showError(e: unknown): void {
    if (e instanceof HttpErrorResponse) {
      const detail = e.error?.detail || e.error?.title || e.message;
      this.error.set(detail || `HTTP ${e.status}`);
    } else {
      this.error.set('Unexpected error');
    }
  }
}
