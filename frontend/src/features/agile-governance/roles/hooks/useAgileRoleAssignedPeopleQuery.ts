import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { getAgileRoleAssignedPeople } from '../../assignments/api/agilePersonAssignmentsRepository';
import { useAgileAssignedPeopleLiveQuery } from '../../assignments/hooks/useAgileAssignedPeopleLiveQuery';

export function useAgileRoleAssignedPeopleQuery(
  agileRoleId?: EntityId | null,
  search = '',
  options?: { enabled?: boolean },
) {
  const cleanId = agileRoleId ? String(agileRoleId) : '';
  const isEnabled = Boolean(cleanId) && (options?.enabled ?? true);

  return useAgileAssignedPeopleLiveQuery(
    DOMAIN_QUERIES.personAgileRoleAssignments.keys.byAgileRole(cleanId, ''),
    (request, signal) => getAgileRoleAssignedPeople(cleanId, request, signal),
    isEnabled,
    search,
  );
}
