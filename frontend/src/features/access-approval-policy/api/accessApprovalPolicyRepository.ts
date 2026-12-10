import { api } from "../../../services/api";
import { buildPartialUpdate } from "@/shared/api/partialUpdate";
import type {
  AccessApprovalPolicyResponse,
  ActionGovernancePolicy,
  GovernancePolicyStatus,
  SaveActionGovernancePolicyRequest,
} from "../domain/accessApprovalPolicyTypes";
import { selectedPolicyOperations } from '../domain/accessApprovalPolicyTypes';
import type { ColumnSort } from "@/shared/ui/DataTable/SortableHeader";
import type { EntityId } from "@/shared/entityId";
import type { PolicyModelTaskReceipt } from '@/shared/governed-operations/governancePolicyModel';
import {
  approvalFlowForRequest,
  approvalLevelForRequest,
  sharedApprovalFlowId,
} from '@/features/approvals/approvalTypes';

const ACTION_GOVERNANCE_PATH = "/api/accesschangetasks/actiongovernance";

type DynamicActionGovernancePolicy = ActionGovernancePolicy & {
  operations?: { operationType: string }[];
};

interface DynamicActionGovernanceSearchResponse {
  records?: DynamicActionGovernancePolicy[];
  items?: DynamicActionGovernancePolicy[];
  paginationInfo?: { recordCount?: number; totalCount?: number };
  totalCount?: number;
  total?: number;
}

function readActionPolicy({ operations, ...policy }: DynamicActionGovernancePolicy): ActionGovernancePolicy {
  const sharedFlow = policy.flows?.length === 1 && policy.flows[0].id === sharedApprovalFlowId
    ? policy.flows[0] : undefined;
  const approvalLevels = (sharedFlow?.levels ?? policy.approvalLevels)?.map(approvalLevelForRequest);
  const flows = sharedFlow ? undefined : policy.flows?.map(approvalFlowForRequest);
  return {
    ...policy,
    operationTypes: operations?.map(operation => operation.operationType).sort() ?? selectedPolicyOperations(policy),
    approvalLevels,
    flows,
  };
}

export interface ListActionGovernancePoliciesRequest {
  page: number;
  pageSize: number;
  search?: string;
  status: "all" | GovernancePolicyStatus;
  entity: string;
  operation: string;
  sort: ColumnSort | null;
}

const ACTION_POLICY_SORT_FIELDS: Record<string, string> = {
  code: "Code",
  name: "Name",
  entityType: "EntityType",
  operationType: "OperationType",
  requiredApprovalCount: "RequiredApprovalCount",
  status: "Status",
  createdAt: "CreatedAt",
  updatedAt: "UpdatedAt",
};

export async function listActionGovernancePolicies(request: ListActionGovernancePoliciesRequest, signal?: AbortSignal) {
  const search = request.search?.trim();
  const filters = [
    ...(request.status === "all"
      ? []
      : [{ field: "Status", operator: "EQUAL", value: request.status }]),
    ...(request.entity === "all"
      ? []
      : [{ field: "EntityType", operator: "EQUAL", value: request.entity }]),
    ...(request.operation === "all"
      ? []
      : [{ field: "Operations.OperationType", operator: "EQUAL", value: request.operation }]),
  ];
  const groups = search ? [{
    operator: "OR",
    filters: [
      { field: "Code", operator: "CONTAINS", value: search },
      { field: "Name", operator: "CONTAINS", value: search },
      { field: "EntityType", operator: "CONTAINS", value: search },
      { field: "Operations.OperationType", operator: "CONTAINS", value: search },
    ],
    groups: [],
  }] : [];
  const filter = filters.length || groups.length
    ? { operator: "AND", filters, groups }
    : undefined;
  const response = await api.post<DynamicActionGovernanceSearchResponse>("/api/actiongovernancepolicies/search", {
    ...(filter ? { filter } : {}),
    pagination: { page: request.page, size: request.pageSize },
    order: [{
      field: ACTION_POLICY_SORT_FIELDS[request.sort?.field ?? "name"] ?? "Name",
      direction: (request.sort?.direction ?? "asc").toUpperCase(),
    }],
    fields: ["*"],
    expand: ["Operations"],
    getPaginationInfo: true,
  }, { signal: signal, query: true });
  const items = (response.records ?? response.items ?? []).map(readActionPolicy);
  const total = response.paginationInfo?.recordCount
    ?? response.paginationInfo?.totalCount
    ?? response.totalCount
    ?? response.total
    ?? items.length;
  return { items, total, page: request.page, pageSize: request.pageSize };
}

