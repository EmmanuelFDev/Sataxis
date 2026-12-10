import type { AccessChangeTask } from '@/features/access-change-tasks/domain/accessChangeTask.types';
import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { AnyRecord } from '@/utils/display';

export type AssignmentNormalizedStatus = 'Current' | 'Scheduled' | 'Closed' | 'Cancelled' | 'Unknown';

export function normalizeAssignmentStatus(rawStatus?: unknown, validFrom?: unknown, validTo?: unknown): {
  normalizedStatus: AssignmentNormalizedStatus;
  statusLabel: string;
} {
  const statusStr = String(rawStatus ?? '').trim().toLowerCase();
  const now = new Date().toISOString();
  const from = validFrom ? String(validFrom) : undefined;
  const to = validTo ? String(validTo) : undefined;

  if (
    statusStr === 'cancelled' ||
    statusStr === 'canceled' ||
    statusStr === 'cancelada' ||
    statusStr === 'cancelado'
  ) {
    return { normalizedStatus: 'Cancelled', statusLabel: 'Cancelada' };
  }

  if (
    statusStr === 'closed' ||
    statusStr === 'inactive' ||
    statusStr === 'finalizada' ||
    statusStr === 'finalizado' ||
    (to && to < now)
  ) {
    return { normalizedStatus: 'Closed', statusLabel: 'Finalizada' };
  }

  if (
    statusStr === 'scheduled' ||
    statusStr === 'programada' ||
    statusStr === 'programado' ||
    (from && from > now)
  ) {
    return { normalizedStatus: 'Scheduled', statusLabel: 'Programada' };
  }

  if (statusStr === 'active' || statusStr === 'current' || statusStr === 'vigente' || !statusStr) {
    return { normalizedStatus: 'Current', statusLabel: 'Vigente' };
  }

  return { normalizedStatus: 'Unknown', statusLabel: String(rawStatus) };
}

export interface PolicyAccessReconciliationResult {
  generatedTasks: number;
  message?: string;
  status?: string;
}

export interface AccessImpactResult {
  success: boolean;
  message: string;
  operations?: any[];
  details?: Record<string, any>;
  reconciliation?: PolicyAccessReconciliationResult | null;
  modelChangeTask?: AccessChangeTask | null;
}

export interface PersonOrganizationalAssignment {
  id: EntityId;
  organizationUnitPositionId: EntityId;
  organizationUnitId: EntityId;
  organizationUnitName?: string;
  organizationUnitCode?: string;
  positionId: EntityId;
  positionName?: string;
  positionCode?: string;
  isPrimary: boolean;
  validFrom?: string;
  validTo?: string | null;
  status?: string;
  normalizedStatus: AssignmentNormalizedStatus;
  statusLabel: string;
  assignmentSource?: string;
  closureReason?: string | null;
  isHistorical: boolean;
  deletionTaskId?: string | null;
  deletionPending?: boolean;
  governedOperations: GovernedOperationSummary[];
}

export type PersonOrganizationalAssignmentDetail = PersonOrganizationalAssignment;

export interface PersonLaborRoleAssignment {
  id: EntityId;
  laborRoleId: EntityId;
  laborRoleName?: string;
  laborRoleCode?: string;
  isDirect: boolean;
  status?: string;
  normalizedStatus: AssignmentNormalizedStatus;
  statusLabel: string;
  validFrom?: string;
  validTo?: string | null;
  assignmentSource?: string;
  deletionTaskId?: string | null;
  deletionPending?: boolean;
  governedOperations: GovernedOperationSummary[];
}

export type PersonLaborRoleDetail = PersonLaborRoleAssignment;

