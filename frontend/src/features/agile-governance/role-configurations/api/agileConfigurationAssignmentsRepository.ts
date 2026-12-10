import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';
import type { AgileStructureKind } from '../../shared/domain/agileStructureKind';

export function listAgileConfigurationAssignments(
  agileRoleId: EntityId,
  structureType: AgileStructureKind,
  structureId: EntityId,
  page: number,
  pageSize: number,
  search: string, signal?: AbortSignal
): Promise<PagedResult<PersonAgileRoleAssignmentItem>> {
  const params = new URLSearchParams({ agileRoleId, structureType, structureId,
    page: String(page), pageSize: String(pageSize), sortBy: 'person', sortDir: 'asc' });
  if (search.trim()) params.set('search', search.trim());
  return api.raw<PagedResult<PersonAgileRoleAssignmentItem>>(`/api/agile/personroleassignments?${params}`, { signal: signal });
}
