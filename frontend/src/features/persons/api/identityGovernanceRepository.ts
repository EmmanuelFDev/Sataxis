import type { Selection as ExclusionSelection } from '@/features/persons/access-exclusions/exclusions';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import type { GovernedUpdateReceipt } from '@/shared/api/governedUpdate';
import type { PersonOrganizationalAssignmentSaveResult } from '../organization/domain/personOrganizationalAssignmentSaveResult';
import type { PersonPrimaryAssignmentChangeResult } from '../organization/domain/personPrimaryAssignmentChangeResult';
import type { AccessImpactResult } from '../organization/domain/personOrganization.types';
import { api } from "../../../services/api";
import type { EntityId } from "@/shared/entityId";
import type { AnyRecord } from "../../../utils/display";
import { updatePersonIdentity } from './peopleRepository';
import type { PersonEditableValues } from './personUpdateContract';
import type { Person } from '../domain/types/personTypes';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { PersonAccountSynchronizationResult } from '../accounts/domain/personAccountSynchronizationResult';
import type { PersonAccountItem } from '../accounts/domain/personAccountRecipientTypes';
import type { AccountModelSaveResponse } from '../accounts/domain/accountModelTypes';
import type { PersonAccountCreationResponse } from '../accounts/domain/personAccountCreationResponse';
import type { ApprovalPreview, LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';

interface CreateGovernedPersonAccountConnectorDecisionPayload {
  connectorId: EntityId;
  action: "Create" | "UseFirst" | "UseExisting" | "Omit";
  accountId?: EntityId | null;
  rowVersion?: string | null;
}

interface CreateGovernedPersonAccountsPayload {
  preparationApplicationIds?: string[];
  username: string;
  domain: string | null;
  firstConnectorId: EntityId;
  replicate: boolean;
  decisions: CreateGovernedPersonAccountConnectorDecisionPayload[];
  isPrivileged: boolean;
  isMainAccount?: boolean;
  notes: string | null;
  reason: string;
}

interface UpdateGovernedPersonAccountPayload {
  username: string;
  domain: string | null;
  isPrivileged: boolean;
  notes: string | null;
  reason: string;
}

interface AddGovernedPersonAccountConnectorPayload {
  connectorId: EntityId;
  reason: string;
}

export async function updateGovernedPerson(personId: EntityId, original: Person, payload: Partial<PersonEditableValues>) {
  return updatePersonIdentity(personId, original, payload);
}

export const createGovernedPositionAssignment = (payload: AnyRecord) =>
  api.post<PersonOrganizationalAssignmentSaveResult | GovernedUpdateReceipt>("/api/personorganizationalassignments", payload);

export const previewAssignmentApproval = (payload: {
  personId: EntityId; organizationUnitPositionId: EntityId; isPrimary: boolean; validFrom: string; validTo: string | null;
}) => api.post<ApprovalPreview>('/api/personorganizationalassignments/approval-preview', payload, { query: true });

interface MoveOrganizationalAssignmentPayload {
  exclusions?: ExclusionSelection;
  organizationUnitPositionId: string; effectiveAt?: string; useCurrentTime?: boolean; reason: string;
  rowVersion?: string; isTemporary?: boolean; returnAt?: string;
  logicalAccountDecisions?: LogicalAccountRequirementDecision[];
}

export const moveGovernedPositionAssignment = (assignmentId: EntityId, payload: MoveOrganizationalAssignmentPayload) =>
  api.post<AnyRecord>(`/api/personorganizationalassignments/${assignmentId}/move`, payload);

export const previewMovementApproval = (assignmentId: EntityId, payload: MoveOrganizationalAssignmentPayload) =>
  api.post<ApprovalPreview>(`/api/personorganizationalassignments/${assignmentId}/move/approval-preview`, payload, { query: true });

export const previewManualReturnApproval = (movementId: EntityId, payload: { rowVersion: string; reason: string; effectiveAt?: string }) =>
  api.post<ApprovalPreview>(`/api/personorganizationalassignments/movements/${movementId}/return/approvalpreview`, payload, { query: true });

export const previewOrganizationalActionApproval = (assignmentId: EntityId, action: 'close' | 'makeprimary' | 'cancel', effectiveAt: string) =>
  api.post<ApprovalPreview>(`/api/personorganizationalassignments/${assignmentId}/${action}/approval-preview`,
    action === 'cancel' ? {} : { effectiveAt, reason: '' }, { query: true });

export const closeGovernedPositionAssignment = (assignmentId: EntityId, payload: { effectiveAt: string; reason: string }) =>
  api.post<AnyRecord>(`/api/personorganizationalassignments/${assignmentId}/close`, payload);

export const makePrimaryGovernedPositionAssignment = (assignmentId: EntityId, payload: { effectiveAt: string; reason: string }) =>
  api.post<PersonPrimaryAssignmentChangeResult | GovernedUpdateReceipt>(`/api/personorganizationalassignments/${assignmentId}/makeprimary`, payload);

export const cancelFutureGovernedPositionAssignment = (assignmentId: EntityId, payload: { reason: string }) =>
  api.post<AnyRecord>(`/api/personorganizationalassignments/${assignmentId}/cancel`, payload);

export const enqueueGovernanceJob = (payload: AnyRecord) =>
  api.post<AnyRecord>("/api/executionqueue/enqueue", payload);

export const previewLaborRoleAccounts = (personId: EntityId, laborRoleId: EntityId) =>
  api.post<LogicalAccountRequirementPreview[]>(`/api/persons/${personId}/laborroles/${laborRoleId}/assignimpact/accountpreview`, {}, { query: true });

export const assignGovernedLaborRole = (personId: EntityId, laborRoleId: EntityId, payload: AnyRecord) =>
  api.post<AccessImpactResult>(`/api/persons/${personId}/laborroles/${laborRoleId}/assignimpact`, payload);

export const removeGovernedLaborRoleAssignment = (assignmentId: EntityId, operationReason: string | null) =>
  api.raw<AnyRecord>(`/api/personadditionallaborroleassignments/${assignmentId}`,
    { method: 'DELETE', body: JSON.stringify({ operationReason }) });

export const addGovernedPersonAccountConnector = (
  personId: EntityId,
  accountId: EntityId,
  payload: AddGovernedPersonAccountConnectorPayload,
) => api.post<AccountModelSaveResponse>(
  `/api/persons/${personId}/applicationconnectoraccountrecipients/accounts/${accountId}/connectors`,
  payload,
);

export const createGovernedPersonAccounts = (personId: EntityId, payload: CreateGovernedPersonAccountsPayload) =>
  api.post<PersonAccountCreationResponse>(`/api/persons/${personId}/applicationconnectoraccountrecipients/accounts`, payload);

export const previewAccountCreationApprovals = (personId: EntityId, payload: CreateGovernedPersonAccountsPayload) =>
  api.post<ApprovalPreview>(`/api/persons/${personId}/applicationconnectoraccountrecipients/accounts/approval-preview`, payload, { query: true });

export async function updateGovernedPersonAccount(personId: EntityId, accountId: EntityId,
  original: Pick<PersonAccountItem, 'username' | 'domain' | 'isPrivileged' | 'notes' | 'status' | 'rowVersion'>,
  payload: UpdateGovernedPersonAccountPayload) {
  const patch = buildPartialUpdate({
    username: String(original.username ?? ''), domain: String(original.domain ?? '').trim() || null,
    isPrivileged: Boolean(original.isPrivileged), notes: String(original.notes ?? ''), status: String(original.status ?? 'Active'),
  }, {
    username: payload.username.trim(), domain: payload.domain?.trim() || null,
    isPrivileged: payload.isPrivileged, notes: payload.notes?.trim() || '', status: String(original.status ?? 'Active'),
  }, original.rowVersion);
  if (!patch) return null;
  return api.raw<AccountModelSaveResponse>(`/api/persons/${personId}/applicationconnectoraccountrecipients/accounts/${accountId}`, {
    method: 'PATCH', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ ...patch, operationReason: payload.reason.trim() }),
  });
}

