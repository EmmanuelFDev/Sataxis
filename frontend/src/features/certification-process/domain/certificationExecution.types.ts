import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { EntityId } from '@/shared/entityId';
import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';
import type { ExecutionMode } from '../certificationProcessModel';
import type { CertificationPersonIncident, CertificationPersonResult } from '@/features/campaigns/domain/campaignTypes';
import type { CertificationScopeSelectionSummary } from '@/features/campaigns/domain/certificationScopeSelection.types';
import type { CertificationRunOverview } from '@/features/campaigns/domain/certificationRunOverview.types';
import type { CertificationRunCoverage, CertificationRunCoverageRow } from '@/features/campaigns/domain/certificationRunCoverage.types';

export type CertificationRunStatus =
  | 'Queued'
  | 'Running'
  | 'Paused'
  | 'Completed'
  | 'CompletedWithIncidents'
  | 'Failed'
  | 'Cancelled'
  | 'NoEvidence'
  | 'PendingVerification'
  | 'Verified'
  | 'Idle';

export interface CampaignExecutionRange {
  from: string;
  to: string;
}

export interface CertificationCampaignRunSummaryDto {
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  id: EntityId;
  campaignId: EntityId;
  campaignName: string;
  campaignDeleted?: boolean;
  code: string;
  executionMode?: ExecutionMode;
  runNumber: string;
  executionQueueItemId: EntityId | null;
  latestRetryQueueItemId?: EntityId | null;
  status: CertificationRunStatus;
  startedAt: string;
  finishedAt: string | null;
  totalItems: number;
  accessCount: number;
  incidentCount: number;
  compliantAccessCount: number;
  compliantCount: number;
  missingCount: number;
  excessCount: number;
  orphanCount: number;
  forbiddenCount: number;
  remediationCount: number;
  evaluationVersion: string;
  message: string;
  evaluatedCount: number;
  notEvaluableCount: number;
  evidenceStatus: string;
  availableEvidenceSourceCount: number;
  unavailableEvidenceSourceCount: number;
  retryableDiscoverySourceCount?: number;
  retryOfRunId: EntityId | null;
  deviationCount: number;
  systemTimeZoneId: string;
  verifiedAt: string | null;
  verificationComment: string;
  canVerify: boolean;
  rowVersion: string;
  isOptimistic?: boolean;
  progress?: CertificationCampaignRunLiveProgressDto | null;
}

export function resolveCertificationExecutionMode(
  run: Pick<CertificationCampaignRunSummaryDto, 'executionMode' | 'systemTimeZoneId'>
): ExecutionMode {
  if (run.executionMode === 'ScheduleOnce' || run.executionMode === 'Recurring') {
    return run.executionMode;
  }
  return run.systemTimeZoneId ? 'Recurring' : 'RunNow';
}

/** Tipo de fila consumido por la tabla y el SplitLayout de ejecuciones */
export type CampaignRunRow = CertificationCampaignRunSummaryDto;

