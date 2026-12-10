import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import type { ActionExecutionPolicyResolution } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import type { OrganizationUnit } from '../api/organizationUnitContracts';
import type { OrganizationUnitFormState } from '../domain/organizationUnitFormSchema';
import type { OrganizationUnitPositionsSnapshot } from '../domain/organizationUnitPositionsEditorTypes';

type UnitOperation = 'Create' | 'UpdateAttributes' | 'Move' | 'Activate' | 'Deactivate' | 'AddPosition'
  | 'RemovePosition' | 'AddContextualLaborRole' | 'RemoveContextualLaborRole';

export function useOrganizationUnitReasonPolicy() {
  const entityType = 'OrganizationUnit';
  const create = useActionExecutionPolicy({ entityType, operationType: 'Create' });
  const update = useActionExecutionPolicy({ entityType, operationType: 'UpdateAttributes' });
  const move = useActionExecutionPolicy({ entityType, operationType: 'Move' });
  const activate = useActionExecutionPolicy({ entityType, operationType: 'Activate' });
  const deactivate = useActionExecutionPolicy({ entityType, operationType: 'Deactivate' });
  const addPosition = useActionExecutionPolicy({ entityType, operationType: 'AddPosition' });
  const removePosition = useActionExecutionPolicy({ entityType, operationType: 'RemovePosition' });
  const addRole = useActionExecutionPolicy({ entityType, operationType: 'AddContextualLaborRole' });
  const removeRole = useActionExecutionPolicy({ entityType, operationType: 'RemoveContextualLaborRole' });
  const policies: Record<UnitOperation, ActionExecutionPolicyResolution> = { Create: create, UpdateAttributes: update,
    Move: move, Activate: activate, Deactivate: deactivate, AddPosition: addPosition, RemovePosition: removePosition,
    AddContextualLaborRole: addRole, RemoveContextualLaborRole: removeRole };
  return (draft: OrganizationUnitFormState, baseline?: OrganizationUnit | null,
    initial?: OrganizationUnitPositionsSnapshot, selected: string[] = [], roles: Record<string, string[]> = {}) => {
    const operations: UnitOperation[] = [];
    if (!baseline || baseline.creationPending) operations.push('Create');
    else {
      if (draft.code.trim() !== baseline.code || draft.name.trim() !== baseline.name
        || draft.description.trim() !== baseline.description || draft.organizationUnitTypeId !== baseline.organizationUnitTypeId
        || (draft.companyId !== null && draft.companyId !== baseline.companyId)
        || draft.responsiblePersonId !== baseline.responsiblePersonId) operations.push('UpdateAttributes');
      if (draft.parentOrganizationUnitId !== baseline.parentOrganizationUnitId) operations.push('Move');
      if (draft.status !== baseline.status) operations.push(draft.status === 'Active' ? 'Activate' : 'Deactivate');
      if (initial) {
        const before = new Set(initial.selectedPositionIds); const after = new Set(selected);
        if ([...after].some(id => !before.has(id))) operations.push('AddPosition');
        if ([...before].some(id => !after.has(id))) operations.push('RemovePosition');
        const retained = [...after].filter(id => before.has(id));
        if (retained.some(id => (roles[id] ?? []).some(role => !(initial.additionalRoleIdsByPositionId[id] ?? []).includes(role)))) operations.push('AddContextualLaborRole');
        if (retained.some(id => (initial.additionalRoleIdsByPositionId[id] ?? []).some(role => !(roles[id] ?? []).includes(role)))) operations.push('RemoveContextualLaborRole');
      }
    }
    if (!operations.length) return { mode: 'Hidden' as const, requiredByApproval: false };
    const selectedPolicies = operations.map(operation => policies[operation]);
    if (selectedPolicies.some(policy => !policy.isReady || !policy.operationReasonMode)) return null;
    const mode = selectedPolicies.some(policy => policy.operationReasonMode === 'Required') ? 'Required' as const
      : selectedPolicies.some(policy => policy.operationReasonMode === 'Optional') ? 'Optional' as const : 'Hidden' as const;
    return { mode, requiredByApproval: selectedPolicies.some(policy => policy.operationReasonRequiredByApproval === true) };
  };
}
