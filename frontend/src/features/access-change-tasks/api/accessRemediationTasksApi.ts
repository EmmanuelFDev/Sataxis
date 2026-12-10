import type { ApprovalDecisionTarget } from '@/shared/governed-operations/approvalFlow';
import { api } from '@/services/api';
import type { ManualBusinessActionTaskReceipt, AccessRemediationRequestResult } from '@/shared/governed-operations/manualBusinessActionReceipt';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { EntityId } from '@/shared/entityId';
import type { OperationReasonPolicy } from '@/shared/governed-operations/confirmOperationReason';
import type { ApprovalPreview } from '@/shared/governed-operations/approvalPreview';

type AccessRemediationCreationPreview = OperationReasonPolicy & { approvalPreview?: ApprovalPreview | null };
import type {
  AccessRemediationEventDto,
  AccessRemediationOperationalPageDto,
  AccessRemediationOperationalRowDto,
  BulkQueueResultDto,
} from './accessRemediationTasks.dto';
import type { ExecutionQueueItemDto, PagedResultDto } from '@/features/worker-operations/api/workerOperations.dto';

export interface SapRoleRecoveryRequest {
  attemptId: EntityId;
  remoteExecutionFinished: boolean;
  comment: string;
  evidenceReference: string;
}

export interface CreateAccessRemediationRequest {
  accessDeviationId: EntityId;
  certificationCampaignId: EntityId | null;
  certificationItemId: EntityId | null;
  remediationType: 'RevokeTechnicalRole' | 'RevokeTechnicalPermission' | 'GrantTechnicalRole' | 'GrantTechnicalPermission';
  recommendedAction: string;
  isAutomatic: boolean;
  justification: string;
}

export interface ListAccessRemediationTasksParams {
  page?: number;
  pageSize?: number;
  search?: string;
  status?: string;
  remediationType?: string;
  personId?: string;
  accessDeviationId?: EntityId;
  sortBy?: string;
  sortDir?: string;
}

export interface CompleteManualRemediationRequest {
  comment: string;
  resultSummary?: string;
  evidenceReference?: string;
}

export interface RegisterRemediationExceptionRequest {
  comment: string;
  expiresAt?: string;
}

export interface VerifyRemediationRequest {
  verified: boolean;
  comment: string;
}

export interface QueueRemediationRequest {
  operationReason?: string | null;
}

