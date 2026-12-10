import { api, ApiError } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { OperationReasonPolicy } from '@/shared/governed-operations/confirmOperationReason';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { systemLocalDateTimeToUtc, addDaysToSystemDate } from '@/services/systemTimeZone';
import type {
  CertificationCampaignExecutionPageDto,
  CertificationEvaluationDto,
  CertificationRunEventPageDto,
  CertificationCampaignRunProgressDto,
  CertificationCampaignRunResultDto,
  CertificationCampaignRunHeaderDto,
  CertificationRunCoverageQuery,
  CertificationRunCoveragePageDto,
  CertificationRunIncidentQuery,
  CertificationRunIncidentPageDto,
  CertificationRunIncidentGroupPageDto,
  CertificationRunFindingQuery,
  CertificationRunFindingPageDto,
  CertificationIncidentAccessQuery,
  CertificationIncidentAccessPageDto,
  CertificationIncidentDeviationPageDto,
  CertificationCampaignQueueResponseDto,
  CertificationRunRetryQueueResponseDto,
  ExecutionQueueItemReferenceDto,
  VerifyCertificationRunRequestDto,
  VerifyCertificationRunResponseDto,
} from '../domain/certificationExecution.types';

export interface CampaignExecutionRange {
  from: string;
  to: string;
}

export interface CertificationRemediationBatchPreview extends OperationReasonPolicy {
  taskCount: number;
  pendingReasonCount: number;
  version: string;
}

export type CertificationRunControlAction = 'pause' | 'resume' | 'cancel';
export interface CertificationRunControlRequest {
  rowVersion: string;
  reason: string;
}
export interface CertificationRunControlResponse {
  message: string;
  runId: EntityId;
  queueItemId: EntityId;
  status: string;
}

export interface CampaignExecutionFilters {
  verification?: string;
  hasDeviations?: string;
  hasIncidents?: string;
}

