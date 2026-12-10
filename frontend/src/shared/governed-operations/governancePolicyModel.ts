import type { ActionExecutionPolicy, OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { governedModelTaskFeedback, type GovernedModelTaskResult } from './governedModelChangeFeedback';

export interface PolicyModelTaskReceipt extends GovernedModelTaskResult { id: string }

export function policyModelFeedback(result: { governedTask?: PolicyModelTaskReceipt | null }, applied: string): string {
  return result.governedTask ? governedModelTaskFeedback(result.governedTask) : applied;
}

/** La CM que administra una política es distinta de la definición que se está editando. */
export function policyAdministrationReasonPolicy(policies: readonly ActionExecutionPolicy[], entityType: string,
  operations: readonly string[], generalMode: OperationReasonMode | undefined) {
  if (!generalMode) return null;
  const effective = operations.map(operation => policies.find(policy => policy.entityType === entityType && policy.operationType === operation));
  if (effective.some(policy => !policy?.operationReasonMode)) return null;
  const mode: OperationReasonMode = effective.some(policy => policy?.operationReasonMode === 'Required') ? 'Required'
    : effective.some(policy => policy?.operationReasonMode === 'Optional') ? 'Optional' : 'Hidden';
  return { mode, requiredByApproval: effective.some(policy => policy?.operationReasonRequiredByApproval === true) };
}