export async function getActionGovernancePolicy(id: EntityId, signal?: AbortSignal) {
  const policy = await api.post<DynamicActionGovernancePolicy>(`/api/actiongovernancepolicies/${id}`, {
    fields: ["*"],
    expand: ["Operations"],
  }, { signal: signal, query: true });
  return readActionPolicy(policy);
}

export function loadActionGovernancePolicyRecords(
  ids: readonly string[],
): Promise<readonly ActionGovernancePolicy[]> {
  return Promise.all(ids.map(item => getActionGovernancePolicy(item)));
}

export function getAccessApprovalPolicy(signal?: AbortSignal) {
  return api.raw<AccessApprovalPolicyResponse>(ACTION_GOVERNANCE_PATH, { signal: signal });
}

export function updateActionGovernanceSettings(original: AccessApprovalPolicyResponse, allowRequesterSelfApproval: boolean) {
  const patch = buildPartialUpdate(
    { allowRequesterSelfApproval: original.allowRequesterSelfApproval },
    { allowRequesterSelfApproval }, original.rowVersion,
  );
  if (!patch) return Promise.resolve(original);
  return api.raw<AccessApprovalPolicyResponse>(`${ACTION_GOVERNANCE_PATH}/settings`, {
    method: "PATCH",
    body: JSON.stringify(patch),
  });
}

export function createActionGovernancePolicy(request: SaveActionGovernancePolicyRequest) {
  return api.post<ActionGovernancePolicy>(`${ACTION_GOVERNANCE_PATH}/policies`, request);
}

export function actionPolicyUpdate(value: SaveActionGovernancePolicyRequest | ActionGovernancePolicy) {
  return {
    code: value.code.trim().toUpperCase(), name: value.name.trim(),
    entityType: value.entityType, operationTypes: selectedPolicyOperations(value),
    requiredApprovalCount: value.requiredApprovalCount,
    operationReasonMode: value.operationReasonMode ?? 'Inherit',
    approvalLevels: (value.approvalLevels ?? []).map(approvalLevelForRequest),
    flows: value.flows?.filter(flow => flow.operations.length > 0).map(approvalFlowForRequest) ?? [],
    status: value.status ?? "Inactive",
  };
}

export function updateActionGovernancePolicy(original: ActionGovernancePolicy, request: SaveActionGovernancePolicyRequest) {
  if (original.creationPending) {
    return api.raw<ActionGovernancePolicy>(`${ACTION_GOVERNANCE_PATH}/policies/${original.id}`, {
      method: 'PUT', body: JSON.stringify({ ...actionPolicyUpdate(request), rowVersion: original.rowVersion, operationReason: request.operationReason }),
    });
  }
  const patch = buildPartialUpdate(actionPolicyUpdate(original), actionPolicyUpdate({
    ...request,
    approvalLevels: request.approvalLevels ?? original.approvalLevels,
    status: request.status ?? (original.creationPending ? 'Inactive' : original.status),
    operationReasonMode: request.operationReasonMode ?? original.operationReasonMode,
  }), original.rowVersion, request.operationReason);
  if (!patch) return Promise.resolve(original);
  return api.raw<ActionGovernancePolicy>(`${ACTION_GOVERNANCE_PATH}/policies/${original.id}`, {
    method: "PATCH",
    body: JSON.stringify(patch),
  });
}

export function activateActionGovernancePolicy(policy: ActionGovernancePolicy, operationReason: string | null = null) {
  return api.raw<ActionGovernancePolicy>(`${ACTION_GOVERNANCE_PATH}/policies/${policy.id}`, {
    method: "PATCH",
    body: JSON.stringify({ rowVersion: policy.rowVersion, operationReason, changes: { status: "Active" } }),
  });
}

export function deactivateActionGovernancePolicy(policy: ActionGovernancePolicy, operationReason: string | null = null) {
  return api.raw<ActionGovernancePolicy>(`${ACTION_GOVERNANCE_PATH}/policies/${policy.id}`, {
    method: "PATCH",
    body: JSON.stringify({ rowVersion: policy.rowVersion, operationReason, changes: { status: "Inactive" } }),
  });
}

export function deleteActionGovernancePolicy(id: string, operationReason: string | null = null) {
  return api.raw<PolicyModelTaskReceipt | undefined>(`${ACTION_GOVERNANCE_PATH}/policies/${id}`, { method: "DELETE", body: JSON.stringify({ operationReason }) });
}
