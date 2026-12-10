import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
export type ReportRun = {
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  id: string;
  runNumber: string;
  reportCode: string;
  reportName: string;
  entityType: string;
  entityLabel: string;
  format: string;
  status: string;
  contentType: string;
  requestedAt?: string | null;
  completedAt?: string | null;
  dateFrom?: string | null;
  dateTo?: string | null;
  filtersJson?: string | null;
  content?: string;
  error?: string | null;
};

export type ReportRunListResponse = {
  items: ReportRun[];
  total: number;
  page: number;
  pageSize: number;
  entityOptions: Array<{ value: string; label: string }>;
};

export type ReportFormat = "HTML" | "PDF" | "CSV" | "EXCEL" | "JSON" | string;
