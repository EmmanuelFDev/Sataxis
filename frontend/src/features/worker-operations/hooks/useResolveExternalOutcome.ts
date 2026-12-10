import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import type { EntityId } from '@/shared/entityId';
import { workerOperationsApi } from '../api/workerOperationsApi';
import type { ResolveExternalOutcomeRequest } from '../api/workerOperations.dto';

export function useResolveExternalOutcome() {
  const queryClient = useQueryClient();
  const { notifySuccess } = useToastNotification();
  return useMutation({
    mutationFn: ({ id, request }: { id: EntityId; request: ResolveExternalOutcomeRequest }) =>
      workerOperationsApi.resolveExternalOutcome(id, request),
    onSuccess: async () => {
      // La recuperación puede afectar cualquier familia. Marcar dependencias
      // stale sin lanzar consultas de todos los catálogos ni tocar sus borradores.
      await Promise.all(Object.values(DOMAIN_QUERIES).map(domain =>
        queryClient.invalidateQueries({ queryKey: domain.keys.domain, refetchType: 'none' })));
      await Promise.all([
        DOMAIN_QUERIES.executionQueue, DOMAIN_QUERIES.accessChangeTasks, DOMAIN_QUERIES.accessRemediationTasks,
      ].map(domain => queryClient.invalidateQueries({ queryKey: domain.keys.domain })));
      notifySuccess('Se solicitó la consulta del destino. La reserva se resolverá sólo si la comprobación es válida.');
    },
  });
}
