import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { AppliedFilterPillItem } from '@/shared/ui/AppliedFilterPills/AppliedFilterPills';

export type ReportFilterType =
  | 'date'
  | 'text'
  | 'select'
  | 'multi-select'
  | 'application'
  | 'account'
  | 'connector'
  | 'person'
  | 'sys-user'
  | 'technical-platform'
  | 'organization-unit'
  | 'organization-unit-type'
  | 'position'
  | 'labor-role'
  | 'company'
  | 'cost-center';
export type ReportValueKind = 'Text' | 'Semantic' | 'Boolean' | 'Date' | 'DateTime' | 'Number' | 'List' | 'Technical';
export type ReportValueDomain =
  | 'AuditAction'
  | 'AuditModule'
  | 'AuditEntity'
  | 'AuditCategory'
  | 'AuditEventType'
  | 'AuditResult'
  | 'Result'
  | 'Status'
  | 'Severity'
  | 'Criticality'
  | 'AccessComparison'
  | 'EvidenceStatus'
  | 'LoadType'
  | 'CertificationTarget'
  | 'MaterializationMode'
  | 'QueryScope'
  | 'ApplicationMode'
  | 'Boolean'
  | 'Privilege'
  | 'DeviationType'
  | 'DeviationOrigin'
  | 'EmploymentStatus'
  | 'CertificationDecision'
  | 'VerificationStatus'
  | 'OperationStatus'
  | 'PlatformProvider'
  | 'PlatformChangeOperation'
  | 'PlatformEvidenceStatus';
export type ReportColumn = {
  key: string;
  label: string;
  valueKind?: ReportValueKind;
  valueDomain?: ReportValueDomain | null;
  emptyValue?: string;
  technical?: boolean;
  required?: boolean;
  sortable?: boolean;
  filterable?: boolean;
  filterType?: ReportFilterType;
  filterOptions?: { value: string; label: string; group?: string }[];
};
export type ReportFilter = {
  name: string;
  label: string;
  type: ReportFilterType;
  placeholder?: string;
  options?: { value: string; label: string; description?: string; group?: string }[];
  buscador?: boolean;
  valueDomain?: ReportValueDomain | null;
  optionsSource?: 'backend';
  group?: 'configuration' | 'additional';
  section?: string;
  defaultValue?: string;
};
export type ReportFilterOption = { value: string; label: string; description?: string; group?: string };
export type ReportAppliedFilter = AppliedFilterPillItem;
export type ReportSortDirection = 'asc' | 'desc';
export type ReportSortState = { field: string; direction: ReportSortDirection } | null;
export type ReportTemplate = {
  code: string;
  name: string;
  category: string;
  description: string;
  purpose: string;
  audience: string;
  defaultExportFormat: string;
  filters: ReportFilter[];
  columns: ReportColumn[];
  defaultColumns: string[];
  defaultSort?: Exclude<ReportSortState, null>;
  quickSearchFilter?: string;
  quickSearchPlaceholder?: string;
  statusFilter?: string;
  showStatusFilterInFilterMenu?: boolean;
  additionalColumnFilters?: boolean;
  governedOperation?: GovernedOperationSummary;
  pendingOperations?: GovernedOperationSummary[];
};

export type ReportDefinition = {
  id: string;
  code: string;
  name: string;
  isActive: boolean;
  isDeleted: boolean;
  deletionPending: boolean;
  deletionTaskId?: string | null;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
};

export type CustomReport = {
  id: string;
  name: string;
  description: string;
  sourceCode: string;
  selectedColumns: string[];
  filters: Record<string, string>;
  exportFormat: string;
};

export type ReportCenterDraft =
  | {
      mode: 'catalog';
      templateCode: string;
      filters: Record<string, string>;
      selectedColumns: string[];
      exportFormat: string;
    }
  | {
      mode: 'custom';
      report: CustomReport;
    };

export type ReportRunDto = {
  id: string;
  runNumber: string;
  reportCode: string;
  format: string;
  status: string;
  contentType: string;
  error?: string;
};

export type ReportRun = ReportRunDto & {
  content?: string;
  requestedAt?: string;
  completedAt?: string;
  filtersJson?: string;
};

export type ReportGenerationInput = {
  reportCode: string;
  title: string;
  sourceCode?: string;
  selectedColumns: string[];
  filters: Record<string, string>;
  exportFormat: string;
  download: boolean;
};

export type GenerateReportRequest = {
  reportCode: string;
  format: string;
  dateFrom?: string;
  dateTo?: string;
  filtersJson: string;
};

export type ReportQueryRequest = Omit<GenerateReportRequest, 'format'> & {
  page: number;
  pageSize: number;
  sortBy?: string;
  sortDir?: ReportSortDirection;
};

export type ReportViewResult = {
  requestId: string;
  status: string;
  message: string;
  page?: ReportPageDto | null;
};

export type ReportExportCapabilities = {
  availableFormats: string[];
  bulkOnly: boolean;
  message: string;
  maximumDocumentRows: number;
  maximumDocumentCells: number;
  maximumPdfColumns: number;
};

export type ReportPageDto = {
  reportCode: string;
  title: string;
  generatedAt: string;
  timeZone: string;
  dateFrom?: string | null;
  dateTo?: string | null;
  kpis: Record<string, string>;
  columns: ReportColumn[];
  availableColumns: ReportColumn[];
  items: Record<string, string>[];
  total: number;
  page: number;
  pageSize: number;
  exportCapabilities?: ReportExportCapabilities;
};

export type ReportExportRequest = GenerateReportRequest & { requestId: string };
export type ReportExportStatus = 'Pending' | 'Running' | 'Completed' | 'Failed' | 'Cancelled';
export type ReportExportResult = {
  reportId: string;
  queueItemId: string;
  status: ReportExportStatus;
  message: string;
  format: string;
  contentType: string;
};

export type ReportPaginationState = {
  page: number;
  pageSize: number;
  total: number;
};

export type ReportJsonPreviewResult = {
  reportCode: string;
  title: string;
  generatedAt: string;
  timeZone: string;
  dateFrom?: string | null;
  dateTo?: string | null;
  kpis: Record<string, string>;
  columns?: ReportColumn[];
  availableColumns?: ReportColumn[];
  total?: number;
  rows: Record<string, string>[];
};

type ReportPreviewMetadata = {
  title: string;
  sourceCode: string;
  format: string;
  runNumber: string;
  status: string;
  columnCount: number;
};

export type ReportPreview =
  | ({ kind: 'json'; data: ReportJsonPreviewResult } & ReportPreviewMetadata)
  | ({ kind: 'pdf'; content: string } & ReportPreviewMetadata)
  | ({ kind: 'html'; html: string } & ReportPreviewMetadata)
  | ({ kind: 'text'; content: string } & ReportPreviewMetadata)
  | ({ kind: 'generated' } & ReportPreviewMetadata)
  | { kind: 'error'; title: string; message: string };

export type ViewMode = 'catalog' | 'custom';