export const synchronizeGovernedAccountAccess = (personId: EntityId, accountId: EntityId, reason: string) =>
  api.post<PersonAccountSynchronizationResult>(`/api/persons/${personId}/applicationconnectoraccountrecipients/accounts/${accountId}/synchronize`, { reason });

export function previewAccountSynchronizationApprovals(personId: EntityId, accountId: EntityId,
  applicationId?: EntityId, connectorId?: EntityId) {
  const query = applicationId && connectorId ? '?' + new URLSearchParams({ applicationId, connectorId }).toString() : '';
  return api.post<ApprovalPreview>(`/api/persons/${personId}/applicationconnectoraccountrecipients/accounts/${accountId}/synchronize/approval-preview${query}`, {}, { query: true });
}

export const synchronizeGovernedApplicationConnectorAccountRecipient = (personId: EntityId, accountId: EntityId, businessApplicationId: EntityId, connectorId: EntityId, reason: string) =>
  api.post<PersonAccountSynchronizationResult>(`/api/persons/${personId}/applicationconnectoraccountrecipients/accounts/${accountId}/applications/${businessApplicationId}/connectors/${connectorId}/synchronize`, { reason });

export const unlinkGovernedApplicationConnectorAccountRecipient = (personId: EntityId, accountId: EntityId, businessApplicationId: EntityId, connectorId: EntityId, reason: string) =>
  api.post<AccountModelSaveResponse>(`/api/persons/${personId}/applicationconnectoraccountrecipients/accounts/${accountId}/applications/${businessApplicationId}/connectors/${connectorId}/unlink`, { reason });

export const activateGovernedPersonAccount = (personId: EntityId, accountId: EntityId, rowVersion: string, reason: string) =>
  api.raw<AccountModelSaveResponse>(`/api/persons/${personId}/applicationconnectoraccountrecipients/accounts/${accountId}`, {
    method: 'PATCH',
    body: JSON.stringify({ rowVersion, operationReason: reason, changes: { status: 'Active' } }),
  });

export const deactivateGovernedPersonAccount = (personId: EntityId, accountId: EntityId, rowVersion: string, reason: string) =>
  api.raw<AccountModelSaveResponse>(`/api/persons/${personId}/applicationconnectoraccountrecipients/accounts/${accountId}`, {
    method: 'PATCH',
    body: JSON.stringify({ rowVersion, operationReason: reason, changes: { status: 'Inactive' } }),
  });

export const deleteGovernedPersonAccount = (personId: EntityId, accountId: EntityId, reason: string) =>
  api.post<AnyRecord>(`/api/persons/${personId}/applicationconnectoraccountrecipients/accounts/${accountId}/delete`, { reason });
