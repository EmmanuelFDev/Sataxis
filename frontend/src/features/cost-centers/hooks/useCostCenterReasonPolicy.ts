import { useModelReasonPolicies, type ModelReasonOperation } from '@/shared/governed-operations/useModelReasonPolicies';
import type { CostCenterFormState } from '../domain/costCenterFormSchema';
import type { CostCenter } from '../domain/costCenterTypes';

export function useCostCenterReasonPolicy() {
  const resolve = useModelReasonPolicies('CostCenter');
  return (draft: CostCenterFormState, baseline?: CostCenter | null) => {
    const operations: ModelReasonOperation[] = [];
    if (!baseline || baseline.creationPending) operations.push('Create');
    else {
      const originalPeople = (baseline.persons ?? []).map(person => person.id).sort();
      const selectedPeople = [...draft.selectedPersonIds].sort();
      if (draft.code.trim().toUpperCase() !== baseline.code || draft.name.trim() !== baseline.name
        || draft.companyId !== baseline.companyId || originalPeople.length !== selectedPeople.length
        || originalPeople.some((id, index) => id !== selectedPeople[index])) operations.push('UpdateAttributes');
      if (draft.status !== baseline.status) operations.push(draft.status === 'Active' ? 'Activate' : 'Deactivate');
    }
    return resolve(operations);
  };
}
