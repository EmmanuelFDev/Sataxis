import type {
  AccessApprovalPolicy,
  ActionExecutionMode,
} from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import type { OperationReasonPolicy } from '@/shared/governed-operations/confirmOperationReason';

export interface AgileActionPolicyDecision {
  mode: ActionExecutionMode;
  requiredApprovalCount: number;
  isGoverned: boolean;
  requiresApproval: boolean;
}

function findActionPolicy(
  policy: AccessApprovalPolicy | undefined,
  entityType: string,
  operationType: string,
) {
  return policy?.actionPolicies.find(item =>
    item.entityType === entityType && item.operationType === operationType,
  );
}

export function agileOperationReasonPolicy(
  policy: AccessApprovalPolicy | undefined,
  entityType: string,
  operationType: string,
): OperationReasonPolicy | null {
  const action = findActionPolicy(policy, entityType, operationType);
  return action?.operationReasonMode
    ? { mode: action.operationReasonMode, requiredByApproval: action.operationReasonRequiredByApproval === true }
    : null;
}

export function agileActionPolicyDecision(
  policy: AccessApprovalPolicy | undefined,
  entityType: string,
  operationType: string,
): AgileActionPolicyDecision {
  const actionPolicy = findActionPolicy(policy, entityType, operationType);
  const mode = actionPolicy?.mode ?? 'Governed';
  const requiredApprovalCount = actionPolicy?.requiredApprovalCount ?? 0;

  return {
    mode,
    requiredApprovalCount,
    isGoverned: mode === 'Governed',
    requiresApproval: mode === 'Governed' && requiredApprovalCount > 0,
  };
}
