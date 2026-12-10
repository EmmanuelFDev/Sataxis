import type { AnyRecord } from '../../../utils/display';
import type { EntityId } from '@/shared/entityId';
import type { ExternalOperationDiagnostic } from '@/shared/diagnostics/externalOperationDiagnostic';
import type { CertificationScopeSelectionSummary } from './certificationScopeSelection.types';
import type { CertificationRunOverview } from './certificationRunOverview.types';
import type { CertificationRunCoverage } from './certificationRunCoverage.types';
import type { CertificationAccessDeviationDto, CertificationEvaluationDto, CertificationEvidenceSourceDto } from '@/features/certification-process/domain/certificationExecution.types';
import type { CertificationReviewAccess } from './certificationAccessReview.types';

export type CampaignResponse = { items?: AnyRecord[]; data?: AnyRecord[]; rows?: AnyRecord[] } | AnyRecord[];
export type CampaignExecutionRange = { from: string; to: string };
export type CampaignExecutionPage = {
  items: AnyRecord[];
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
};
export interface CampaignTimelineEvent {
  id?: string;
  occurredAt?: string;
  timestamp?: string;
  createdAt?: string;
  stage?: string;
  step?: string;
  title?: string;
  message?: string;
  summary?: string;
}

export type CampaignTimelineEventEntry = string | CampaignTimelineEvent;

export type RunDetail = { coverage?: CertificationRunCoverage | null; overview?: CertificationRunOverview | null; run?: AnyRecord; campaign?: AnyRecord; campaignScope?: AnyRecord; scopeSelectionSummary?: CertificationScopeSelectionSummary | null; certificationEvidencePackage?: AnyRecord; evidenceSources?: CertificationEvidenceSourceDto[]; items?: AnyRecord[]; evaluations?: CertificationEvaluationDto[]; personResults?: CertificationPersonResult[]; events?: CampaignTimelineEventEntry[]; eventDetails?: CampaignTimelineEventEntry[]; accessDeviations?: CertificationAccessDeviationDto[]; message?: string; status?: string };

export type UnclassifiedExternalAccessRow = {
  id: string;
  personPublicId?: EntityId | null;
  personName: string;
  accountName: string;
  technicalPlatformName: string;
  connectorName: string;
  accessCode: string;
  externalReference: string;
  classification: string;
};

export type UnclassifiedExternalAccessPage = {
  page: number;
  pageSize: number;
  totalCount: number;
  items: UnclassifiedExternalAccessRow[];
};
export type CertificationPersonIncident = {
  id: string;
  reasonCode: string;
  title: string;
  message: string;
  severity: 'Error' | 'Desvío' | 'Warning';
  affectsResult: boolean;
  accountName: string;
  connectorName: string;
  applications: string[];
  affectedAccessCount: number;
  connectorId?: EntityId | null;
  diagnostic?: ExternalOperationDiagnostic | null;
};
export type CampaignDetailResponse = { campaign?: AnyRecord; campaignScope?: AnyRecord; certificationEvidencePackage?: AnyRecord; items?: AnyRecord[]; accessDeviations?: AnyRecord[] };
export type ExecutionQueueItem = { id?: EntityId; status?: string; errorMessage?: string; resultJson?: string; progressPercent?: number; progressMessage?: string };
export type ExecuteResponse = { message?: string; queueItem?: ExecutionQueueItem };
export type CertificationPersonResultStatus = 'CertifiedWithoutFindings' | 'WithFindings' | 'CoverageIncomplete' | 'NoApplicableAccess';
export type CertificationPersonEvaluationCoverage = 'Complete' | 'PartiallyEvaluated' | 'NotEvaluable' | 'NoApplicableAccess';
export type CertificationOrganizationUnitSegment = { code: string; name: string };
export type CertificationFormalAssignmentContext = { isPrimary: boolean; positionCode: string; positionName: string; organizationPath: CertificationOrganizationUnitSegment[] };
export type CertificationLaborRoleOrigin = { type: 'Position' | 'OrganizationalContext' | 'Additional'; sourceName: string };
export type CertificationLaborRoleContext = { code: string; name: string; origins: CertificationLaborRoleOrigin[] };
export type CertificationAgileRoleContext = { agileRoleCode: string; agileRoleName: string; structureType: string; structureCode: string; structureName: string; tribeCode: string; tribeName: string };
export type CertificationPersonContextSnapshot = { personPublicId: EntityId; personName: string; employeeNumber: string; capturedAt: string; formalAssignments: CertificationFormalAssignmentContext[]; laborRoles: CertificationLaborRoleContext[]; agileRoles: CertificationAgileRoleContext[] };
export type CertificationPersonResultMetrics = { status: CertificationPersonResultStatus; totalItems: number; evaluatedCount: number; compliantCount: number; findingCount: number; accountFindingCount?: number; totalDeviationCount?: number; notEvaluableCount: number; evidenceComplete: boolean; withoutApplicableAccess: boolean; notApplicableCount?: number; evaluationCoverage?: CertificationPersonEvaluationCoverage; sourceEvidenceComplete?: boolean; recipientCoverageComplete?: boolean };
export type CertificationPersonResult = { person: CertificationPersonContextSnapshot; metrics: CertificationPersonResultMetrics; historicalContextAvailable: boolean };
export type CertificationPersonAccess = Omit<CertificationReviewAccess, 'key'> & {
  canonicalKey: string;
  personId?: number | null;
  accountId?: number | null;
  technicalPlatformId?: number | null;
  businessApplicationId?: number | null;
  accessId?: number | null;
  personName: string;
  employeeNumber: string;
  accountName: string;
  technicalPlatformName: string;
  applicationName: string;
  connectorName?: string;
  organizationUnitName: string;
};
export type CertificationPersonResultCounts = { total: number; certifiedWithoutFindings: number; withFindings: number; coverageIncomplete?: number; noApplicableAccess?: number };
export type CertificationPersonResultPage = { runId: EntityId; page: number; pageSize: number; totalCount: number; counts: CertificationPersonResultCounts; items: CertificationPersonResult[]; maximumDeviationCount?: number };
export type CertificationPersonAccessDetail = {
  runId: EntityId;
  personResult: CertificationPersonResult;
  accesses: CertificationPersonAccess[];
  evaluations: CertificationEvaluationDto[];
  accessDeviations: CertificationAccessDeviationDto[];
  incidents?: CertificationPersonIncident[];
  maxEvidenceAttachmentBytes: number;
};
