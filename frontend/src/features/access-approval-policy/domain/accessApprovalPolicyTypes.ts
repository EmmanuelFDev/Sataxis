import type { EntityId } from "@/shared/entityId";
import type { ApprovalLevelDefinition, ApprovalPolicyFlow } from '@/features/approvals/approvalTypes';
import type { PolicyModelTaskReceipt } from '@/shared/governed-operations/governancePolicyModel';

export type ActionExecutionMode = "Immediate" | "Governed";
export type GovernancePolicyStatus = "Active" | "Inactive";
export type OperationReasonMode = "Hidden" | "Optional" | "Required";
export type ActionOperationReasonMode = "Inherit" | OperationReasonMode;

export interface ActionExecutionPolicy {
  entityType: string;
  operationType: string;
  mode: ActionExecutionMode;
  requiredApprovalCount: number;
  status: GovernancePolicyStatus | "Default";
  policyId: EntityId | null;
  allowedModes: ActionExecutionMode[];
  policyEntityType?: string | null;
  policyOperationType?: string | null;
  entityLabel?: string | null;
  operationLabel?: string | null;
  isShared?: boolean;
  operationReasonMode?: OperationReasonMode;
  operationReasonRequiredByApproval?: boolean;
}

export interface ActionGovernancePolicy {
  approvalLevels?: ApprovalLevelDefinition[];
  flows?: ApprovalPolicyFlow[];
  id: EntityId;
  rowVersion?: string;
  code: string;
  name: string;
  entityType: string;
  operationType: string;
  operationTypes?: string[];
  executionMode: ActionExecutionMode;
  requiredApprovalCount: number;
  status: GovernancePolicyStatus;
  creationPending?: boolean;
  governedTask?: PolicyModelTaskReceipt | null;
  createdAt: string;
  updatedAt: string | null;
  operationReasonMode?: ActionOperationReasonMode;
}

export interface GovernanceCurrentSysUser {
  username: string;
  displayName: string;
  email: string;
  groupNames: string[];
  roles: string[];
}

export interface AccessApprovalPolicyResponse {
  rowVersion?: string;
  allowRequesterSelfApproval: boolean;
  currentSysUserCanApprove: boolean;
  eligibleApproverCount: number;
  actionPolicies: ActionExecutionPolicy[];
  policies: ActionGovernancePolicy[];
  currentSysUser: GovernanceCurrentSysUser;
  generalOperationReasonMode?: OperationReasonMode;
}

export type AccessApprovalPolicy = AccessApprovalPolicyResponse;

export interface SaveActionGovernancePolicyRequest {
  operationReason?: string | null;
  approvalLevels?: ApprovalLevelDefinition[];
  flows?: ApprovalPolicyFlow[];
  code: string;
  name: string;
  entityType: string;
  operationType: string;
  operationTypes?: string[];
  requiredApprovalCount: number;
  status?: GovernancePolicyStatus;
  operationReasonMode?: ActionOperationReasonMode;
}

export function selectedPolicyOperations(policy: Pick<ActionGovernancePolicy, 'operationType' | 'operationTypes'>) {
  return [...(policy.operationTypes ?? [policy.operationType])].sort();
}

export function isPolicyOperationOwner(action: ActionExecutionPolicy) {
  return (action.policyEntityType ?? action.entityType) === action.entityType
    && (action.policyOperationType ?? action.operationType) === action.operationType;
}
