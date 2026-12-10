import type { AccessDeviation } from './accessDeviationTypes';

export function canRemediateAccessDeviation(deviation: AccessDeviation): boolean {
  return !deviation.isDeleted
    && ['Open', 'InReview', 'PendingRemediation'].includes(deviation.status)
    && ['UnauthorizedAccess', 'MissingRequiredAccess'].includes(deviation.deviationType)
    && Boolean(deviation.personId && deviation.accountId && deviation.connectorId)
    && Boolean(deviation.technicalRoleId) !== Boolean(deviation.technicalPermissionId);
}