export const certificationExecutionsApi = {
  fetchRunFindings(runId: EntityId, query: CertificationRunFindingQuery, signal?: AbortSignal) {
    const parameters = new URLSearchParams({ page: String(query.page), pageSize: String(query.pageSize), search: query.search,
      category: query.category, criticality: query.criticality, status: query.status, grouping: query.grouping,
      sortBy: query.sortBy, sortDir: query.sortDir });
    if (query.applicationId) parameters.set('applicationId', query.applicationId);
    if (query.personId) parameters.set('personId', query.personId);
    return api.raw<CertificationRunFindingPageDto>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/findings?${parameters}`, { signal },
    );
  },
  fetchRunProgress(runId: EntityId, signal?: AbortSignal) {
    return api.raw<CertificationCampaignRunProgressDto>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/progress`, { signal },
    );
  },
  fetchRunIncidentGroups(runId: EntityId, page: number, pageSize: number, sortBy: string, sortDir: string, signal?: AbortSignal) {
    const parameters = new URLSearchParams({ page: String(page), pageSize: String(pageSize), sortBy, sortDir });
    return api.raw<CertificationRunIncidentGroupPageDto>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/incident-groups?${parameters}`, { signal },
    );
  },
  fetchRunIncidents(runId: EntityId, query: CertificationRunIncidentQuery, signal?: AbortSignal) {
    const parameters = new URLSearchParams({ page: String(query.page), pageSize: String(query.pageSize),
      search: query.search, reason: query.reason, accessFilter: query.accessFilter, sortBy: query.sortBy, sortDir: query.sortDir });
    return api.raw<CertificationRunIncidentPageDto>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/incidents?${parameters}`, { signal },
    );
  },

  fetchIncidentAccesses(runId: EntityId, rootItemId: EntityId, incidentId: string, query: CertificationIncidentAccessQuery, signal?: AbortSignal) {
    const parameters = new URLSearchParams({ rootItemId, page: String(query.page), pageSize: String(query.pageSize),
      search: query.search, resultFilter: query.resultFilter, sortBy: query.sortBy, sortDir: query.sortDir });
    return api.raw<CertificationIncidentAccessPageDto>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/incidents/${encodeURIComponent(incidentId)}/accesses?${parameters}`, { signal },
    );
  },

  fetchIncidentDeviations(runId: EntityId, rootItemId: EntityId, incidentId: string, page: number, pageSize: number, signal?: AbortSignal) {
    const parameters = new URLSearchParams({ rootItemId, page: String(page), pageSize: String(pageSize) });
    return api.raw<CertificationIncidentDeviationPageDto>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/incidents/${encodeURIComponent(incidentId)}/deviations?${parameters}`, { signal },
    );
  },

  fetchRunHeader(runId: EntityId, signal?: AbortSignal) {
    return api.raw<CertificationCampaignRunHeaderDto>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/header`, { signal },
    );
  },

  fetchRunCoverage(runId: EntityId, query: CertificationRunCoverageQuery, signal?: AbortSignal) {
    const parameters = new URLSearchParams({ dimension: query.dimension, page: String(query.page),
      pageSize: String(query.pageSize), search: query.search, sortBy: query.sortBy, sortDir: query.sortDir });
    return api.raw<CertificationRunCoveragePageDto>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/coverage?${parameters}`, { signal },
    );
  },

  fetchRunEvents(runId: EntityId, page: number, pageSize: number, signal?: AbortSignal) {
    const parameters = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
    return api.raw<CertificationRunEventPageDto>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/events?${parameters}`, { signal },
    );
  },

  async controlRun(runId: EntityId, action: CertificationRunControlAction, request: CertificationRunControlRequest) {
    return api.raw<CertificationRunControlResponse>(
      `/api/certificationworkbench/runs/${encodeURIComponent(runId)}/${action}`,
      { method: 'POST', body: JSON.stringify(request) }
    );
  },
  async fetchExecutions(
    range: CampaignExecutionRange,
    page: number,
    pageSize: number,
    ianaTimeZone: string,
    sort?: ColumnSort | null,
    search?: string,
    status?: string,
    signal?: AbortSignal,
    filters?: CampaignExecutionFilters
  ): Promise<CertificationCampaignExecutionPageDto> {
    const startedFrom = systemLocalDateTimeToUtc(`${range.from}T00:00`, ianaTimeZone);
    const nextDate = addDaysToSystemDate(`${range.to}T00:00`, 1);
    const startedToExclusive = systemLocalDateTimeToUtc(`${nextDate}T00:00`, ianaTimeZone);

    const query = new URLSearchParams({
      startedFrom,
      startedToExclusive,
      page: String(page),
      pageSize: String(pageSize),
    });

    if (sort) {
      query.set('sortBy', sort.field);
      query.set('sortDir', sort.direction);
    }

    if (search && search.trim().length > 0) {
      query.set('search', search.trim());
    }

    if (status && status !== 'all') {
      query.set('status', status.trim());
    }

    if (filters?.verification) {
      query.set('verification', filters.verification);
    }

    if (filters?.hasDeviations) {
      query.set('hasDeviations', filters.hasDeviations);
    }

    if (filters?.hasIncidents) {
      query.set('hasIncidents', filters.hasIncidents);
    }

    return api.raw<CertificationCampaignExecutionPageDto>(
      `/api/certificationcampaigns/executions?${query.toString()}`,
      { signal }
    );
  },

  async fetchCampaignRunStartedAfter(
    campaignId: EntityId,
    startedAfter: Date,
    signal?: AbortSignal
  ): Promise<CertificationCampaignExecutionPageDto['items'][number] | null> {
    const query = new URLSearchParams({ startedAfter: startedAfter.toISOString() });
    return api.raw<CertificationCampaignExecutionPageDto['items'][number] | null>(
      `/api/certificationcampaigns/${encodeURIComponent(campaignId)}/runs/latest?${query.toString()}`,
      { signal }
    );
  },

  async fetchQueueItem(
    queueItemId: EntityId,
    signal?: AbortSignal
  ): Promise<ExecutionQueueItemReferenceDto> {
    return api.raw<ExecutionQueueItemReferenceDto>(
      `/api/executionqueue/${encodeURIComponent(queueItemId)}`,
      { signal }
    );
  },

  async fetchRunDetail(
    runId: EntityId,
    signal?: AbortSignal
  ): Promise<CertificationCampaignRunResultDto> {
    return api.raw<CertificationCampaignRunResultDto>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}`,
      { signal }
    );
  },

  async fetchRunItem(runId: EntityId, itemId: string, signal?: AbortSignal): Promise<CertificationEvaluationDto | null> {
    try {
      return await api.raw<CertificationEvaluationDto>(
        `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/items/${encodeURIComponent(itemId)}`,
        { signal },
      );
    } catch (error) {
      if (error instanceof ApiError && error.status === 404) return null;
      throw error;
    }
  },

  async previewRemediationBatch(runId: EntityId, signal?: AbortSignal): Promise<CertificationRemediationBatchPreview> {
    return api.raw(`/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/remediate/preview`, { signal });
  },

  async remediateBatch(runId: EntityId, version: string, operationReason: string): Promise<CertificationRunRetryQueueResponseDto> {
    return api.post(`/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/remediate`, { version, operationReason });
  },

  async retryFailedSources(
    runId: EntityId,
    operationReason: string,
    signal?: AbortSignal
  ): Promise<CertificationRunRetryQueueResponseDto> {
    return api.raw<CertificationRunRetryQueueResponseDto>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/retryfailedsources`,
      { method: 'POST', signal, body: JSON.stringify({ operationReason }) }
    );
  },

  async verifyRun(
    runId: EntityId,
    request: VerifyCertificationRunRequestDto,
    signal?: AbortSignal
  ): Promise<VerifyCertificationRunResponseDto> {
    return api.raw<VerifyCertificationRunResponseDto>(
      `/api/certificationworkbench/runs/${encodeURIComponent(runId)}/verify`,
      {
        method: 'POST',
        signal,
        body: JSON.stringify({
          comment: request.comment?.trim() ?? '',
          rowVersion: request.rowVersion ?? '',
        }),
      }
    );
  },

  async executeCampaign(
    campaignId: EntityId,
    reason: string,
    signal?: AbortSignal
  ): Promise<CertificationCampaignQueueResponseDto> {
    return api.raw<CertificationCampaignQueueResponseDto>(
      `/api/certificationcampaigns/${encodeURIComponent(campaignId)}/execute`,
      { method: 'POST', signal, body: JSON.stringify({ reason }) }
    );
  },
};