export const accessRemediationTasksApi = {
  async previewCreationReason(data: CreateAccessRemediationRequest): Promise<AccessRemediationCreationPreview> {
    return api.post<AccessRemediationCreationPreview>('/api/accessremediationtasks/create/reason-preview', data, { query: true });
  },
  async byDeviation(id: EntityId, signal?: AbortSignal): Promise<{ task: AccessRemediationOperationalRowDto | null; canStartNewDecision: boolean; governedTask?: ManualBusinessActionTaskReceipt | null; governedOperations?: GovernedOperationSummary[] }> {
    return api.raw(`/api/accessremediationtasks/bydeviation/${id}`, { signal: signal });
  },
  async create(data: CreateAccessRemediationRequest): Promise<AccessRemediationRequestResult> {
    return api.post<AccessRemediationRequestResult>('/api/accessremediationtasks/create', data);
  },

  async list(params: ListAccessRemediationTasksParams = {}, signal?: AbortSignal): Promise<AccessRemediationOperationalPageDto> {
    const query = new URLSearchParams();
    if (params.page) query.set('page', String(params.page));
    if (params.pageSize) query.set('pageSize', String(params.pageSize));
    if (params.search?.trim()) query.set('search', params.search.trim());
    if (params.status?.trim()) query.set('status', params.status.trim());
    if (params.remediationType?.trim()) query.set('remediationType', params.remediationType.trim());
    if (params.personId?.trim()) query.set('personId', params.personId.trim());
    if (params.accessDeviationId) query.set('accessDeviationId', params.accessDeviationId);
    if (params.sortBy) query.set('sortBy', params.sortBy);
    if (params.sortDir) query.set('sortDir', params.sortDir);

    const qs = query.toString();
    return api.raw<AccessRemediationOperationalPageDto>(
      `/api/accessremediationtasks/operationalpaged${qs ? `?${qs}` : ''}`, { signal: signal }
    );
  },

  async getById(id: EntityId, signal?: AbortSignal): Promise<AccessRemediationOperationalRowDto> {
    return api.raw<AccessRemediationOperationalRowDto>(`/api/accessremediationtasks/${id}/operational`, { signal: signal });
  },

  async assign(id: EntityId, responsibleSysUserId: EntityId, operationReason?: string | null): Promise<{ id: EntityId }> {
    return api.post<{ id: EntityId }>(`/api/accessremediationtasks/${id}/assign/${responsibleSysUserId}`,
      { operationReason: operationReason ?? null });
  },

  async approve(id: EntityId, comment?: string, workflowId?: string, expectedLevel?: number, target?: ApprovalDecisionTarget): Promise<{ id: EntityId }> {
    return api.post<{ id: EntityId }>(`/api/accessremediationtasks/${id}/approve`, {
      comment: comment ?? '',
      workflowId,
      expectedLevel,
      ...target,
    });
  },

  async reject(id: EntityId, comment: string, workflowId?: string, expectedLevel?: number, target?: ApprovalDecisionTarget): Promise<{ id: EntityId }> {
    return api.post<{ id: EntityId }>(`/api/accessremediationtasks/${id}/reject`, {
      comment,
      workflowId,
      expectedLevel,
      ...target,
    });
  },

  async recalculate(id: EntityId, comment: string): Promise<AccessRemediationOperationalRowDto> {
    return api.post<AccessRemediationOperationalRowDto>(`/api/accessremediationtasks/${id}/recalculate`, { comment });
  },

  async reopen(id: EntityId, comment: string): Promise<{ id: EntityId }> {
    return api.post<{ id: EntityId }>(`/api/accessremediationtasks/${id}/reopen`, {
      comment,
    });
  },

  async completeManual(id: EntityId, data: CompleteManualRemediationRequest): Promise<{ id: EntityId }> {
    return api.post<{ id: EntityId }>(`/api/accessremediationtasks/${id}/completemanual`, data);
  },

  async registerException(id: EntityId, data: RegisterRemediationExceptionRequest): Promise<{ id: EntityId }> {
    return api.post<{ id: EntityId }>(`/api/accessremediationtasks/${id}/exception`, data);
  },

  async verify(id: EntityId, data: VerifyRemediationRequest): Promise<{ id: EntityId }> {
    return api.post<{ id: EntityId }>(`/api/accessremediationtasks/${id}/verify`, data);
  },

  async observe(id: EntityId, comment?: string): Promise<unknown> {
    return api.post<unknown>(`/api/accessremediationtasks/${id}/observe`, {
      comment: comment ?? '',
    });
  },

  async recoverSap(id: EntityId, data: SapRoleRecoveryRequest): Promise<ExecutionQueueItemDto> {
    return api.post<ExecutionQueueItemDto>(`/api/accessremediationtasks/${id}/saprecovery`, data);
  },

  async resolveManualFailure(id: EntityId, data: { manualExecutionFinished: boolean; comment: string; evidenceReference: string }): Promise<ExecutionQueueItemDto> {
    return api.post<ExecutionQueueItemDto>(`/api/accessremediationtasks/${id}/manualfailurerecovery`, data);
  },

  async queue(id: EntityId, data: QueueRemediationRequest = {}): Promise<unknown> {
    return api.post<unknown>(`/api/accessremediationtasks/${id}/queue`, data);
  },

  async supplyOperationReason(id: EntityId, rowVersion: string, operationReason: string): Promise<unknown> {
    return api.post<unknown>(`/api/accessremediationtasks/${id}/operationreason`, { rowVersion, operationReason });
  },

  async apply(ids: EntityId[], operationReason?: string | null): Promise<BulkQueueResultDto> {
    return api.post<BulkQueueResultDto>('/api/accessremediationtasks/apply', { ids, operationReason });
  },

  async listEvents(
    id: EntityId,
    params: { page?: number; pageSize?: number } = {}, signal?: AbortSignal
  ): Promise<PagedResultDto<AccessRemediationEventDto>> {
    const page = params.page ?? 1;
    const pageSize = params.pageSize ?? 50;
    return api.raw<PagedResultDto<AccessRemediationEventDto>>(
      `/api/accessremediationtasks/${id}/events?page=${page}&pageSize=${pageSize}`, { signal: signal }
    );
  },
};
