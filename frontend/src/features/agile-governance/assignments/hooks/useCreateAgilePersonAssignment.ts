import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { CreatePersonAgileRoleAssignmentPayload } from '@/features/persons/agile/domain/personAgileAssignment.types';
import { createAgilePersonAssignment } from '../api/agilePersonAssignmentsRepository';

export function useCreateAgilePersonAssignment() {
  const queryClient = useQueryClient();
  const mutation = useMutation({
    mutationFn: (payload: CreatePersonAgileRoleAssignmentPayload) =>
      createAgilePersonAssignment(payload),
    onSuccess: async () => {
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
    },
  });

  return {
    create: mutation.mutateAsync,
    isPending: mutation.isPending,
    error: mutation.error,
    reset: mutation.reset,
  };
}
