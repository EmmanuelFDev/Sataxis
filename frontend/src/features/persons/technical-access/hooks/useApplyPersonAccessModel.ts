import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { applyPersonAccessModel } from '../api/personAccessModelRepository';
import type { PersonAccessSynchronizationRequest } from '../domain/personAccessSynchronization';

export function useApplyPersonAccessModel() {
  const queryClient = useQueryClient();
  const { notifyPromise } = useToastNotification();
  const mutation = useMutation({
    mutationFn: async ({ personId, request }: { personId: EntityId; request: PersonAccessSynchronizationRequest }) => {
      const response = await applyPersonAccessModel(personId, request);
      if (!response.success) throw new Error(response.message);
      return response;
    },
  });

  const applyAccessModel = async (personId: EntityId, request: PersonAccessSynchronizationRequest): Promise<boolean> => {
    const result = await notifyPromise(mutation.mutateAsync({ personId, request }), {
      loading: 'Registrando la sincronización de accesos…',
      success: (response) => response.message,
      errorMessage: 'No se pudo registrar la sincronización de accesos',
    });
    void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.accounts(personId) });
    void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accounts.keys.synchronizationList(personId) });
    void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.accessSummary(personId) });
    void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.currentAccountAccess(personId) });
    void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.domain });
    void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain });
    void queryClient.invalidateQueries({ queryKey: ['person-access', personId] });
    void queryClient.invalidateQueries({ queryKey: ['person-effective-access', personId] });
    void queryClient.invalidateQueries({ queryKey: ['access-change-tasks'] });
    void queryClient.invalidateQueries({ queryKey: ['worker-tasks'] });
    return result !== false;
  };

  return { applyAccessModel, isApplying: mutation.isPending };
}
