import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type {
  ExecutionQueueItemDto,
  ExecutionQueueBulkActionResultDto,
  ExecutionQueueItemLogDto,
  QueueAction,
  QueueMetricsDto,
  WorkerControlCommandDto,
  WorkerGlobalAction,
  WorkerNodeDto,
  WorkerSettingsDto,
  RecoverOperabilityRequest,
  CloseAdministrativeRequest,
  ResolveExternalOutcomeRequest,
  ExecutionQueueRetryPlan,
  ExecutionQueueRetryResult,
  RetryExecutionQueueDescendantsRequest,
} from './workerOperations.dto';
import type { ExecutionQueueFailurePage } from '../executionQueueFailureTypes';

export interface WorkerQueueQueryParams {
  page?: number;
  pageSize?: number;
  search?: string;
  status?: string;
  queueName?: string;
  from?: string;
  to?: string;
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
}

export interface WorkerCommandQueryParams {
  page?: number;
  pageSize?: number;
  search?: string;
  status?: string;
  commandType?: string;
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
}

export interface WorkerLogQueryParams {
  page?: number;
  pageSize?: number;
  search?: string;
  executionQueueItemId?: EntityId;
  level?: string;
  status?: string;
  queueName?: string;
  from?: string;
  to?: string;
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
}

function queryPart(key: string, value: string | number | undefined): string {
  if (value === undefined || value === null || value === '') return '';
  return `&${encodeURIComponent(key)}=${encodeURIComponent(String(value))}`;
}

