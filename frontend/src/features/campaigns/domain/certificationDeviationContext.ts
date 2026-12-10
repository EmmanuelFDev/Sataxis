import type { EntityId } from '@/shared/entityId';
import type { AccessDeviationCertificationContext } from '@/features/access-deviations/domain/accessDeviationDetailContext';
import type { CertificationFindingRow } from './certificationFindings';

export type CertificationDeviationContext = AccessDeviationCertificationContext;

export function mapCertificationDeviationContext(
  finding: CertificationFindingRow,
  runId: EntityId,
): CertificationDeviationContext {
  return {
    runId,
    itemId: finding.itemId,
    employeeNumber: finding.employeeNumber ?? '',
    accessDisplayName: finding.accessDisplayName ?? '',
    accessCode: finding.accessCode ?? '',
    findingType: finding.findingType ?? finding.type ?? '',
    justification: finding.justification ?? finding.description ?? '',
    resultTitle: finding.resultTitle ?? '',
    explanation: finding.explanation ?? '',
    recommendationLabel: finding.recommendationLabel ?? '',
    historicalPersonName: finding.personDisplayName ?? '',
    historicalAccountName: finding.accountName ?? '',
    historicalPlatformName: finding.technicalPlatformName ?? '',
    historicalApplicationName: finding.applicationName ?? '',
    historicalRoleName: finding.roleName ?? '',
    historicalPermissionName: finding.permissionName ?? '',
  };
}
