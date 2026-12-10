import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';
import { removeAgilePersonAssignment } from '../api/agilePersonAssignmentsRepository';

export function useRemoveAgilePersonAssignment() {
  const queryClient = useQueryClient();
  const [pendingAssignmentId, setPendingAssignmentId] = useState<EntityId | null>(null);

  const invalidate = async () => {
    await Promise.all([
      invalidateOrganizationCatalogs(queryClient, ['persons', 'technicalRoles', 'technicalPermissions']),
      queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.personAgileRoleAssignments.keys.domain,
      }),
      queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.agileRoleConfigurations.keys.domain,
      }),
      queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.agileRoles.keys.domain,
      }),
      queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.agileStructures.keys.overview,
      }),
    ]);
  };

  type RemoveInput = {
    assignment: PersonAgileRoleAssignmentItem;
    reason: string;
  };

  const removal = useMutation({
    mutationFn: async ({ assignment, reason }: RemoveInput) => {
      if ((assignment.governedOperations ?? []).some(hasActiveGovernedOperationWork)) {
        throw new Error('La asignación tiene una operación gobernada en curso. Espere su finalización antes de retirarla.');
      }
      setPendingAssignmentId(assignment.id);
      try {
        await removeAgilePersonAssignment(assignment.id, assignment.rowVersion, reason.trim());
      } finally {
        setPendingAssignmentId(null);
      }
    },
    onSuccess: invalidate,
  });

  return {
    remove: (assignment: PersonAgileRoleAssignmentItem, reason: string) =>
      removal.mutateAsync({ assignment, reason }),
    isPending: removal.isPending,
    pendingAssignmentId,
  };
}
