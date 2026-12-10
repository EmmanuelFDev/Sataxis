import type { AccountPolicyPreview, AccountPolicyView } from './accountPolicyTypes';
import type { ExternalOperationDiagnostic } from '@/shared/diagnostics/externalOperationDiagnostic';

export const ACCOUNT_DISCOVERY_EXECUTION_STATUSES = [
  'Failed',
  'Incomplete',
  'CompletedWithWarnings',
  'KnownAccountsOnly',
  'Complete',
] as const;
export type AccountDiscoveryExecutionStatus = typeof ACCOUNT_DISCOVERY_EXECUTION_STATUSES[number];
export type AccountDiscoveryExecutionStatusFilter = 'all' | Lowercase<AccountDiscoveryExecutionStatus>;

export const ACCOUNT_DISCOVERY_EXECUTION_STATUS_FILTER_OPTIONS = [
  { label: 'Todos', value: 'all' },
  { label: 'Completos', value: 'complete' },
  { label: 'Sólo Cuentas conocidas', value: 'knownaccountsonly' },
  { label: 'Con advertencias', value: 'completedwithwarnings' },
  { label: 'Incompletos', value: 'incomplete' },
  { label: 'Fallidos', value: 'failed' },
] as const satisfies readonly { label: string; value: AccountDiscoveryExecutionStatusFilter }[];

export function isAccountDiscoveryExecutionStatusFilter(value: string): value is AccountDiscoveryExecutionStatusFilter {
  return ACCOUNT_DISCOVERY_EXECUTION_STATUS_FILTER_OPTIONS.some(option => option.value === value);
}

export type AccountDiscoveryInput = {
  personId: string; pattern: AccountPolicyPreview['pattern']; revision: string;
  mainAccount: AccountPolicyPreview['mainAccount']; errorCode: string | null; error: string | null;
};
export type AccountDiscoveryCoverage = {
  diagnostic?: ExternalOperationDiagnostic | null;
  personId: string; personName: string; connectorId: string; applicationIds: string[];
  status: string; message: string; policySource: string; matchingAccounts: number; includedAccounts: number;
};
export type AccountDiscoveryExecution = {
  diagnostic?: ExternalOperationDiagnostic | null;
  id: string; connectorId: string; connectorName: string; status: AccountDiscoveryExecutionStatus; error: string;
  policy: AccountPolicyView; sourceRevision: string; externalScope: string; externalAccountIdType: string;
  coverage: AccountDiscoveryCoverage[]; enumeratedCount: number; comparedCount: number; batchCount: number;
  elapsedMilliseconds: number; enumerationComplete: boolean; startedAt: string; finishedAt: string | null; inheritedExecutionId?: string | null;
};
export type AccountOwnershipResolution = {
  id: string; personId: string; currentPersonName: string; decidedByUserId: string; decidedByUsername: string;
  decidedAt: string; reason: string; dependencyRevision: string;
};
export type AccountDiscoveryExecutionSummary = Omit<AccountDiscoveryExecution, 'coverage' | 'status'> & { status: string; coverageCount: number };
export type AccountDiscoveryRunTableRequest = {
  page: number; pageSize: number; search: string; status: string; connectorId?: string;
  sortBy: string; sortDir: 'asc' | 'desc'; contextId?: string;
};
export type AccountDiscoveryRunTablePage = {
  items: AccountDiscoveryExecutionSummary[]; contextItems: AccountDiscoveryExecutionSummary[]; total: number; page: number; pageSize: number;
};
export type AccountDiscoveryCoveragePage = { items: AccountDiscoveryCoverage[]; total: number; page: number; pageSize: number };
export type AccountDiscoveryObservation = {
  id: string; rowVersion: string; externalAccountId: string; accountName: string; status: string;
  message: string; dependencyRevision: string;
  candidates: { personId: string; currentPersonName: string; frozenInput: AccountDiscoveryInput }[];
  personId: string | null; accountId: string | null; resolutions: AccountOwnershipResolution[];
};
export type AccountDiscoveryObservationPage = { items: AccountDiscoveryObservation[]; total: number; page: number; pageSize: number };
export type AccountDiscoveryPreviewJob = { id: string; status: string; result: AccountDiscoveryExternalPreview | null; error: string | null };
export type AccountDiscoveryExternalPreview = {
  diagnostic?: ExternalOperationDiagnostic | null;
  policy: AccountPolicyView; personInput: AccountDiscoveryInput | null; enumeratedCount: number; comparedCount: number;
  elapsedMilliseconds: number; enumerationComplete: boolean; totalMatches: number;
  matches: { identity: { externalId: string; name: string; kind: string }; candidatePersonIds: string[];
    status: string; personId: string | null; message: string }[];
  error: string | null; evaluatedAt: string;
};