export interface CertificationCampaignExecutionPageDto {
  items: CertificationCampaignRunSummaryDto[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  startedFrom: string;
  startedToExclusive: string;
  verifiedCount: number;
  runningCount: number;
  currentDeviationCount: number;
  campaignsWithoutCurrentResultCount: number;
  periodDeviationCount: number;
  periodHighRiskDeviationCount: number;
}

export interface CertificationAccessSourceDto {
  sourceType: string;
  sourceId: number | null;
  sourceCode: string;
  sourceName: string;
  reason: string;
  expectedState: string;
}

export interface CertificationObservedSourceDto {
  sourceType: string;
  connectorId: number | null;
  connectorRunId: number | null;
  externalReference: string;
  sourceName: string;
  observedAt: string | null;
  rawReference: string;
}

export interface CertificationQueryOperationDto {
  operationType: string;
  connectorId: number;
  connectorCode: string;
  connectorName: string;
  executionMode: string;
  configurationSource: string;
  targetScope: string;
  timeoutSeconds: number;
  maxRetries: number;
  idempotencyMode: string;
  commandTemplateHash: string;
}

export interface CertificationFulfillmentTargetDto {
  targetKind: string;
  targetId: number | null;
  code: string;
  name: string;
  queryOperation: CertificationQueryOperationDto | null;
}

export interface CertificationTechnicalRolePathStepDto {
  technicalRoleId: number;
  code: string;
  name: string;
  relationKindToNext: string | null;
}

export interface CertificationEffectiveCapabilityDto {
  technicalPermissionId: number;
  code: string;
  name: string;
  criticality: string;
  paths: CertificationTechnicalRolePathStepDto[][];
}

export interface CertificationTechnicalRoleOperationDto {
  technicalRoleId: number;
  code: string;
  name: string;
  materializationMode: string;
  effectiveTargetScope: string;
  queryOperation: CertificationQueryOperationDto;
}

export interface CertificationTechnicalRoleResolutionDto {
  rootTechnicalRoleId: number;
  rootRoleCode: string;
  rootRoleName: string;
  operationType: string;
  resolutionFingerprint: string;
  targetKind: string;
  targetId: number;
  targetPaths: CertificationTechnicalRolePathStepDto[][];
  roleOperations: CertificationTechnicalRoleOperationDto[];
  warnings: string[];
}

export interface CertificationRecipientResolutionDto {
  status: string;
  reasonCode: string;
  businessApplicationId: EntityId;
  businessApplicationCode: string;
  businessApplicationName: string;
  connectorId: EntityId;
  connectorCode: string;
  connectorName: string;
  candidateCount: number;
  accountId: EntityId | null;
  accountName: string;
  accountTechnicalConnectionResolutionStatus: string;
  externalAccountId: string;
  externalAccountIdType: string;
  externalScope: string;
  relatedDeviationId: EntityId | null;
}

export interface CertificationEvaluationDto {
  canonicalKey: string;
  personId: number | null;
  accountId: number | null;
  technicalPlatformId: number | null;
  businessApplicationId: number | null;
  businessApplicationPublicId: EntityId | null;
  accessKind: string;
  accessId: number | null;
  accessCode: string;
  accessDisplayName: string;
  accessComparisonResult: string;
  expected: boolean;
  observed: boolean;
  criticality: string;
  recommendation: string;
  evaluationExplanation: string;
  expectedSources: CertificationAccessSourceDto[];
  observedSources: CertificationObservedSourceDto[];
  evidenceAvailable: boolean;
  personName: string;
  employeeNumber: string;
  accountName: string;
  technicalPlatformName: string;
  applicationName: string;
  organizationUnitName: string;
  certificationItemId: EntityId | null;
  fulfillmentTarget: CertificationFulfillmentTargetDto | null;
  effectiveCapabilities: CertificationEffectiveCapabilityDto[] | null;
  technicalRoleResolutions: CertificationTechnicalRoleResolutionDto[] | null;
  evaluationReasonCode: string;
  recipientResolution: CertificationRecipientResolutionDto | null;
  connectorName?: string;
  incidentId?: string | null;
}

export interface CertificationAccessDeviationDto {
  id: EntityId;
  itemId: EntityId;
  deviationNumber: string;
  type: string;
  status: string;
  severity: string;
  description: string;
  recommendation: string;
  personId: number | null;
  accountId: number | null;
  technicalPlatformId: number | null;
  businessApplicationId: number | null;
  businessApplicationPublicId: EntityId | null;
  technicalPermissionId: number | null;
  personPublicId: EntityId | null;
  personDisplayName: string;
  employeeNumber: string;
  accountName: string;
  technicalPlatformName: string;
  applicationName: string;
  permissionName: string;
  findingType: string;
  justification: string;
  technicalRoleId: number | null;
  roleName: string;
  createdAt: string | null;
  updatedAt: string | null;
  dueDate: string | null;
  accessDisplayName: string;
  accessCode: string;
}

export interface CertificationAccessRemediationDto {
  id: EntityId;
  itemId: EntityId;
  certificationCampaignRunId: EntityId;
  campaignId: EntityId;
  campaignName: string;
  taskNumber: string;
  type: string;
  status: string;
  recommendedAction: string;
  automatic: boolean;
  isDryRunOnly: boolean;
  createdAt: string;
  executedAt: string | null;
  verifiedAt: string | null;
  result: string;
  evidenceReference: string;
  comment: string;
  error: string;
  personDisplayName: string;
  employeeNumber: string;
  functionalPositionName: string;
  tribeName: string;
  squadName: string;
  accountName: string;
  applicationName: string;
  roleName: string;
  permissionName: string;
  findingType: string;
  severity: string;
}

export interface CertificationEvidenceSourceDto {
  connectorId: EntityId;
  connectorCode: string;
  connectorName: string;
  connectorType: string;
  status: string;
  connectorRunId: EntityId | null;
  evidenceAvailable: boolean;
  inherited: boolean;
  recordsRead: number;
  recordsNormalized: number;
  errorCount: number;
  warningCount: number;
  capturedAt: string | null;
  message: string;
  identityCount: number;
  accountCount: number;
  assignmentCount: number;
  technicalAccessCount: number;
  targetAccountCount: number | null;
}

export interface CertificationEvidencePackageDto {
  id: EntityId;
  packageNumber: string;
  name: string;
  status: string;
  generatedAt: string;
  scopeSummaryJson: string;
  integrityHash: string;
  storageReference: string;
}

export interface CertificationCampaignScopeDto {
  scopeResolutionContract?: 'OriginScope' | 'Dimensions';
  resolvedAt?: string;
  summary?: string;
  scopeType?: string;
  sourceDimensions?: Array<{ type: string; ids: EntityId[]; includeDescendants: boolean }>;
  technicalScopeApplications?: Array<{
    technicalPlatformId: number | null;
    technicalPlatformCode: string;
    technicalPlatformName: string;
    businessApplicationId: number;
    applicationCode: string;
    applicationName: string;
    connectorIds: EntityId[];
  }>;
}

export interface CertificationRunEventDto {
  occurredAt: string;
  stage: string;
  message: string;
}

export interface CertificationRunEventPageDto {
  items: Array<CertificationRunEventDto & { title: string }>;
  total: number;
  page: number;
  pageSize: number;
}

export interface CertificationCampaignRunLiveProgressDto {
  pauseRequested?: boolean;
  cancelRequested?: boolean;
  queueItemId: EntityId;
  status: string;
  isTerminal: boolean;
  progressPercent: number;
  progressCurrent: number;
  progressTotal: number;
  progressMessage: string;
  errorMessage: string;
  lastProgressAt: string | null;
}

export interface CertificationCampaignRunLiveResultDto {
  run: CertificationCampaignRunSummaryDto;
  events: string[];
  campaignScope: CertificationCampaignScopeDto | null;
  eventDetails: CertificationRunEventDto[];
  progress: CertificationCampaignRunLiveProgressDto | null;
}

export interface CertificationCampaignRunProgressDto {
  run: CertificationCampaignRunSummaryDto;
  progress: CertificationCampaignRunLiveProgressDto | null;
}

/** Causa única congelada con los accesos y casos de gestión relacionados. */
export interface CertificationRunIncidentDto {
  id: string;
  personId: EntityId | null;
  personName: string;
  employeeNumber: string;
  incident: CertificationPersonIncident;
  nextStep: string;
  itemIds: EntityId[];
  relatedDeviationIds: EntityId[];
}

export type CertificationRunIncidentSummaryDto = Omit<CertificationRunIncidentDto, 'itemIds' | 'relatedDeviationIds'> & {
  rootItemId: EntityId;
  relatedItemCount: number;
  relatedDeviationCount: number;
};
export interface CertificationRunIncidentQuery {
  page: number; pageSize: number; search: string; reason: string;
  accessFilter: 'all' | 'with-accesses' | 'without-accesses'; sortBy: string; sortDir: 'asc' | 'desc';
}
export interface CertificationRunIncidentPageDto {
  runId: EntityId; page: number; pageSize: number; total: number;
  counts: { total: number; withAccesses: number; withoutAccesses: number };
  items: CertificationRunIncidentSummaryDto[];
}
export interface CertificationRunIncidentGroupPageDto {
  connectorIncidentCounts?: Record<string, number> | null;
  runId: EntityId; page: number; pageSize: number; total: number; incidentCount: number;
  items: import('@/features/campaigns/domain/certificationRunOverview.types').CertificationRunIncidentGroup[];
}
export interface CertificationRunFindingQuery {
  page: number; pageSize: number; search: string; category: 'all' | 'access' | 'account' | 'unresolved';
  criticality: 'all' | 'Low' | 'Medium' | 'High' | 'Critical'; applicationId?: EntityId;
  personId?: EntityId; status: 'all' | 'open' | 'closed'; grouping: 'type' | 'criticality' | 'person' | 'none';
  sortBy: string; sortDir: 'asc' | 'desc';
}
export interface CertificationRunFindingProjectionDto {
  deviation: CertificationAccessDeviationDto; category: 'access' | 'account' | 'unresolved';
  criticalityLabel: string; statusLabel: string; resultTitle: string; explanation: string;
  recommendationLabel: string; applicationLabel: string; searchText: string;
}
export interface CertificationRunFindingPageDto {
  runId: EntityId; page: number; pageSize: number; total: number; unfilteredTotal: number;
  groups: Array<{ key: string; label: string; count: number }>;
  persons: Array<{ id: EntityId; name: string; employeeNumber: string }>;
  items: CertificationRunFindingProjectionDto[];
}
export interface CertificationIncidentAccessQuery {
  page: number; pageSize: number; search: string;
  resultFilter: 'all' | 'compliant' | 'deviation' | 'not-evaluable'; sortBy: string; sortDir: 'asc' | 'desc';
}
export interface CertificationIncidentAccessPageDto {
  runId: EntityId; incidentId: string; page: number; pageSize: number;
  total: number; unfilteredTotal: number; items: CertificationEvaluationDto[];
}
export interface CertificationIncidentDeviationPageDto {
  runId: EntityId; incidentId: string; page: number; pageSize: number; total: number; items: EntityId[];
}

/** Respuesta de GET /api/certificationcampaigns/runs/{id}. */
export interface CertificationCampaignRunResultDto {
  incidents?: CertificationRunIncidentDto[] | null;
  overview?: CertificationRunOverview | null;
  coverage?: CertificationRunCoverage | null;
  scopeSelectionSummary?: CertificationScopeSelectionSummary | null;
  run: CertificationCampaignRunSummaryDto;
  evaluations: CertificationEvaluationDto[];
  accessDeviations: CertificationAccessDeviationDto[];
  remediations: CertificationAccessRemediationDto[];
  events: string[];
  evidenceSources: CertificationEvidenceSourceDto[] | null;
  certificationEvidencePackage: CertificationEvidencePackageDto | null;
  campaignScope: CertificationCampaignScopeDto | null;
  personResults: CertificationPersonResult[] | null;
  eventDetails: CertificationRunEventDto[] | null;
}

export type CertificationRunOverviewCountsDto = Omit<CertificationRunOverview, 'incidentGroups'> & { incidentCount: number };

export interface CertificationCampaignRunHeaderDto {
  run: CertificationCampaignRunSummaryDto;
  overview: CertificationRunOverviewCountsDto;
  scopeSelectionSummary: CertificationScopeSelectionSummary | null;
  campaignScope: CertificationCampaignScopeDto | null;
  evidenceSources: CertificationEvidenceSourceDto[];
  certificationEvidencePackage: CertificationEvidencePackageDto | null;
  findingSeverities: { critical: number; high: number; medium: number; low: number };
}

export type CertificationCoverageDimension = 'platform' | 'organization';
export interface CertificationRunCoverageQuery {
  dimension: CertificationCoverageDimension;
  page: number;
  pageSize: number;
  search: string;
  sortBy: string;
  sortDir: 'asc' | 'desc';
}
export interface CertificationRunCoveragePageDto {
  runId: EntityId;
  dimension: CertificationCoverageDimension;
  page: number;
  pageSize: number;
  total: number;
  unfilteredTotal: number;
  items: CertificationRunCoverageRow[];
}

export interface ExecutionQueueItemReferenceDto {
  id: EntityId;
  jobType?: string;
  status: string;
  progressPercent?: number;
  progressCurrent?: number;
  progressTotal?: number;
  progressMessage?: string;
  errorMessage?: string;
  waitingReasonCode?: string;
  waitingForResource?: string;
  attempts?: number;
  maxAttempts?: number;
}

export interface CertificationCampaignQueueResponseDto {
  message: string;
  queueItem: ExecutionQueueItemReferenceDto | null;
  governedTask?: GovernedModelTaskResult;
}

export interface CertificationRunRetryQueueResponseDto {
  message: string;
  queueItem: ExecutionQueueItemReferenceDto;
}

export interface VerifyCertificationRunRequestDto {
  rowVersion: string;
  comment?: string;
}

export interface VerifyCertificationRunResponseDto {
  message?: string;
  run?: CertificationCampaignRunSummaryDto;
}

export interface CampaignExecutionKPIs {
  configured: number;
  executed: number;
  verified: number;
  running: number;
  accessDeviations: number;
  criticalAccessDeviations: number;
  campaignsWithoutCurrentResult: number;
}

export interface CampaignExecutionKpis {
  totalRuns: number;
  activeRuns: number;
  completedRuns: number;
  incidentRuns: number;
  pendingVerificationRuns: number;
  verifiedRuns: number;
  failedRuns: number;
  totalDeviations: number;
  unconfiguredCampaigns: number;
}
