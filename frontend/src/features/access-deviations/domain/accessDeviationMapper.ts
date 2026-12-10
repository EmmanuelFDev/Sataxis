import type {
  AccessDeviation,
  AccessDeviationDto,
  AccessDeviationIdentifier,
} from "./accessDeviationTypes";
import { normalizeSearchText } from '@/shared/utils/textSearch';

function nullableIdentifier(value: AccessDeviationIdentifier | null | undefined): AccessDeviationIdentifier | null {
  return value === undefined || value === null || String(value).trim() === '' ? null : String(value);
}
function nullableText(value: string | null | undefined): string | null {
  return value === undefined || value === null || value.trim() === '' ? null : value;
}
function deviationKey(deviation: AccessDeviationDto): AccessDeviationIdentifier {
  if (deviation.id && String(deviation.id).trim()) return String(deviation.id);
  if (deviation.deviationNumber?.trim()) return `deviation:${deviation.deviationNumber.trim()}`;
  return `deviation:${JSON.stringify(deviation)}`;
}

export function mapAccessDeviation(deviation: AccessDeviationDto): AccessDeviation {
  const id = deviationKey(deviation);
  return {
    id,
    stateHistory: deviation.stateHistory,
    governedOperations: deviation.governedOperations ?? [],
    pendingOperations: deviation.pendingOperations,
    key: deviation.detectionId ?? deviation.caseId ?? id,
    caseId: deviation.caseId,
    detectionId: deviation.detectionId,
    caseNumber: deviation.caseNumber,
    category: deviation.category,
    detectionCount: deviation.detectionCount,
    firstDetectedAt: deviation.firstDetectedAt,
    lastDetectedAt: deviation.lastDetectedAt,
    detectedAt: deviation.detectedAt,
    evidenceAt: deviation.evidenceAt,
    resolvedAt: deviation.resolvedAt,
    certificationCampaignRunId: deviation.certificationCampaignRunId,
    deviationNumber: deviation.deviationNumber?.trim() ?? '',
    accessReconciliationRunId: nullableIdentifier(deviation.accessReconciliationRunId),
    certificationCampaignId: nullableIdentifier(deviation.certificationCampaignId),
    certificationItemId: nullableIdentifier(deviation.certificationItemId),
    deviationType: deviation.deviationType?.trim() ?? '',
    status: deviation.status?.trim() ?? '',
    severity: deviation.severity?.trim() ?? '',
    personId: nullableIdentifier(deviation.personId),
    accountId: nullableIdentifier(deviation.accountId),
    technicalPlatformId: nullableIdentifier(deviation.technicalPlatformId),
    businessApplicationId: nullableIdentifier(deviation.businessApplicationId),
    connectorId: nullableIdentifier(deviation.connectorId),
    technicalRoleId: nullableIdentifier(deviation.technicalRoleId),
    technicalPermissionId: nullableIdentifier(deviation.technicalPermissionId),
    assignedSysUserId: nullableIdentifier(deviation.assignedSysUserId),
    dueDate: nullableText(deviation.dueDate),
    description: deviation.description?.trim() ?? '',
    recommendedAction: deviation.recommendedAction?.trim() ?? '',
    resolutionNotes: deviation.resolutionNotes?.trim() ?? '',
    personLabel: nullableText(deviation.personLabel),
    accountLabel: nullableText(deviation.accountLabel),
    technicalPlatformLabel: nullableText(deviation.technicalPlatformLabel),
    applicationLabel: nullableText(deviation.applicationLabel),
    roleLabel: nullableText(deviation.roleLabel),
    permissionLabel: nullableText(deviation.permissionLabel),
    assignedSysUserLabel: nullableText(deviation.assignedSysUserLabel),
    createdAt: nullableText(deviation.createdAt),
    createdBySysUserPublicId: nullableText(deviation.createdBySysUserPublicId),
    updatedAt: nullableText(deviation.updatedAt),
    updatedBySysUserPublicId: nullableText(deviation.updatedBySysUserPublicId),
    deletedAt: nullableText(deviation.deletedAt),
    deletedBySysUserPublicId: nullableText(deviation.deletedBySysUserPublicId),
    isDeleted: Boolean(deviation.isDeleted),
    rowVersion: deviation.rowVersion ?? '',
    searchText: normalizeSearchText(JSON.stringify(deviation)),
  };
}
