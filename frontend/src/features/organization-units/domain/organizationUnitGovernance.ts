import type { OrganizationUnit } from '../api/organizationUnitContracts';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';

export function hasPendingOrganizationUnitOperation(
  item: Pick<OrganizationUnit, 'deletionPending' | 'governedOperations'>,
): boolean {
  return item.deletionPending
    || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork);
}
