import type { CertificationScheduleSettings } from '../domain/certificationScheduleRequest';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { notifyError, notifySuccess } from '@/shared/hooks/useToastNotification';
import type { EntityId } from '@/shared/entityId';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import {
  type CertificationCampaignPayload,
  type ExecutionMode,
  type PreviewResponse,
} from '../certificationProcessModel';
import {
  certificationProcessApi,
  type CampaignSubmissionResponse,
  type DraftOperationResponse,
  type OperationResponse,
} from '../services/certificationProcessApi';

export function useCertificationCampaignMutations() {
  const queryClient = useQueryClient();

  const invalidateCampaigns = (campaignId?: EntityId, refetchDrafts = true) =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.table }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.operational }),
      ...(campaignId ? (['edit', 'clone'] as const).map(mode =>
        queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.draft(campaignId, mode),
          refetchType: refetchDrafts ? 'active' : 'none' })
      ) : []),
    ]);

  const reconcileExecutionLaunch = () =>
    Promise.all([
      invalidateCampaigns(),
      queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.table,
        refetchType: 'all',
      }),
    ]);

  const saveDraftMutation = useMutation<
    DraftOperationResponse,
    Error,
    { payload: CertificationCampaignPayload; campaignId?: EntityId; original?: CertificationCampaignPayload; operationReason?: string; silent?: boolean }
  >({
    mutationFn: ({ payload, campaignId, original, operationReason }) =>
      certificationProcessApi.saveDraft(payload, campaignId, undefined, original, operationReason),
    onSuccess: async (data, variables) => {
      const ownerChanged = Boolean(variables.campaignId && variables.original
        && variables.original.ownerPersonId !== variables.payload.ownerPersonId);
      // La campaña puede salir del alcance activo apenas se aplica la transferencia.
      await invalidateCampaigns(data.campaign.id, !ownerChanged);
      if (!variables.silent) {
        if (data.governedTask?.applicationStatus === 'Failed') notifyError(data.message);
        else notifySuccess(data.message);
      }
    },
    onError: (err) => {
      notifyError(err.message);
    },
  });

  const cloneMutation = useMutation<
    DraftOperationResponse,
    Error,
    { campaignId: EntityId; payload: CertificationCampaignPayload; operationReason?: string; silent?: boolean }
  >({
    mutationFn: ({ campaignId, payload, operationReason }) =>
      certificationProcessApi.cloneCampaign(campaignId, payload, undefined, operationReason),
    onSuccess: async (data, variables) => {
      await invalidateCampaigns(data.campaign.id);
      if (!variables.silent) {
        if (data.governedTask?.applicationStatus === 'Failed') notifyError(data.message);
        else notifySuccess(data.message);
      }
    },
    onError: (err) => {
      notifyError(err.message);
    },
  });

  const executeMutation = useMutation<
    CampaignSubmissionResponse,
    Error,
    { payload: CertificationCampaignPayload; mode: ExecutionMode }
  >({
    mutationFn: ({ payload, mode }) =>
      certificationProcessApi.executeCampaign(payload, mode),
    onSuccess: async (data) => {
      await invalidateCampaigns(data.campaign.id);
      notifySuccess(data.message);
    },
    onError: (err) => {
      notifyError(err.message);
    },
  });

  const activateDraftMutation = useMutation<
    OperationResponse,
    Error,
    { campaignId: EntityId; payload: CertificationScheduleSettings; mode: ExecutionMode; silent?: boolean }
  >({
    mutationFn: ({ campaignId, payload, mode }) =>
      certificationProcessApi.activateDraftCampaign(campaignId, payload, mode),
    onSuccess: async (data, variables) => {
      await invalidateCampaigns(variables.campaignId);
      if (!variables.silent) notifySuccess(data.message);
    },
    onError: (err, variables) => {
      if (!variables.silent) notifyError(err.message);
    },
  });

  const previewMutation = useMutation<PreviewResponse, Error, CertificationCampaignPayload>({
    mutationFn: (payload) => certificationProcessApi.previewScope(payload),
    onSuccess: () => {
      notifySuccess('Alcance resuelto correctamente');
    },
    onError: (err) => {
      notifyError(err.message);
    },
  });

  const deleteMutation = useMutation<Record<string, unknown>, Error, { campaignId: EntityId; operationReason: string }>({
    mutationFn: ({ campaignId, operationReason }) => certificationProcessApi.deleteCampaign(campaignId, operationReason),
    onSuccess: (_data, { campaignId }) => invalidateCampaigns(campaignId),
  });

  return {
    saveDraftMutation,
    cloneMutation,
    executeMutation,
    activateDraftMutation,
    previewMutation,
    deleteMutation,
    reconcileExecutionLaunch,
    isSaving: saveDraftMutation.isPending || cloneMutation.isPending,
    isExecuting: executeMutation.isPending || activateDraftMutation.isPending,
    isPreviewing: previewMutation.isPending,
  };
}
