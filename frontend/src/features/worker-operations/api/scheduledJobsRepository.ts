import type { ScheduledJobManualExecutionResult } from '@/shared/governed-operations/manualBusinessActionReceipt';
import { api, type DeleteExecutionResult, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type {
  ScheduledJob,
  ScheduledJobCreateRequest,
  ScheduledJobRunHistory,
} from '../domain/scheduledJob.types';
import type { ScheduledQueueOverview, ScheduledQueueQuery } from '../domain/scheduledQueue.types';

export interface ScheduledJobsListOptions {
  search?: string;
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
  isEnabled?: boolean;
  status?: string;
}

export async function fetchScheduledJobs(
  page: number,
  pageSize: number,
  options?: ScheduledJobsListOptions, signal?: AbortSignal
): Promise<PagedResult<ScheduledJob>> {
  const filters: Record<string, string> = {};
  if (typeof options?.isEnabled === 'boolean') {
    filters.isEnabled = String(options.isEnabled);
  }
  if (options?.status) {
    filters.status = options.status;
  }

  return api.list<ScheduledJob>('scheduledjobs', page, pageSize, options?.search, {
    sortBy: options?.sortBy,
    sortDir: options?.sortDir,
    filters,
  }, signal);
}

export async function fetchScheduledJobById(id: EntityId, signal?: AbortSignal): Promise<ScheduledJob> {
  return api.get<ScheduledJob>('scheduledjobs', id, signal);
}

export function loadScheduledJobRecords(
  ids: readonly string[],
): Promise<readonly ScheduledJob[]> {
  return Promise.all(ids.map(item => fetchScheduledJobById(item)));
}

export async function createScheduledJob(
  payload: ScheduledJobCreateRequest,
): Promise<ScheduledJob> {
  return api.create<ScheduledJob>('scheduledjobs', payload);
}

export async function patchScheduledJob(
  id: EntityId,
  patch: unknown,
): Promise<ScheduledJob> {
  return api.raw<ScheduledJob>(`/api/scheduledjobs/${id}`, {
    method: 'PATCH',
    body: JSON.stringify(patch),
  });
}

export async function deleteScheduledJob(
  id: EntityId,
  operationReason: string | null,
): Promise<DeleteExecutionResult> {
  return api.raw<DeleteExecutionResult>(`/api/scheduledjobs/${id}`, {
    method: 'DELETE', body: JSON.stringify({ operationReason }),
  });
}

export async function runNowScheduledJob(id: EntityId, operationReason: string | null): Promise<ScheduledJobManualExecutionResult> {
  return api.post<ScheduledJobManualExecutionResult>(`/api/scheduledjobs/${id}/runnow`, { operationReason });
}

export async function toggleScheduledJob(
  id: EntityId,
  enable: boolean,
  operationReason: string | null,
): Promise<ScheduledJob> {
  return api.post<ScheduledJob>(`/api/scheduledjobs/${id}/${enable ? 'enable' : 'disable'}`, { operationReason });
}

export async function fetchScheduledQueue(query: ScheduledQueueQuery, signal?: AbortSignal): Promise<ScheduledQueueOverview> {
  const params = new URLSearchParams({ page: String(query.page), pageSize: String(query.pageSize) });
  if (query.search) params.set('search', query.search);
  if (query.filter) params.set('filter', query.filter);
  if (query.sortBy) params.set('sortBy', query.sortBy);
  if (query.sortDir) params.set('sortDir', query.sortDir);
  if (query.itemId) params.set('itemId', String(query.itemId));
  if (query.source) params.set('source', query.source);
  return api.raw<ScheduledQueueOverview>(`/api/scheduledjobs/queue?${params}`, { signal: signal });
}

export async function fetchScheduledQueueState(): Promise<{ paused: boolean }> {
  return api.raw<{ paused: boolean }>('/api/scheduledjobs/queue/state');
}

export async function toggleQueuePause(pause: boolean): Promise<unknown> {
  return api.post(`/api/scheduledjobs/queue/${pause ? 'pause' : 'resume'}`);
}

export async function fetchScheduledJobRuns(
  jobId: EntityId,
  page: number,
  pageSize: number,
  sortBy?: string,
  sortDir?: 'asc' | 'desc', signal?: AbortSignal
): Promise<ScheduledJobRunHistory> {
  const params = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  });
  if (sortBy) params.set('sortBy', sortBy);
  if (sortDir) params.set('sortDir', sortDir);
  return api.raw<ScheduledJobRunHistory>(`/api/scheduledjobs/${jobId}/runs?${params.toString()}`, { signal: signal });
}
