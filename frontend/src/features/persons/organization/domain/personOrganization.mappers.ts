import type { AnyRecord } from '@/utils/display';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type {
  AssignmentNormalizedStatus,
  PersonOrganizationalAssignment,
} from './personOrganization.types';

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
    (to && Date.parse(to) <= Date.parse(now))
  ) {
    return { normalizedStatus: 'Closed', statusLabel: 'Finalizada' };
  }

  if (
    statusStr === 'scheduled' ||
    statusStr === 'programada' ||
    statusStr === 'programado' ||
    (from && Date.parse(from) > Date.parse(now))
  ) {
    return { normalizedStatus: 'Scheduled', statusLabel: 'Programada' };
  }

  if (statusStr === 'active' || statusStr === 'current' || statusStr === 'vigente' || !statusStr) {
    return { normalizedStatus: 'Current', statusLabel: 'Vigente' };
  }

  return { normalizedStatus: 'Unknown', statusLabel: String(rawStatus) };
}

export function mapToPersonOrganizationalAssignment(raw: AnyRecord): PersonOrganizationalAssignment {
  const positionName = raw.positionName ?? raw.name ?? raw.PositionName ?? raw.Name;
  const positionCode = raw.positionCode ?? raw.code ?? raw.PositionCode ?? raw.Code;
  const organizationUnitName = raw.organizationUnitName ?? raw.unitName ?? raw.OrganizationUnitName;
  const organizationUnitCode = raw.organizationUnitCode ?? raw.unitCode ?? raw.OrganizationUnitCode;
  const deletionTaskId = raw.deletionTaskId ? String(raw.deletionTaskId) : null;
  const { normalizedStatus, statusLabel } = normalizeAssignmentStatus(raw.status, raw.validFrom, raw.validTo);
  return {
    rowVersion: typeof raw.rowVersion === 'string' ? raw.rowVersion : undefined,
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
