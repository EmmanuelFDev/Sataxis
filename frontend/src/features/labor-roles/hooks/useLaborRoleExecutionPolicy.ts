import type { ActionExecutionMode, OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import type { LaborRoleModelOperation } from '../domain/laborRoleComposition';

export interface LaborRoleExecutionPolicy {
  mode: ActionExecutionMode | undefined;
  requiredApprovalCount: number | undefined;
  requiresApproval: boolean;
  operationReasonMode: OperationReasonMode | undefined;
  operationReasonRequiredByApproval: boolean;
  isLoading: boolean;
  isReady: boolean;
  error: Error | null;
}

export function useLaborRoleExecutionPolicy(
  operationType: LaborRoleModelOperation | LaborRoleModelOperation[],
): LaborRoleExecutionPolicy {
  return useLaborRoleExecutionPolicies()(operationType);
}

export function useLaborRoleExecutionPolicies() {
  const create = useActionExecutionPolicy({ entityType: 'LaborRole', operationType: 'Create' });
  const attributes = useActionExecutionPolicy({ entityType: 'LaborRole', operationType: 'UpdateAttributes' });
  const composition = useActionExecutionPolicy({ entityType: 'LaborRole', operationType: 'ChangeTechnicalComposition' });
  const activate = useActionExecutionPolicy({ entityType: 'LaborRole', operationType: 'Activate' });
  const deactivate = useActionExecutionPolicy({ entityType: 'LaborRole', operationType: 'Deactivate' });
  const byOperation = { Create: create, UpdateAttributes: attributes, ChangeTechnicalComposition: composition, Activate: activate, Deactivate: deactivate };
  return (operationType: LaborRoleModelOperation | LaborRoleModelOperation[]): LaborRoleExecutionPolicy => {
    const policies = (Array.isArray(operationType) ? operationType : [operationType]).map(operation => byOperation[operation]);
    const isReady = policies.every(policy => policy.isReady);
    const requiredApprovalCount = policies.reduce((count, policy) => count + (policy.requiredApprovalCount ?? 0), 0);
    const mode = policies.some(policy => policy.mode === 'Governed') ? 'Governed' : 'Immediate';
    const operationReasonMode = !isReady || policies.some(policy => !policy.operationReasonMode) ? undefined
      : policies.some(policy => policy.operationReasonMode === 'Required') ? 'Required'
        : policies.some(policy => policy.operationReasonMode === 'Optional') ? 'Optional' : 'Hidden';

    return {
      mode,
      requiredApprovalCount,
      requiresApproval: isReady && mode === 'Governed' && requiredApprovalCount > 0,
      operationReasonMode,
      operationReasonRequiredByApproval: policies.some(policy => policy.operationReasonRequiredByApproval === true),
      isLoading: policies.some(policy => policy.isLoading),
      isReady,
      error: policies.find(policy => policy.error)?.error ?? null,
    };
  };
}
