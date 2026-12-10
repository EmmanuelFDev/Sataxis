import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { getStructureAssignedPeople } from '../../../assignments/api/agilePersonAssignmentsRepository';
import { useAgileAssignedPeopleLiveQuery } from '../../../assignments/hooks/useAgileAssignedPeopleLiveQuery';

export function useSquadAssignedPeopleQuery(
  squadId?: EntityId | null,
  search = '',
  options?: { enabled?: boolean },
) {
  const cleanId = squadId ? String(squadId) : '';
  const isEnabled = Boolean(cleanId) && (options?.enabled ?? true);

  return useAgileAssignedPeopleLiveQuery(
    DOMAIN_QUERIES.personAgileRoleAssignments.keys.byStructure('Squad', cleanId, ''),
    (request, signal) => getStructureAssignedPeople('Squad', cleanId, request, signal),
    isEnabled,
    search,
  );
}
