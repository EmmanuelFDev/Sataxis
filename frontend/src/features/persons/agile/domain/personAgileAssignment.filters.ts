import { normalizeSearchText } from '@/shared/utils/textSearch';

export interface PersonAgileAssignmentSearchFields {
  structureType?: unknown;
  structureName?: unknown;
  structureCode?: unknown;
  agileRoleName?: unknown;
  agileRoleCode?: unknown;
  assignmentMode?: unknown;
}

export function filterPersonAgileAssignments<T extends PersonAgileAssignmentSearchFields>(
  assignments: T[],
  searchQuery: string,
): T[] {
  const normalizedQuery = normalizeSearchText(searchQuery);
  if (!normalizedQuery) return assignments;

  return assignments.filter((assignment) =>
    [
      assignment.structureType,
      assignment.structureName,
      assignment.structureCode,
      assignment.agileRoleName,
      assignment.agileRoleCode,
      assignment.assignmentMode,
    ].some((value) => normalizeSearchText(value).includes(normalizedQuery)),
  );
}
