import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';
import type {
  PersonAgileRoleAssignmentItem,
  CreatePersonAgileRoleAssignmentPayload,
  AgileValidityPeriod,
} from '../domain/personAgileAssignment.types';

export function previewPersonAgileAssignmentValidity(params: {
  structureType: string;
  structureId: EntityId;
  agileRoleId: EntityId;
  validFrom: string;
  validTo: string;
}, signal: AbortSignal) {
  const query = new URLSearchParams(params);
  if (!params.validTo) query.delete('validTo');
  return api.raw<{ effectiveValidity: AgileValidityPeriod | null; isClipped: boolean; structureInactive: boolean }>(
    `/api/agile/personroleassignments/validitypreview?${query}`, { signal },
  );
}

export async function getPersonAgileAssignments(
  personId: EntityId,
  signal?: AbortSignal,
): Promise<PagedResult<PersonAgileRoleAssignmentItem>> {
  const cleanPersonId = String(personId ?? '');
  return api.raw<PagedResult<PersonAgileRoleAssignmentItem>>(
    `/api/agile/personroleassignments?personId=${encodeURIComponent(cleanPersonId)}&page=1&pageSize=200`,
    { signal },
  );
}

export function previewAgileAssignmentAccounts(payload: CreatePersonAgileRoleAssignmentPayload, signal?: AbortSignal) {
  return api.post<LogicalAccountRequirementPreview[]>('/api/agile/personroleassignments/accountpreview', payload, { query: true, signal });
}

export async function createPersonAgileAssignment(
  payload: CreatePersonAgileRoleAssignmentPayload,
): Promise<PersonAgileRoleAssignmentItem> {
  return api.post<PersonAgileRoleAssignmentItem>('/api/agile/personroleassignments', payload);
}

export async function removePersonAgileAssignment(
  assignmentId: EntityId,
  rowVersion: string,
  reason = '',
): Promise<void> {
  if (!rowVersion) {
    throw new Error('Vuelva a cargar la asignación antes de solicitar su baja.');
  }
  const params = new URLSearchParams({ rowVersion });
  if (reason.trim()) params.set('reason', reason.trim());
  return api.raw<void>(
    `/api/agile/personroleassignments/${encodeURIComponent(String(assignmentId))}?${params}`,
    { method: 'DELETE' },
  );
}

export function retryPersonAgileAssignmentRemoval({ taskId, operationReason }: {
  taskId: EntityId; operationReason: string;
}): Promise<void> {
  return api.raw<void>(
    `/api/executionqueue/${encodeURIComponent(String(taskId))}/retry`,
    { method: 'POST', body: JSON.stringify({ operationReason }) },
  );
}
