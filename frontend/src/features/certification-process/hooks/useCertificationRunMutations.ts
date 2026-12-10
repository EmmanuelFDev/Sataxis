import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { notifyError, notifySuccess } from '@/shared/hooks/useToastNotification';
import type { EntityId } from '@/shared/entityId';
import type { CertificationRunRetryQueueResponseDto } from '../domain/certificationExecution.types';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';

export function useCertificationRunMutations() {
  const queryClient = useQueryClient();

  const invalidateRuns = () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: [...DOMAIN_QUERIES.dashboard.keys.domain, 'workbench'] }),
      queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.table,
      }),
      queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.table,
      }),
      queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.operational,
      }),
    ]);

  const verifyRunMutation = useMutation<
    { message?: string },
    Error,
    { runId: EntityId; comment: string; rowVersion?: string; silent?: boolean }
  >({
    mutationFn: ({ runId, comment, rowVersion }) =>
      certificationExecutionsApi.verifyRun(runId, { comment, rowVersion: rowVersion ?? '' }),
    onSuccess: async (data, variables) => {
      await invalidateRuns();
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.item(variables.runId),
      });
      if (!variables.silent) {
        notifySuccess(data.message || 'La ejecución fue verificada.');
      }
    },
    onError: (err, variables) => {
      if (!variables.silent) notifyError(err.message);
    },
  });

  const retryFailedSourcesMutation = useMutation<
    CertificationRunRetryQueueResponseDto,
    Error,
    { runId: EntityId; operationReason: string; silent?: boolean }
  >({
    mutationFn: ({ runId, operationReason }) => certificationExecutionsApi.retryFailedSources(runId, operationReason),
    onSuccess: async (data, variables) => {
      await invalidateRuns();
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.item(variables.runId),
      });
      if (!variables.silent) {
        notifySuccess(
          data.message || 'El reintento de fuentes fallidas fue enviado al Worker.'
        );
      }
    },
    onError: (err, variables) => {
      if (!variables.silent) notifyError(err.message);
    },
  });

  return {
    verifyRunMutation,
    retryFailedSourcesMutation,
    isProcessing: verifyRunMutation.isPending || retryFailedSourcesMutation.isPending,
  };
}
