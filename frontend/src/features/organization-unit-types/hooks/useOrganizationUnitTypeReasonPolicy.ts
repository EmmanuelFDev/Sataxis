import { useModelReasonPolicies, type ModelReasonOperation } from '@/shared/governed-operations/useModelReasonPolicies';
import type { OrganizationUnitTypeFormState, OrganizationUnitTypeItem } from '../types/organizationUnitType.types';

/** Resuelve sólo las intenciones presentes en el borrador, usando la versión de edición. */
export function useOrganizationUnitTypeReasonPolicy() {
  const resolve = useModelReasonPolicies('OrganizationUnitType');

  return (draft: OrganizationUnitTypeFormState, baseline?: OrganizationUnitTypeItem | null) => {
    const operations: ModelReasonOperation[] = [];
    if (!baseline || baseline.creationPending) operations.push('Create');
    else {
      if (draft.code.trim() !== baseline.code || draft.name.trim() !== baseline.name
        || draft.description.trim() !== baseline.description || draft.companyId !== (baseline.companyId ?? null)) operations.push('UpdateAttributes');
      if (draft.status !== baseline.status) operations.push(draft.status === 'Active' ? 'Activate' : 'Deactivate');
    }
    return resolve(operations);
  };
}
