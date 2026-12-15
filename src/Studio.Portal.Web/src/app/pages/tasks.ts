import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Api, problemCode, problemMessage } from '../core/api';

interface WorkflowTask { id: string; title: string; processName: string; status: string; revision: number; createdAt: string; dueAt?: string; }
interface TasksResult { status: string; items: WorkflowTask[]; message?: string; simulated: boolean; }

/** Bandeja de Studio Workflow. Si Workflow no responde, se informa sin afectar el resto del portal. */
@Component({
  imports: [DatePipe],
  template: `
    <h1>Mis tareas</h1>
    <p class="lead">Aprobaciones pendientes en Studio Workflow.</p>
    @if (result()?.simulated) { <div class="alert warn">Datos del simulador de desarrollo (Studio Workflow aún no existe).</div> }
    @if (result()?.message) { <div class="alert mt" [class.warn]="result()?.status !== 'ok'" role="status">{{ result()?.message }}</div> }
    @if (error()) { <div class="alert error mt" role="alert">{{ error() }}</div> }
    <div class="stack mt">
      @for (t of result()?.items ?? []; track t.id) {
        <article class="card row">
          <div class="grow"><strong>{{ t.title }}</strong><div class="muted">{{ t.processName }} · recibida {{ t.createdAt | date: 'short' }}</div></div>
          <button class="btn" type="button" (click)="approve(t)">Aprobar</button>
        </article>
      } @empty { @if (result()?.status === 'ok') { <p class="muted">No tienes tareas pendientes.</p> } }
    </div>
  `,
})
export class TasksPage {
  private readonly api = inject(Api);
  readonly result = signal<TasksResult | null>(null);
  readonly error = signal('');

  constructor() { void this.load(); }

  async load(): Promise<void> {
    try { this.result.set(await this.api.get<TasksResult>('/api/v1/home/tasks')); } catch (e) { this.error.set(problemMessage(e)); }
  }

  async approve(task: WorkflowTask): Promise<void> {
    this.error.set('');
    try {
      await this.api.post(`/api/v1/home/tasks/${encodeURIComponent(task.id)}/approve`, { revision: task.revision });
    } catch (e) {
      this.error.set(problemCode(e) === 'TASK_CHANGED' ? 'La tarea cambió o fue reasignada. Se actualizó tu bandeja; revísala antes de aprobar.' : problemMessage(e));
    }
    await this.load();
  }
}
