import type { PersonOrganizationalAssignment, PersonOrganizationalMovement } from './personOrganization.types';
import { normalizeSearchText } from '@/shared/utils/textSearch';

export interface SearchablePersonPositionAssignment {
  organizationUnitName?: string;
  organizationUnitCode?: string;
  positionName?: string;
  positionCode?: string;
}

export function filterPersonPositionMovements(
  movements: readonly PersonOrganizationalMovement[],
  searchQuery: string,
  assignments: readonly PersonOrganizationalAssignment[],
): PersonOrganizationalMovement[] {
  const terms = normalizeSearchText(searchQuery).split(/\s+/).filter(Boolean);
  if (terms.length === 0) return [...movements];

  return movements.filter((movement) => {
    const related = assignments.filter(x => [movement.sourceAssignmentId, movement.targetAssignmentId].includes(String(x.id)));
    const searchableText = normalizeSearchText([
      movement.sourceName, movement.targetName,
      ...related.flatMap(x => [x.organizationUnitCode, x.positionCode]),
    ].filter(Boolean).join(' '));
    return terms.every(term => searchableText.includes(term));
  });
}

export function filterPersonPositionAssignments<T extends SearchablePersonPositionAssignment>(
  assignments: readonly T[],
  searchQuery: string,
): T[] {
  const terms = normalizeSearchText(searchQuery).split(/\s+/).filter(Boolean);
  if (terms.length === 0) return [...assignments];

  return assignments.filter((assignment) => {
    const searchableText = normalizeSearchText([
      assignment.organizationUnitName,
      assignment.organizationUnitCode,
      assignment.positionName,
      assignment.positionCode,
    ].filter(Boolean).join(' '));

    return terms.every((term) => searchableText.includes(term));
  });
}