export function mapToPersonOrganizationalAssignment(raw: AnyRecord): PersonOrganizationalAssignment {
  const positionName = raw.positionName ?? raw.name ?? raw.PositionName ?? raw.Name;
  const positionCode = raw.positionCode ?? raw.code ?? raw.PositionCode ?? raw.Code;
  const organizationUnitName = raw.organizationUnitName ?? raw.unitName ?? raw.OrganizationUnitName;
  const organizationUnitCode = raw.organizationUnitCode ?? raw.unitCode ?? raw.OrganizationUnitCode;
  const deletionTaskId = raw.deletionTaskId ? String(raw.deletionTaskId) : null;
  const { normalizedStatus, statusLabel } = normalizeAssignmentStatus(raw.status, raw.validFrom, raw.validTo);
  return {
    id: String(raw.id ?? raw.personOrganizationalAssignmentId ?? ''),
    organizationUnitPositionId: String(raw.organizationUnitPositionId ?? ''),
    organizationUnitId: String(raw.organizationUnitId ?? ''),
    organizationUnitName: organizationUnitName ? String(organizationUnitName) : undefined,
    organizationUnitCode: organizationUnitCode ? String(organizationUnitCode) : undefined,
    positionId: String(raw.positionId ?? ''),
    positionName: positionName ? String(positionName) : undefined,
    positionCode: positionCode ? String(positionCode) : undefined,
    isPrimary: Boolean(raw.isPrimary),
    validFrom: raw.validFrom ? String(raw.validFrom) : undefined,
    validTo: raw.validTo ? String(raw.validTo) : null,
    status: statusLabel,
    normalizedStatus,
    statusLabel,
    assignmentSource: raw.assignmentSource ? String(raw.assignmentSource) : undefined,
    closureReason: raw.closureReason ? String(raw.closureReason) : null,
    isHistorical: Boolean(raw.isHistorical),
    deletionTaskId,
    deletionPending: Boolean(deletionTaskId),
    governedOperations: Array.isArray(raw.governedOperations)
      ? raw.governedOperations as GovernedOperationSummary[]
      : [],
  };
}

export function mapToPersonLaborRoleAssignment(raw: AnyRecord): PersonLaborRoleAssignment {
  const laborRoleName = raw.laborRoleName ?? raw.name ?? raw.LaborRoleName ?? raw.Name;
  const laborRoleCode = raw.laborRoleCode ?? raw.code ?? raw.LaborRoleCode ?? raw.Code;
  const deletionTaskId = raw.deletionTaskId ? String(raw.deletionTaskId) : null;
  const rawStatus = raw.status ? String(raw.status) : undefined;
  const validFrom = raw.validFrom ? String(raw.validFrom) : undefined;
  const validTo = raw.validTo ? String(raw.validTo) : null;
  const { normalizedStatus, statusLabel } = normalizeAssignmentStatus(rawStatus, validFrom, validTo);

  return {
    id: String(raw.id ?? raw.personAdditionalLaborRoleAssignmentId ?? ''),
    laborRoleId: String(raw.laborRoleId ?? ''),
    laborRoleName: laborRoleName ? String(laborRoleName) : undefined,
    laborRoleCode: laborRoleCode ? String(laborRoleCode) : undefined,
    isDirect: Boolean(raw.isDirect),
    status: rawStatus,
    normalizedStatus,
    statusLabel,
    validFrom,
    validTo,
    assignmentSource: raw.assignmentSource ? String(raw.assignmentSource) : undefined,
    deletionTaskId,
    deletionPending: Boolean(deletionTaskId),
    governedOperations: Array.isArray(raw.governedOperations)
      ? raw.governedOperations as GovernedOperationSummary[]
      : [],
  };
}

export async function getPersonOrganizationalAssignments(personId: EntityId, signal?: AbortSignal): Promise<PersonOrganizationalAssignment[]> {
  const data = await api.raw<AnyRecord[]>(`/api/persons/${personId}/organizationalassignments/details`, { signal: signal });
  return (data ?? []).map(mapToPersonOrganizationalAssignment);
}

export async function getPersonLaborRoles(personId: EntityId, signal?: AbortSignal): Promise<PersonLaborRoleAssignment[]> {
  const data = await api.raw<AnyRecord[]>(`/api/persons/${personId}/laborroles/details`, { signal: signal });
  return (data ?? []).map(mapToPersonLaborRoleAssignment);
}
