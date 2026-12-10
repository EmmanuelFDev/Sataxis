import type {
  AccessApprovalPolicy,
  AccessApprovalPolicyResponse,
} from "./accessApprovalPolicyTypes";

export function mapAccessApprovalPolicy(
  policy: AccessApprovalPolicyResponse,
): AccessApprovalPolicy {
  return {
    rowVersion: policy.rowVersion,
    generalOperationReasonMode: policy.generalOperationReasonMode,
    allowRequesterSelfApproval: policy.allowRequesterSelfApproval === true,
    currentSysUserCanApprove: policy.currentSysUserCanApprove === true,
    eligibleApproverCount: Number.isFinite(policy.eligibleApproverCount)
      ? policy.eligibleApproverCount
      : 0,
    actionPolicies: Array.isArray(policy.actionPolicies) ? policy.actionPolicies : [],
    policies: Array.isArray(policy.policies) ? policy.policies : [],
    currentSysUser: policy.currentSysUser ?? {
      username: "",
      displayName: "",
      email: "",
      groupNames: [],
      roles: [],
    },
  };
}
