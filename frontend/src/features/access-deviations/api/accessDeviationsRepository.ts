import { api } from "../../../services/api";
import type { AccountModelSaveResponse } from '@/features/persons/accounts/domain/accountModelTypes';
import type { PersonAccountCreationResponse } from '@/features/persons/accounts/domain/personAccountCreationResponse';
import type { LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import type {
  AccessDeviationActionPayload,
  AccessDeviationDto,
  AccessDeviationRecipientAccount,
  AccessDeviationLogicalAccountCause,
  AccessDeviationResolutionAction,
  AccessDeviationPageQuery,
  AccessDeviationPageResponse,
} from "../domain/accessDeviationTypes";

export function getAccessDeviationPage(query: AccessDeviationPageQuery, signal?: AbortSignal) {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (Array.isArray(value)) value.forEach(id => params.append(key, id));
    else if (value !== undefined && value !== '') params.set(key, String(value));
  }
  return api.raw<AccessDeviationPageResponse>(`/api/accessdeviations/page?${params}`, { signal: signal });
}

export function getAccessDeviation(id: string, signal?: AbortSignal) {
  return api.raw<AccessDeviationDto>(`/api/accessdeviations/${id}`, { signal: signal });
}

export function getDeviationRecipientAccounts(id: string, signal?: AbortSignal) {
  return api.raw<AccessDeviationRecipientAccount[]>(`/api/accessdeviations/${id}/recipientaccounts`, { signal: signal });
}

export function getDeviationRecipientCauses(id: string, signal?: AbortSignal) {
  return api.raw<AccessDeviationLogicalAccountCause[]>(`/api/accessdeviations/${id}/recipientcauses`, { signal: signal });
}

export function resolveRecipientAccount(
  deviationId: string,
  accountId: string,
  reason: string,
  rowVersion: string,
) {
  return api.post<AccountModelSaveResponse>(`/api/accessdeviations/${deviationId}/recipientaccount`, {
    accountId,
    operationReason: reason,
    rowVersion,
  });
}

export function getDeferredLogicalAccountRequirement(deviationId: string, signal?: AbortSignal) {
  return api.raw<LogicalAccountRequirementPreview>(
    `/api/accessdeviations/${deviationId}/logicalaccountrequirement`,
    { signal },
  );
}

export function resolveDeferredLogicalAccountRequirement(
  deviationId: string,
  decision: LogicalAccountRequirementDecision,
) {
  return api.post<PersonAccountCreationResponse>(
    `/api/accessdeviations/${deviationId}/logicalaccountrequirement`,
    { decision },
  );
}

export function applyAccessDeviationAction(
  deviationId: string,
  action: AccessDeviationResolutionAction,
  payload: AccessDeviationActionPayload,
) {
  return api.post<AccessDeviationDto>(`/api/accessdeviations/${deviationId}/${action}`, payload);
}
