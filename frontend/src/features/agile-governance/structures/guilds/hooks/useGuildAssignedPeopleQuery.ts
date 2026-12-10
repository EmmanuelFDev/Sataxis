import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { getStructureAssignedPeople } from '../../../assignments/api/agilePersonAssignmentsRepository';
import { useAgileAssignedPeopleLiveQuery } from '../../../assignments/hooks/useAgileAssignedPeopleLiveQuery';

export function useGuildAssignedPeopleQuery(
  guildId?: EntityId | null,
  search = '',
  options?: { enabled?: boolean },
) {
  const cleanId = guildId ? String(guildId) : '';
  const isEnabled = Boolean(cleanId) && (options?.enabled ?? true);

  return useAgileAssignedPeopleLiveQuery(
    DOMAIN_QUERIES.personAgileRoleAssignments.keys.byStructure('Guild', cleanId, ''),
    (request, signal) => getStructureAssignedPeople('Guild', cleanId, request, signal),
    isEnabled,
    search,
  );
}
