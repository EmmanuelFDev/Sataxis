import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import {
  projectCertificationSchedule,
  type CertificationScheduleSettings,
} from '../domain/certificationScheduleRequest';

export interface ScheduleCampaignRequest {
  startAt: string;
  reason: string;
  rowVersion: string;
}

export interface ReprogramCampaignRequest {
  startAt: string;
  reason: string;
  rowVersion: string;
}

export interface ReprogramRecurrenceRequest extends CertificationScheduleSettings {
  reason: string;
}

export interface CancelScheduleRequest {
  reason: string;
  rowVersion: string;
}

export interface ControlRecurrenceRequest {
  action: 'pause' | 'resume' | 'cancel';
  reason: string;
  rowVersion: string;
}

export interface ScheduleOperationResponse {
  message?: string;
}

export const certificationScheduleApi = {
  async scheduleDraftCampaign(
    campaignId: EntityId,
    request: ScheduleCampaignRequest,
    signal?: AbortSignal
  ): Promise<ScheduleOperationResponse> {
    return api.raw<ScheduleOperationResponse>(
      `/api/certificationworkbench/campaigns/${encodeURIComponent(campaignId)}/schedule`,
      {
        method: 'POST',
        signal,
        body: JSON.stringify({
          startAt: request.startAt,
          reason: request.reason,
          rowVersion: request.rowVersion,
        }),
      }
    );
  },

  async reprogramCampaign(
    campaignId: EntityId,
    request: ReprogramCampaignRequest,
    signal?: AbortSignal
  ): Promise<ScheduleOperationResponse> {
    return api.raw<ScheduleOperationResponse>(
      `/api/certificationworkbench/campaigns/${encodeURIComponent(campaignId)}/schedule`,
      {
        method: 'PUT',
        signal,
        body: JSON.stringify({
          ...projectCertificationSchedule({
            startAt: request.startAt,
            rowVersion: request.rowVersion,
          }),
          reason: request.reason,
        }),
      }
    );
  },

  async cancelScheduledCampaign(
    campaignId: EntityId,
    request: CancelScheduleRequest,
    signal?: AbortSignal
  ): Promise<ScheduleOperationResponse> {
    return api.raw<ScheduleOperationResponse>(
      `/api/certificationworkbench/campaigns/${encodeURIComponent(campaignId)}/cancel`,
      {
        method: 'POST',
        signal,
        body: JSON.stringify({
          reason: request.reason,
          rowVersion: request.rowVersion,
        }),
      }
    );
  },

  async activateDraftRecurrence(
    campaignId: EntityId,
    settings: CertificationScheduleSettings,
    signal?: AbortSignal
  ): Promise<ScheduleOperationResponse> {
    return api.raw<ScheduleOperationResponse>(
      `/api/certificationworkbench/campaigns/${encodeURIComponent(campaignId)}/schedule`,
      {
        method: 'POST',
        signal,
        body: JSON.stringify(projectCertificationSchedule(settings)),
      }
    );
  },

  async reprogramRecurrence(
    campaignId: EntityId,
    request: ReprogramRecurrenceRequest,
    signal?: AbortSignal
  ): Promise<ScheduleOperationResponse> {
    const { reason, ...settings } = request;
    return api.raw<ScheduleOperationResponse>(
      `/api/certificationworkbench/campaigns/${encodeURIComponent(campaignId)}/schedule`,
      {
        method: 'PUT',
        signal,
        body: JSON.stringify({
          ...projectCertificationSchedule(settings),
          reason,
        }),
      }
    );
  },

  async controlRecurrence(
    campaignId: EntityId,
    request: ControlRecurrenceRequest,
    signal?: AbortSignal
  ): Promise<ScheduleOperationResponse> {
    return api.raw<ScheduleOperationResponse>(
      `/api/certificationworkbench/campaigns/${encodeURIComponent(campaignId)}/recurrence/${request.action}`,
      {
        method: 'POST',
        signal,
        body: JSON.stringify({
          reason: request.reason,
          rowVersion: request.rowVersion,
        }),
      }
    );
  },
};
