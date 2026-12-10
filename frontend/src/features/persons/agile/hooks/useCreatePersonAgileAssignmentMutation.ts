import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { createPersonAgileAssignment } from '../api/personAgileAssignmentsRepository';
import { inputToCreatePayload } from '../domain/personAgileAssignment.mappers';
import type { PersonAgileAssignmentInput } from '../domain/personAgileAssignment.types';

export function useCreatePersonAgileAssignmentMutation(personId?: EntityId | null) {
  const queryClient = useQueryClient();
  const cleanPersonId = personId ? String(personId) : '';

  const mutation = useMutation({
    mutationFn: async (input: PersonAgileAssignmentInput) => {
      if (!cleanPersonId) {
        throw new Error('No se ha especificado la Identidad.');
      }
      const payload = inputToCreatePayload(cleanPersonId, input, input.reason ?? '');
      return await createPersonAgileAssignment(payload);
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
    createAssignment: mutation.mutateAsync,
    isPending: mutation.isPending,
    isCreating: mutation.isPending,
    error: mutation.error ? (mutation.error instanceof Error ? mutation.error.message : String(mutation.error)) : null,
    rawError: mutation.error,
    reset: mutation.reset,
  };
}
