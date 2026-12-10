import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { removePersonAgileAssignment } from '../api/personAgileAssignmentsRepository';
import type { PersonAgileRoleAssignmentItem } from '../domain/personAgileAssignment.types';

export function useRemovePersonAgileAssignmentMutation(personId?: EntityId | null) {
  const queryClient = useQueryClient();
  const cleanPersonId = personId ? String(personId) : '';
  const [removingAssignmentId, setRemovingAssignmentId] = useState<EntityId | null>(null);

  const mutation = useMutation({
    mutationFn: async ({ assignment, reason }: { assignment: PersonAgileRoleAssignmentItem; reason: string }) => {
      if ((assignment.governedOperations ?? []).some(hasActiveGovernedOperationWork)) {
        throw new Error('La asignación tiene una operación gobernada en curso. Espere su finalización antes de retirarla.');
      }
      setRemovingAssignmentId(assignment.id);
      try {
        return await removePersonAgileAssignment(assignment.id, assignment.rowVersion, reason);
      } finally {
        setRemovingAssignmentId(null);
      }
    },
    onSuccess: async () => {
      if (cleanPersonId) {
        await invalidateOrganizationCatalogs(queryClient, ['persons', 'agile', 'technicalRoles', 'technicalPermissions']);
        await queryClient.invalidateQueries({
          queryKey: DOMAIN_QUERIES.personAgileRoleAssignments.keys.byPerson(cleanPersonId),
        });
      }
    },
  });

  return {
    mutateAsync: mutation.mutateAsync,
    removeAssignment: mutation.mutateAsync,
    isPending: mutation.isPending,
    isRemoving: mutation.isPending,
    removingAssignmentId,
    error: mutation.error ? (mutation.error instanceof Error ? mutation.error.message : String(mutation.error)) : null,
    rawError: mutation.error,
    reset: mutation.reset,
  };
}
