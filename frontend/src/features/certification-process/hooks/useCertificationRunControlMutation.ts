import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { notifySuccess } from '@/shared/hooks/useToastNotification';
import type { EntityId } from '@/shared/entityId';
import { certificationExecutionsApi, type CertificationRunControlAction, type CertificationRunControlRequest } from '../services/certificationExecutionsApi';

export function useCertificationRunControlMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ runId, action, request }: {
      runId: EntityId;
      action: CertificationRunControlAction;
      request: CertificationRunControlRequest;
    }) => certificationExecutionsApi.controlRun(runId, action, request),
    onSuccess: async result => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.table }),
        queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.operational }),
        queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.domain }),
        queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }),
      ]);
      notifySuccess(result.message);
    },
  });
}
