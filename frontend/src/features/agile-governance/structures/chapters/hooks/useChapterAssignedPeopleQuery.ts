import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { getStructureAssignedPeople } from '../../../assignments/api/agilePersonAssignmentsRepository';
import { useAgileAssignedPeopleLiveQuery } from '../../../assignments/hooks/useAgileAssignedPeopleLiveQuery';

export function useChapterAssignedPeopleQuery(
  chapterId?: EntityId | null,
  search = '',
  options?: { enabled?: boolean },
) {
  const cleanId = chapterId ? String(chapterId) : '';
  const isEnabled = Boolean(cleanId) && (options?.enabled ?? true);

  return useAgileAssignedPeopleLiveQuery(
    DOMAIN_QUERIES.personAgileRoleAssignments.keys.byStructure('Chapter', cleanId, ''),
    (request, signal) => getStructureAssignedPeople('Chapter', cleanId, request, signal),
    isEnabled,
    search,
  );
}
