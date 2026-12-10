import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { ManualBusinessActionTaskReceipt } from '@/shared/governed-operations/manualBusinessActionReceipt';

export type AccessDeviationIdentifier = string;

export type AccessDeviationResolutionAction = 'assign' | 'falsepositive' | 'acceptrisk';

export type ResolveRecipientAccountHandler = (deviationId: string, accountId: string, reason: string, rowVersion: string) => Promise<void>;

export interface AccessDeviationLogicalAccountCause {
  id: string;
  originTaskId: string;
  effectiveAt: string;
  grantTargetCount: number;
}

export interface AccessDeviationStateChange {
  changedAt: string;
  previousStatus: string;
  status: string;
  notes: string;
  evidenceAt: string | null;
  resolvedAt: string | null;
  sourceDeviationId: string | null;
  certificationCampaignRunId: string | null;
}

export interface AccessDeviationActionPayload {
  assignedSysUserPublicId?: AccessDeviationIdentifier | null;
  comment: string;
  dueDate?: string | null;
  rowVersion: string;
}

export interface AccessDeviationDto {
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  governedTask?: ManualBusinessActionTaskReceipt | null;
  stateHistory?: AccessDeviationStateChange[];
  caseId?: string | null;
  detectionId?: string | null;
  caseNumber?: string;
  category?: 'Access' | 'Account' | 'Other';
  detectionCount?: number;
  firstDetectedAt?: string | null;
  lastDetectedAt?: string | null;
  detectedAt?: string | null;
  evidenceAt?: string | null;
  resolvedAt?: string | null;
  certificationCampaignRunId?: string | null;
  id?: AccessDeviationIdentifier;
  deviationNumber?: string;
  accessReconciliationRunId?: AccessDeviationIdentifier | null;
  certificationCampaignId?: AccessDeviationIdentifier | null;
  certificationItemId?: AccessDeviationIdentifier | null;
  deviationType?: string;
  status?: string;
  severity?: string;
  personId?: AccessDeviationIdentifier | null;
  accountId?: AccessDeviationIdentifier | null;
  technicalPlatformId?: AccessDeviationIdentifier | null;
  businessApplicationId?: AccessDeviationIdentifier | null;
  connectorId?: AccessDeviationIdentifier | null;
  technicalRoleId?: AccessDeviationIdentifier | null;
  technicalPermissionId?: AccessDeviationIdentifier | null;
  assignedSysUserId?: AccessDeviationIdentifier | null;
  dueDate?: string | null;
  description?: string | null;
  recommendedAction?: string | null;
  resolutionNotes?: string | null;
  personLabel?: string | null;
  accountLabel?: string | null;
  technicalPlatformLabel?: string | null;
  applicationLabel?: string | null;
  roleLabel?: string | null;
  permissionLabel?: string | null;
  assignedSysUserLabel?: string | null;
  createdAt?: string | null;
  createdBySysUserPublicId?: string | null;
  updatedAt?: string | null;
  updatedBySysUserPublicId?: string | null;
  deletedAt?: string | null;
  deletedBySysUserPublicId?: string | null;
  isDeleted?: boolean;
  rowVersion?: string;
}

/** Entidad normalizada que consumen tabla, detalle, filtros y acciones. */
export interface AccessDeviation {
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  stateHistory?: AccessDeviationStateChange[];
  caseId?: string | null;
  detectionId?: string | null;
  caseNumber?: string;
  category?: 'Access' | 'Account' | 'Other';
  detectionCount?: number;
  firstDetectedAt?: string | null;
  lastDetectedAt?: string | null;
  detectedAt?: string | null;
  evidenceAt?: string | null;
  resolvedAt?: string | null;
  certificationCampaignRunId?: string | null;
  id: AccessDeviationIdentifier;
  key: string;
  deviationNumber: string;
  accessReconciliationRunId: AccessDeviationIdentifier | null;
  certificationCampaignId: AccessDeviationIdentifier | null;
  certificationItemId: AccessDeviationIdentifier | null;
  deviationType: string;
  status: string;
  severity: string;
  personId: AccessDeviationIdentifier | null;
  accountId: AccessDeviationIdentifier | null;
  technicalPlatformId: AccessDeviationIdentifier | null;
  businessApplicationId: AccessDeviationIdentifier | null;
  connectorId: AccessDeviationIdentifier | null;
  technicalRoleId: AccessDeviationIdentifier | null;
  technicalPermissionId: AccessDeviationIdentifier | null;
  assignedSysUserId: AccessDeviationIdentifier | null;
  dueDate: string | null;
  description: string;
  recommendedAction: string;
  resolutionNotes: string;
  personLabel: string | null;
  accountLabel: string | null;
  technicalPlatformLabel: string | null;
  applicationLabel: string | null;
  roleLabel: string | null;
  permissionLabel: string | null;
  assignedSysUserLabel: string | null;
  createdAt: string | null;
  createdBySysUserPublicId: string | null;
  updatedAt: string | null;
  updatedBySysUserPublicId: string | null;
  deletedAt: string | null;
  deletedBySysUserPublicId: string | null;
  isDeleted: boolean;
  rowVersion: string;
  searchText: string;
}

export interface AccessDeviationLookupItem {
  id?: AccessDeviationIdentifier;
  firstName?: string | null;
  lastName?: string | null;
  employeeNumber?: string | null;
  name?: string | null;
  Name?: string | null;
  code?: string | null;
  Code?: string | null;
  displayName?: string | null;
  DisplayName?: string | null;
  username?: string | null;
  UserName?: string | null;
  Username?: string | null;
  email?: string | null;
  Email?: string | null;
  personId?: AccessDeviationIdentifier | null;
  technicalPlatformId?: AccessDeviationIdentifier | null;
  status?: string | null;
  isDeleted?: boolean;
}

export interface AccessDeviationKpis {
  total?: number;
  unique?: number;
  accesses?: number;
  accounts?: number;
  open: number;
  critical: number;
  high: number;
  unauthorized: number;
  missing: number;
}

export type AccessDeviationView = 'pending' | 'history';
export interface AccessDeviationPageQuery {
  view: AccessDeviationView;
  unique?: boolean;
  page: number;
  pageSize: number;
  search?: string;
  status?: string;
  severity?: string;
  category?: string;
  companyId?: string;
  personId?: string;
  businessApplicationId?: string;
  campaignId?: string;
  runId?: string;
  caseId?: string;
  deviationIds?: string[];
  from?: string;
  to?: string;
  sort?: string;
  direction?: string;
}
export interface AccessDeviationPageResponse {
  items: AccessDeviationDto[];
  total: number;
  page: number;
  pageSize: number;
  view: AccessDeviationView;
  kpis: AccessDeviationKpis;
}
export interface AccessDeviationRecipientAccount {
  id: string;
  personId: string | null;
  technicalPlatformId: string;
  username: string;
  status: string;
  connectorId: string;
  connectorName: string;
  technicalConnectionId: string;
  technicalConnectionName: string;
  domain: string | null;
}
