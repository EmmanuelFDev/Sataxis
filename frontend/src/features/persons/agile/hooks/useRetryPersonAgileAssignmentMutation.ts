import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { retryPersonAgileAssignmentRemoval } from '../api/personAgileAssignmentsRepository';

export function useRetryPersonAgileAssignmentMutation(personId?: EntityId | null) {
  const queryClient = useQueryClient();
  const cleanPersonId = personId ? String(personId) : '';
  const mutation = useMutation({
    mutationFn: retryPersonAgileAssignmentRemoval,
    onSuccess: async () => {
      if (!cleanPersonId) return;
      await invalidateOrganizationCatalogs(queryClient, ['persons', 'agile', 'technicalRoles', 'technicalPermissions']);
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.personAgileRoleAssignments.keys.byPerson(cleanPersonId),
      });
    },
  });

  return mutation;
}
