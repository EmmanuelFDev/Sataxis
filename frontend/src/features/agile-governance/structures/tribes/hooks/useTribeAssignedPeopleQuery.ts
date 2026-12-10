import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { getStructureAssignedPeople } from '../../../assignments/api/agilePersonAssignmentsRepository';
import { useAgileAssignedPeopleLiveQuery } from '../../../assignments/hooks/useAgileAssignedPeopleLiveQuery';

export function useTribeAssignedPeopleQuery(
  tribeId?: EntityId | null,
  search = '',
  options?: { enabled?: boolean },
) {
  const cleanId = tribeId ? String(tribeId) : '';
  const isEnabled = Boolean(cleanId) && (options?.enabled ?? true);

  return useAgileAssignedPeopleLiveQuery(
    DOMAIN_QUERIES.personAgileRoleAssignments.keys.byStructure('Tribe', cleanId, ''),
    (request, signal) => getStructureAssignedPeople('Tribe', cleanId, request, signal),
    isEnabled,
    search,
  );
}
