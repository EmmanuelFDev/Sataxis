import type { SaveSoDRuleRequest, SoDRule, SoDRuleTableRow } from '../api/sodRuleContracts';
import { responsiblePriorityLabel } from '@/features/responsibles/domain/responsiblePresentation';
import { addDaysToSystemDate, systemLocalDateTimeToUtc, utcToSystemDateTimeInput } from '@/services/systemTimeZone';

export const sodSeverityLabel = (value: string) => responsiblePriorityLabel(value) || 'Sin dato';
export const sodStatusLabel = (row: Pick<SoDRule, 'status'>) => row.status === 'Active'
  ? 'Activo' : row.status === 'Inactive' ? 'Inactivo' : row.status.trim() || 'Sin dato';
export function sodPlatformLabel(row: SoDRuleTableRow) {
  if (!row.technicalPlatformId) return 'Sin Plataforma Técnica específica';
  return row.technicalPlatform
    ? `${row.technicalPlatform.name}`
    : 'Plataforma no disponible';
}

export type SoDRuleStatusFilter = "All" | "Active" | "Inactive";
export type SoDRuleSortColumn = "code" | "name" | "technicalPlatform" | "severity" | "status" | "validFrom" | "validTo" | "createdAt" | "updatedAt";

export interface SoDRuleDraft {
  code: string;
  name: string;
  description: string;
  technicalPlatformId: string;
  businessApplicationId: string;
  firstTechnicalRoleId: string;
  secondTechnicalRoleId: string;
  firstTechnicalPermissionId: string;
  secondTechnicalPermissionId: string;
  firstTechnicalAccessPlatformId?: string;
  secondTechnicalAccessPlatformId?: string;
  incompatibilityType: string;
  definitionSource: string;
  severity: string;
  requiresAccessException: boolean;
  validityMode: "Permanente" | "Temporal";
  validFrom: string;
  validTo: string;
  status: string;
}

export function sodIncompatibilityType(value: Pick<SoDRuleDraft,
  'firstTechnicalRoleId' | 'secondTechnicalRoleId' | 'firstTechnicalPermissionId' | 'secondTechnicalPermissionId'>
) {
  const firstIsRole = Boolean(value.firstTechnicalRoleId);
  const secondIsRole = Boolean(value.secondTechnicalRoleId);
  if (firstIsRole && secondIsRole) return 'MutuallyExclusiveRoles';
  if (!firstIsRole && !secondIsRole) return 'MutuallyExclusivePermissions';
  return 'MutuallyExclusive';
}

const id = (value: string) => value || null;
const day = (value: string | null | undefined, timeZoneIanaId: string) =>
  value ? utcToSystemDateTimeInput(value, timeZoneIanaId).slice(0, 10) : '';

export function sodRuleDraftFrom(value?: SoDRule | null, timeZoneIanaId = 'UTC', initialStatus = 'Active'): SoDRuleDraft {
  return {
    code: value?.code ?? "",
    name: value?.name ?? "",
    description: value?.description ?? "",
    technicalPlatformId: value?.technicalPlatformId ? String(value.technicalPlatformId) : "",
    businessApplicationId: value?.businessApplicationId ? String(value.businessApplicationId) : "",
    firstTechnicalRoleId: value?.firstTechnicalRoleId ? String(value.firstTechnicalRoleId) : "",
    secondTechnicalRoleId: value?.secondTechnicalRoleId ? String(value.secondTechnicalRoleId) : "",
    firstTechnicalPermissionId: value?.firstTechnicalPermissionId ? String(value.firstTechnicalPermissionId) : "",
    secondTechnicalPermissionId: value?.secondTechnicalPermissionId ? String(value.secondTechnicalPermissionId) : "",
    firstTechnicalAccessPlatformId: undefined,
    secondTechnicalAccessPlatformId: undefined,
    incompatibilityType: value?.incompatibilityType ?? "MutuallyExclusiveRoles",
    definitionSource: value?.definitionSource ?? "Manual",
    severity: value?.severity ?? "High",
    requiresAccessException: value?.requiresAccessException ?? true,
    validityMode: value?.validFrom || value?.validTo ? "Temporal" : "Permanente",
    validFrom: day(value?.validFrom, timeZoneIanaId),
    validTo: day(value?.validTo, timeZoneIanaId),
    status: value?.status ?? initialStatus,
  };
}

export function sodRulePayload(
  value: SoDRuleDraft,
  timeZoneIanaId = 'UTC',
  original?: Pick<SoDRule, 'validFrom' | 'validTo'>,
): SaveSoDRuleRequest {
  const temporal = value.validityMode === 'Temporal';
  const validFrom = !temporal || !value.validFrom ? null
    : original?.validFrom && value.validFrom === day(original.validFrom, timeZoneIanaId) ? original.validFrom
    : systemLocalDateTimeToUtc(`${value.validFrom}T00:00`, timeZoneIanaId);
  // El fin sigue siendo inclusivo, incluso si ese día tiene 23 o 25 horas.
  const validTo = !temporal || !value.validTo ? null
    : original?.validTo && value.validTo === day(original.validTo, timeZoneIanaId) ? original.validTo
    : new Date(Date.parse(systemLocalDateTimeToUtc(
      `${addDaysToSystemDate(value.validTo, 1)}T00:00`, timeZoneIanaId,
    )) - 1).toISOString();
  return {
    code: value.code.trim(),
    name: value.name.trim(),
    description: value.description.trim(),
    technicalPlatformId: id(value.technicalPlatformId),
    businessApplicationId: id(value.businessApplicationId),
    firstTechnicalRoleId: id(value.firstTechnicalRoleId),
    secondTechnicalRoleId: id(value.secondTechnicalRoleId),
    firstTechnicalPermissionId: id(value.firstTechnicalPermissionId),
    secondTechnicalPermissionId: id(value.secondTechnicalPermissionId),
    incompatibilityType: sodIncompatibilityType(value),
    definitionSource: value.definitionSource,
    suggestedBySecurityMatrixVersionId: null,
    severity: value.severity,
    requiresAccessException: value.requiresAccessException,
    validFrom,
    validTo,
    status: value.status,
  };
}
