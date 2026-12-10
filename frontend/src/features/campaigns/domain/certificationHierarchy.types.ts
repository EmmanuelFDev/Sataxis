import type { EntityId } from '@/shared/entityId';
import type { CertificationPersonIncident } from './campaignTypes';
import type { CertificationAccessDeviationDto, CertificationEvaluationDto } from '@/features/certification-process/domain/certificationExecution.types';
import type { CertificationReviewAccess } from './certificationAccessReview.types';
import type { CertificationPersonReadSummary } from './certificationPersonRead.types';

export type {
  CertificationEffectiveCapabilitySnapshot,
  CertificationFulfillmentTargetSnapshot,
  CertificationQueryOperationSnapshot,
  CertificationRecipientResolutionSnapshot,
  CertificationReviewAccess,
  CertificationTechnicalRoleOperationSnapshot,
  CertificationTechnicalRolePathStep,
  CertificationTechnicalRoleResolutionSnapshot,
} from './certificationAccessReview.types';

export type HierarchyNodeType =
  | 'TechnicalPlatform'
  | 'Application'
  | 'OrganizationUnit'
  | 'Position'
  | 'LaborRole'
  | 'Person';

export type CertificationHierarchyNodeType = HierarchyNodeType;

export type HierarchyPersonState = 'ok' | 'deviation' | 'incomplete' | 'noApplicable';
export type CertificationHierarchyPersonState = HierarchyPersonState;

export type HierarchyStatistics = {
  people: number;
  ok: number;
  deviation: number;
  coverageIncomplete: number;
  okPercentage: number;
  deviationPercentage: number;
  coverageIncompletePercentage: number;
  noApplicableAccess: number;
  noApplicableAccessPercentage: number;
  accesses: number;
  evaluatedAccesses: number;
  compliantAccesses: number;
  findings: number;
  notEvaluableAccesses: number;
};

export type CertificationHierarchyStatistics = HierarchyStatistics;

export type HierarchyPerson = {
  id: EntityId;
  employeeNumber: string;
  accounts: string[];
  state: HierarchyPersonState;
};

export type HierarchyNode = {
  key: string;
  parentKey: string | null;
  type: HierarchyNodeType;
  code: string;
  name: string;
  isAdditionalLaborRoleGroup: boolean;
  statistics: HierarchyStatistics;
  hasChildren: boolean;
  depth: number;
  person?: HierarchyPerson;
  children?: HierarchyNode[];
};

export type HierarchyLoadingMode = 'lazy' | 'eager';

export type HierarchyParentPagination = {
  page: number;
  pageSize: number;
  totalCount: number;
  hasMore: boolean;
};

// DTOs de transporte HTTP
export type CertificationHierarchyRemoteNode = {
  key: string;
  type: HierarchyNodeType;
  code: string;
  name: string;
  isAdditionalLaborRoleGroup: boolean;
  statistics: HierarchyStatistics;
  hasChildren: boolean;
  person?: HierarchyPerson;
};

export type CertificationHierarchyNodePage = {
  runId: EntityId;
  parentKey: string;
  page: number;
  pageSize: number;
  totalCount: number;
  parentFound: boolean;
  items: CertificationHierarchyRemoteNode[];
};

export type CertificationOrphanAccountRow = {
  key: string;
  technicalPlatformName: string;
  applicationName: string;
  accountName: string;
  state: HierarchyPersonState;
  accesses: number;
  findings: number;
  notEvaluableAccesses: number;
};

export type CertificationOrphanAccountPage = {
  runId: EntityId;
  page: number;
  pageSize: number;
  totalCount: number;
  items: CertificationOrphanAccountRow[];
};

export type CertificationHierarchyAccessView = CertificationReviewAccess;

export type CertificationItemAnnotation = {
  annotationNumber: number;
  comment: string;
  createdAt: string;
  createdBy: string;
  hasAttachment: boolean;
  fileName: string;
  contentType: string;
  fileSize: number;
  contentHash: string;
};

export type CertificationHierarchyPersonAccessDetail = {
  runId: EntityId;
  nodeKey: string;
  personPublicId: EntityId;
  personName: string;
  employeeNumber: string;
  technicalPlatformName: string;
  applicationName: string;
  metrics: {
    status: 'CertifiedWithoutFindings' | 'WithFindings' | 'CoverageIncomplete' | 'NoApplicableAccess';
    totalItems: number;
    evaluatedCount: number;
    compliantCount: number;
    findingCount: number; accountFindingCount?: number; totalDeviationCount?: number;
    notEvaluableCount: number;
    evidenceComplete: boolean;
    withoutApplicableAccess: boolean;
    notApplicableCount?: number;
    evaluationCoverage?: 'Complete' | 'PartiallyEvaluated' | 'NotEvaluable' | 'NoApplicableAccess';
    sourceEvidenceComplete?: boolean;
    recipientCoverageComplete?: boolean;
  };
  accesses: CertificationHierarchyAccessView[];
  evaluations: CertificationEvaluationDto[];
  accessDeviations: CertificationAccessDeviationDto[];
  incidents?: CertificationPersonIncident[];
  maxEvidenceAttachmentBytes: number;
};

// Contrato del origen de datos desacoplado de la UI
export interface ICertificationHierarchyDataSource {
  fetchNodePage(
    runId: string,
    parentKey: string,
    page: number,
    pageSize: number,
    signal?: AbortSignal,
    applicationKey?: string,
  ): Promise<CertificationHierarchyNodePage>;

  fetchOrphanAccounts(
    runId: string,
    page: number,
    pageSize: number,
    sortBy?: string | null,
    sortDir?: string | null,
    signal?: AbortSignal,
  ): Promise<CertificationOrphanAccountPage>;

  fetchPersonSummary(
    runId: string,
    nodeKey: string,
    personPublicId: EntityId,
    signal?: AbortSignal,
  ): Promise<CertificationPersonReadSummary>;

  fetchAnnotations(
    runId: string,
    itemId: string,
    signal?: AbortSignal,
  ): Promise<CertificationItemAnnotation[]>;

  createAnnotation(
    runId: string,
    itemId: string,
    comment: string,
    file?: File | null,
    signal?: AbortSignal,
  ): Promise<CertificationItemAnnotation>;

  downloadAttachment(
    runId: string,
    itemId: string,
    annotationNumber: number,
    signal?: AbortSignal,
  ): Promise<{ blob: Blob; fileName?: string }>;
}
