import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { notifyError, notifySuccess } from '@/shared/hooks/useToastNotification';
import type { EntityId } from '@/shared/entityId';
import {
  certificationScheduleApi,
  type CancelScheduleRequest,
  type ControlRecurrenceRequest,
  type ReprogramCampaignRequest,
  type ReprogramRecurrenceRequest,
  type ScheduleCampaignRequest,
  type ScheduleOperationResponse,
} from '../services/certificationScheduleApi';
import type { CertificationScheduleSettings } from '../domain/certificationScheduleRequest';

export function useCertificationScheduleMutations() {
  const queryClient = useQueryClient();

  const invalidateCampaigns = (campaignId: EntityId) =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.domain }),
      queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.table,
      }),
      queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.operational,
      }),
      ...(['edit', 'clone'] as const).map(mode =>
        queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.draft(campaignId, mode) })
      ),
    ]);

  const scheduleMutation = useMutation<
    ScheduleOperationResponse,
    Error,
    { campaignId: EntityId; request: ScheduleCampaignRequest; silent?: boolean }
  >({
    mutationFn: ({ campaignId, request }) =>
      certificationScheduleApi.scheduleDraftCampaign(campaignId, request),
    onSuccess: async (data, variables) => {
      await invalidateCampaigns(variables.campaignId);
      if (!variables.silent) {
        notifySuccess(data.message || 'Campaña programada correctamente.');
      }
    },
    onError: (err, variables) => {
      if (!variables.silent) notifyError(err.message);
    },
  });

  const reprogramMutation = useMutation<
    ScheduleOperationResponse,
    Error,
    { campaignId: EntityId; request: ReprogramCampaignRequest; silent?: boolean }
  >({
    mutationFn: ({ campaignId, request }) =>
      certificationScheduleApi.reprogramCampaign(campaignId, request),
    onSuccess: async (data, variables) => {
      await invalidateCampaigns(variables.campaignId);
      if (!variables.silent) {
        notifySuccess(data.message || 'Campaña reprogramada correctamente.');
      }
    },
    onError: (err, variables) => {
      if (!variables.silent) notifyError(err.message);
    },
  });

  const cancelScheduleMutation = useMutation<
    ScheduleOperationResponse,
    Error,
    { campaignId: EntityId; request: CancelScheduleRequest; silent?: boolean }
  >({
    mutationFn: ({ campaignId, request }) =>
      certificationScheduleApi.cancelScheduledCampaign(campaignId, request),
    onSuccess: async (data, variables) => {
      await invalidateCampaigns(variables.campaignId);
      if (!variables.silent) {
        notifySuccess(data.message || 'Programación cancelada.');
      }
    },
    onError: (err, variables) => {
      if (!variables.silent) notifyError(err.message);
    },
  });

  const activateRecurrenceMutation = useMutation<
    ScheduleOperationResponse,
    Error,
    { campaignId: EntityId; settings: CertificationScheduleSettings; silent?: boolean }
  >({
    mutationFn: ({ campaignId, settings }) =>
      certificationScheduleApi.activateDraftRecurrence(campaignId, settings),
    onSuccess: async (data, variables) => {
      await invalidateCampaigns(variables.campaignId);
      if (!variables.silent) {
        notifySuccess(data.message || 'Recurrencia activada correctamente.');
      }
    },
    onError: (err, variables) => {
      if (!variables.silent) notifyError(err.message);
    },
  });

  const reprogramRecurrenceMutation = useMutation<
    ScheduleOperationResponse,
    Error,
    { campaignId: EntityId; request: ReprogramRecurrenceRequest; silent?: boolean }
  >({
    mutationFn: ({ campaignId, request }) =>
      certificationScheduleApi.reprogramRecurrence(campaignId, request),
    onSuccess: async (data, variables) => {
      await invalidateCampaigns(variables.campaignId);
      if (!variables.silent) {
        notifySuccess(data.message || 'Recurrencia reprogramada correctamente.');
      }
    },
    onError: (err, variables) => {
      if (!variables.silent) notifyError(err.message);
    },
  });

  const controlRecurrenceMutation = useMutation<
    ScheduleOperationResponse,
    Error,
    { campaignId: EntityId; request: ControlRecurrenceRequest; silent?: boolean }
  >({
    mutationFn: ({ campaignId, request }) =>
      certificationScheduleApi.controlRecurrence(campaignId, request),
    onSuccess: async (data, variables) => {
      await invalidateCampaigns(variables.campaignId);
      if (!variables.silent) {
        notifySuccess(data.message || 'Estado de recurrencia actualizado.');
      }
    },
    onError: (err, variables) => {
      if (!variables.silent) notifyError(err.message);
    },
  });

  return {
    scheduleMutation,
    reprogramMutation,
    cancelScheduleMutation,
    activateRecurrenceMutation,
    reprogramRecurrenceMutation,
    controlRecurrenceMutation,
    isProcessing:
      scheduleMutation.isPending ||
      reprogramMutation.isPending ||
      cancelScheduleMutation.isPending ||
      activateRecurrenceMutation.isPending ||
      reprogramRecurrenceMutation.isPending ||
      controlRecurrenceMutation.isPending,
  };
}
