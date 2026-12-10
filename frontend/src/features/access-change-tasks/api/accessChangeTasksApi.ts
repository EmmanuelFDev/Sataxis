import type { ApprovalDecisionTarget } from '@/shared/governed-operations/approvalFlow';
import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { AgileExpirationExtensionResult } from './AgileExpirationExtensionResult';
import type {
  AccessChangeOperationalPageDto,
  AccessChangeTaskDto,
  ActionGovernancePolicyDto,
} from './accessChangeTasks.dto';
import type { ExecutionQueueItemLogDto, PagedResultDto } from '@/features/worker-operations/api/workerOperations.dto';

export interface ListAccessChangeTasksParams {
  page?: number;
  pageSize?: number;
  search?: string;
  status?: string;
  entityType?: string;
  sortBy?: string;
  sortDir?: string;
}

export const accessChangeTasksApi = {
  async list(params: ListAccessChangeTasksParams = {}, signal?: AbortSignal): Promise<AccessChangeOperationalPageDto> {
    const query = new URLSearchParams();
    if (params.page) query.set('page', String(params.page));
    if (params.pageSize) query.set('pageSize', String(params.pageSize));
    if (params.search?.trim()) query.set('search', params.search.trim());
    if (params.status?.trim()) query.set('status', params.status.trim());
    if (params.entityType?.trim()) query.set('entityType', params.entityType.trim());
    if (params.sortBy) query.set('sortBy', params.sortBy);
    if (params.sortDir) query.set('sortDir', params.sortDir);

    const qs = query.toString();
    return api.raw<AccessChangeOperationalPageDto>(`/api/accesschangetasks${qs ? `?${qs}` : ''}`, { signal: signal });
  },

  async getById(id: EntityId, signal?: AbortSignal): Promise<AccessChangeTaskDto> {
    return api.raw<AccessChangeTaskDto>(`/api/accesschangetasks/${id}`, { signal: signal });
  },

  async getApprovalCapability(signal?: AbortSignal): Promise<ActionGovernancePolicyDto> {
    return api.raw<ActionGovernancePolicyDto>('/api/accesschangetasks/approval-capability', { signal });
  },

  async approve(id: EntityId, comment?: string, workflowId?: string, expectedLevel?: number, target?: ApprovalDecisionTarget): Promise<AccessChangeTaskDto> {
    return api.post<AccessChangeTaskDto>(`/api/accesschangetasks/${id}/approve`, {
      comment: comment ?? '',
      workflowId,
      expectedLevel,
      ...target,
    });
  },

  async reject(id: EntityId, comment: string, workflowId?: string, expectedLevel?: number, target?: ApprovalDecisionTarget): Promise<AccessChangeTaskDto> {
    return api.post<AccessChangeTaskDto>(`/api/accesschangetasks/${id}/reject`, {
      comment,
      workflowId,
      expectedLevel,
      ...target,
    });
  },

  async applyNow(ids: EntityId[], operationReason?: string | null): Promise<AccessChangeTaskDto[]> {
    return api.post<AccessChangeTaskDto[]>('/api/accesschangetasks/apply', { ids, operationReason });
  },

  async schedule(ids: EntityId[], scheduledAt: string, operationReason?: string | null): Promise<AccessChangeTaskDto[]> {
    return api.post<AccessChangeTaskDto[]>('/api/accesschangetasks/schedule', {
      ids,
      scheduledAt,
      operationReason,
    });
  },

  async revert(id: EntityId, operationReason?: string | null): Promise<AccessChangeTaskDto> {
    return api.post<AccessChangeTaskDto>(`/api/accesschangetasks/${id}/revert`, { operationReason: operationReason ?? null });
  },

  async validateRetryApplications(items: { id: EntityId; rowVersion: string }[], operationReason: string | null) {
    return api.post<{ count: number }>('/api/accesschangetasks/retryapplication/validate', { items, operationReason });
  },

  async retryApplication(id: EntityId, rowVersion: string, operationReason: string | null): Promise<AccessChangeTaskDto> {
    return api.post<AccessChangeTaskDto>(`/api/accesschangetasks/${id}/retryapplication`, { rowVersion, operationReason });
  },

  async retryDispatch(id: EntityId, operationReason?: string | null): Promise<AccessChangeTaskDto> {
    return api.post<AccessChangeTaskDto>(`/api/accesschangetasks/${id}/retrydispatch`, { operationReason: operationReason ?? null });
  },

  async extendExpiration(id: EntityId, newExpirationAt: string, reason: string | null): Promise<AgileExpirationExtensionResult> {
    return api.post<AgileExpirationExtensionResult>(`/api/accesschangetasks/${id}/extendexpiration`, {
      newExpirationAt,
      reason,
    });
  },

  async acknowledgeExpiration(id: EntityId): Promise<void> {
    return api.post<void>(`/api/accesschangetasks/${id}/acknowledgeexpiration`, {});
  },

  async listEvents(
    id: EntityId,
    params: { page?: number; pageSize?: number } = {}, signal?: AbortSignal
  ): Promise<PagedResultDto<ExecutionQueueItemLogDto>> {
    const page = params.page ?? 1;
    const pageSize = params.pageSize ?? 30;
    return api.raw<PagedResultDto<ExecutionQueueItemLogDto>>(
      `/api/executionqueue/logs?page=${page}&pageSize=${pageSize}&executionQueueItemId=${id}`, { signal: signal }
    );
  },
};
