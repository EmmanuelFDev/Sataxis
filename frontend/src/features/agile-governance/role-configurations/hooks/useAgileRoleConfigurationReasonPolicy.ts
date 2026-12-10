import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies } from '@/shared/governed-operations/confirmOperationReason';
import { agileRoleConfigurationOperations } from '../domain/agileRoleConfiguration.mappers';
import type { AgileRoleConfigurationDetail, AgileRoleConfigurationFormValues } from '../domain/agileRoleConfiguration.types';

/** Selecciona exactamente las políticas que autorizará ModelChangeOperations.ForChanges. */
export function useAgileRoleConfigurationReasonPolicy() {
  const assign = useActionExecutionPolicy({ entityType: 'AgileRole', operationType: 'AssignStructureRole' });
  const validity = useActionExecutionPolicy({ entityType: 'AgileRole', operationType: 'UpdateStructureRoleValidity' });
  const composition = useActionExecutionPolicy({ entityType: 'AgileRole', operationType: 'ChangeTechnicalComposition' });
  const activate = useActionExecutionPolicy({ entityType: 'AgileRole', operationType: 'ActivateStructureRole' });
  const deactivate = useActionExecutionPolicy({ entityType: 'AgileRole', operationType: 'DeactivateStructureRole' });
  const policies = { AssignStructureRole: assign, UpdateStructureRoleValidity: validity, ChangeTechnicalComposition: composition,
    ActivateStructureRole: activate, DeactivateStructureRole: deactivate };

  return (baseline: AgileRoleConfigurationDetail | null, values: AgileRoleConfigurationFormValues) => {
    if (!baseline) return combineOperationReasonPolicies([assign]);
    return combineOperationReasonPolicies(agileRoleConfigurationOperations(baseline, values).map(operation => policies[operation]));
  };
}
