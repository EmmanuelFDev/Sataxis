import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import type { ActionExecutionPolicyResolution } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';

export type ModelReasonOperation = 'Create' | 'UpdateAttributes' | 'Activate' | 'Deactivate' | 'Delete';
export type ModelReasonPolicy = { mode: OperationReasonMode; requiredByApproval: boolean; governed?: boolean } | null;

export function useModelReasonPolicies(entityType: string) {
  const create = useActionExecutionPolicy({ entityType, operationType: 'Create' });
  const update = useActionExecutionPolicy({ entityType, operationType: 'UpdateAttributes' });
  const activate = useActionExecutionPolicy({ entityType, operationType: 'Activate' });
  const deactivate = useActionExecutionPolicy({ entityType, operationType: 'Deactivate' });
  const remove = useActionExecutionPolicy({ entityType, operationType: 'Delete' });
  const available: Record<ModelReasonOperation, ActionExecutionPolicyResolution> = {
    Create: create, UpdateAttributes: update, Activate: activate, Deactivate: deactivate, Delete: remove,
  };
  return (operations: ModelReasonOperation[]): ModelReasonPolicy => {
    if (!operations.length) return { mode: 'Hidden', requiredByApproval: false, governed: false };
    const policies = operations.map(operation => available[operation]);
    if (policies.some(policy => !policy.isReady || !policy.operationReasonMode)) return null;
    const mode = policies.some(policy => policy.operationReasonMode === 'Required') ? 'Required'
      : policies.some(policy => policy.operationReasonMode === 'Optional') ? 'Optional' : 'Hidden';
    return { mode, requiredByApproval: policies.some(policy => policy.operationReasonRequiredByApproval === true),
      governed: policies.some(policy => policy.mode === 'Governed') };
  };
}