export const workerOperationsApi = {
  async getFailures(id: EntityId, params: {
    page?: number;
    pageSize?: number;
    includeHistorical?: boolean;
    search?: string;
  } = {}, signal?: AbortSignal): Promise<ExecutionQueueFailurePage> {
    const query = new URLSearchParams({
      page: String(params.page ?? 1),
      pageSize: String(params.pageSize ?? 20),
      includeHistorical: String(params.includeHistorical ?? false),
    });
    if (params.search?.trim()) query.set('search', params.search.trim());
    return api.raw<ExecutionQueueFailurePage>(
      `/api/executionqueue/${id}/failures?${query.toString()}`, { signal: signal }
    );
  },

  async getRetryPlan(id: EntityId, signal?: AbortSignal): Promise<ExecutionQueueRetryPlan> {
    return api.raw<ExecutionQueueRetryPlan>(`/api/executionqueue/${id}/retryplan`, { signal: signal });
  },
  async retryDescendants(id: EntityId, request: RetryExecutionQueueDescendantsRequest): Promise<ExecutionQueueRetryResult> {
    return api.post<ExecutionQueueRetryResult>(`/api/executionqueue/${id}/retrydescendants`, request);
  },
  async resolveExternalOutcome(id: EntityId, request: ResolveExternalOutcomeRequest): Promise<ExecutionQueueItemDto> {
    return api.post<ExecutionQueueItemDto>(`/api/executionqueue/${id}/resolveoutcome`, request);
  },
  async closeAdministrative(id: EntityId, request: CloseAdministrativeRequest): Promise<ExecutionQueueItemDto> {
    return api.post<ExecutionQueueItemDto>(`/api/executionqueue/${id}/closeadministrative`, request);
  },
  async recoverOperability(id: EntityId, request: RecoverOperabilityRequest): Promise<ExecutionQueueItemDto> {
    return api.post<ExecutionQueueItemDto>(`/api/executionqueue/${id}/recoveroperability`, request);
  },
  async listQueue(params: WorkerQueueQueryParams = {}, signal?: AbortSignal): Promise<PagedResult<ExecutionQueueItemDto>> {
    const page = params.page ?? 1;
    const pageSize = params.pageSize ?? 20;
    const queryString = `page=${page}&pageSize=${pageSize}`
      + queryPart('search', params.search)
      + queryPart('status', params.status)
      + queryPart('queueName', params.queueName)
      + queryPart('from', params.from)
      + queryPart('to', params.to)
      + queryPart('sortBy', params.sortBy)
      + queryPart('sortDir', params.sortDir);

    return api.raw<PagedResult<ExecutionQueueItemDto>>(`/api/executionqueue?${queryString}`, { signal: signal });
  },

  async getMetrics(signal?: AbortSignal): Promise<QueueMetricsDto> {
    return api.raw<QueueMetricsDto>('/api/executionqueue/metrics', { signal: signal });
  },

  async getSettings(signal?: AbortSignal): Promise<WorkerSettingsDto> {
    return api.raw<WorkerSettingsDto>('/api/executionqueue/settings', { signal: signal });
  },

  async listWorkers(): Promise<WorkerNodeDto[]> {
    const metrics = await this.getMetrics();
    return metrics.workers ?? [];
  },

  async listCommands(params: WorkerCommandQueryParams = {}, signal?: AbortSignal): Promise<PagedResult<WorkerControlCommandDto>> {
    const page = params.page ?? 1;
    const pageSize = params.pageSize ?? 20;
    const queryString = `page=${page}&pageSize=${pageSize}`
      + queryPart('search', params.search)
      + queryPart('status', params.status)
      + queryPart('commandType', params.commandType)
      + queryPart('sortBy', params.sortBy)
      + queryPart('sortDir', params.sortDir);

    return api.raw<PagedResult<WorkerControlCommandDto>>(`/api/executionqueue/control/commands?${queryString}`, { signal: signal });
  },

  async getItem(id: EntityId, signal?: AbortSignal): Promise<ExecutionQueueItemDto> {
    return api.raw<ExecutionQueueItemDto>(`/api/executionqueue/${id}`, { signal: signal });
  },

  async listLogs(params: WorkerLogQueryParams = {}, signal?: AbortSignal): Promise<PagedResult<ExecutionQueueItemLogDto>> {
    const page = params.page ?? 1;
    const pageSize = params.pageSize ?? 50;
    const queryString = `page=${page}&pageSize=${pageSize}`
      + queryPart('search', params.search)
      + queryPart('executionQueueItemId', params.executionQueueItemId)
      + queryPart('level', params.level)
      + queryPart('status', params.status)
      + queryPart('queueName', params.queueName)
      + queryPart('from', params.from)
      + queryPart('to', params.to)
      + queryPart('sortBy', params.sortBy)
      + queryPart('sortDir', params.sortDir);

    return api.raw<PagedResult<ExecutionQueueItemLogDto>>(`/api/executionqueue/logs?${queryString}`, { signal: signal });
  },

  async listItemLogs(id: EntityId, params: { page?: number; pageSize?: number } = {}, signal?: AbortSignal): Promise<PagedResult<ExecutionQueueItemLogDto>> {
    return this.listLogs({
      page: params.page ?? 1,
      pageSize: params.pageSize ?? 30,
      executionQueueItemId: id,
    }, signal);
  },

  async executeItemAction(id: EntityId, action: QueueAction, reason?: string): Promise<ExecutionQueueItemDto> {
    return api.post<ExecutionQueueItemDto>(
      `/api/executionqueue/${id}/${action}`,
      action === 'retry' ? { operationReason: reason ?? '' } : { comment: reason ?? '' }
    );
  },

  async executeBulkAction(
    ids: EntityId[],
    action: QueueAction,
    reason?: string,
  ): Promise<ExecutionQueueBulkActionResultDto> {
    return api.post<ExecutionQueueBulkActionResultDto>('/api/executionqueue/apply', {
      ids,
      action,
      comment: reason?.trim() ?? '',
    });
  },

  async setProcessingState(paused: boolean, reason?: string): Promise<WorkerSettingsDto | WorkerControlCommandDto> {
    const action: WorkerGlobalAction = paused ? 'pause' : 'resume';
    return this.executeControlAction(action, reason);
  },

  async executeControlAction(action: WorkerGlobalAction, reason?: string): Promise<WorkerSettingsDto | WorkerControlCommandDto> {
    const path = action === 'restart-service'
      ? '/api/executionqueue/control/restartservice'
      : `/api/executionqueue/control/${action}`;

    return api.post<WorkerSettingsDto | WorkerControlCommandDto>(path, {
      comment: reason ?? '',
    });
  },
};
