import { Component, inject, OnInit, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { JobDto } from '../../models/job';
import { ApiService } from '../../services/api.service';

@Component({
  selector: 'app-job-description',
  standalone: true,
  imports: [RouterLink],
  templateUrl: './job-description.component.html',
  styleUrl: './job-description.component.scss',
})
export class JobDescriptionComponent implements OnInit {
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);

  readonly job = signal<JobDto | null>(null);
  readonly loading = signal(true);
  readonly error = signal<string | null>(null);

  ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('linkedInJobId')?.trim() ?? '';
    if (!id) {
      this.loading.set(false);
      this.error.set('Missing LinkedIn job id.');
      return;
    }

    this.api.getJob(id).subscribe({
      next: (job) => {
        this.job.set(job);
        this.loading.set(false);
      },
      error: (err) => {
        this.loading.set(false);
        this.error.set(this.errorMessage(err, 'Could not load job description.'));
      },
    });
  }

  private errorMessage(err: unknown, fallback: string): string {
    if (err && typeof err === 'object' && 'error' in err) {
      const body = (err as { error?: { error?: string } | string }).error;
      if (typeof body === 'string' && body.trim()) return body;
      if (body && typeof body === 'object' && body.error) return body.error;
    }
    if (err && typeof err === 'object' && 'message' in err) {
      const msg = (err as { message?: string }).message;
      if (msg) return msg;
    }
    return fallback;
  }
}
