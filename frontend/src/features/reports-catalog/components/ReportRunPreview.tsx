import type {
  ReportColumn,
  ReportFilter,
  ReportPaginationState,
  ReportPreview,
  ReportRunDto,
  ReportSortDirection,
  ReportSortState,
} from '../reportsCatalogTypes';
import { ReportExecutionDiagnostic } from './report-preview/ReportExecutionDiagnostic';
import { ReportPreviewContent } from './report-preview/ReportPreviewContent';
import { ReportPreviewToolbar } from './report-preview/ReportPreviewToolbar';
import { DataTableGroupingControl } from '@/shared/ui/DataTable';
import { useState } from 'react';
import {
  DEFAULT_APPROVAL_REPORT_GROUPING,
  type ApprovalReportGroupingMode,
} from './report-preview/approvalReportGrouping';

const APPROVAL_GROUPING_OPTIONS = [
  {
    value: 'none',
    label: 'Sin agrupación',
    description: 'Muestra cada decisión de forma continua.',
  },
  {
    value: 'request',
    label: 'ID de solicitud',
    description: 'Separa las decisiones que pertenecen a la misma solicitud.',
  },
] as const;

export interface ReportRunPreviewProps {
  reportCode?: string;
  reportRun: ReportRunDto | null;
  preview: ReportPreview | null;
  loading?: boolean;
  pendingColumns?: ReportColumn[];
  filterDefinitions?: ReportFilter[];
  filterValues?: Record<string, string>;
  quickSearchFilter?: string;
  quickSearchPlaceholder?: string;
  statusFilter?: string;
  showStatusFilterInFilterMenu?: boolean;
  onFilterChange?: (name: string, value: string, displayLabel?: string) => void;
  onDateRangeChange?: (from: string, to: string) => void;
  sort?: ReportSortState;
  onSortChange?: (field: string, direction: ReportSortDirection | null) => void;
  onHideColumns?: (keys: string[]) => void;
  pagination?: ReportPaginationState;
  onPageChange?: (page: number, pageSize: number) => void;
  onRefresh?: () => void;
}

export function ReportRunPreview({
  reportCode,
  reportRun,
  preview,
  loading = false,
  pendingColumns = [],
  filterDefinitions = [],
  filterValues = {},
  quickSearchFilter,
  quickSearchPlaceholder,
  statusFilter,
  showStatusFilterInFilterMenu,
  onFilterChange = () => undefined,
  onDateRangeChange = () => undefined,
  sort = null,
  onSortChange = () => undefined,
  onHideColumns,
  pagination = { page: 1, pageSize: 20, total: 0 },
  onPageChange = () => undefined,
  onRefresh,
}: ReportRunPreviewProps) {
  const effectiveReportCode = reportCode ?? reportRun?.reportCode ?? '';
  const [approvalGrouping, setApprovalGrouping] = useState<ApprovalReportGroupingMode>(DEFAULT_APPROVAL_REPORT_GROUPING);
  const showApprovalGrouping = effectiveReportCode === 'APPROVAL_HISTORY'
    && filterValues.detalle !== 'solicitudes';

  return <section className="flex h-full min-h-0 flex-1 flex-col gap-3">
    <ReportPreviewToolbar
      reportCode={effectiveReportCode}
      loading={loading}
      filterDefinitions={filterDefinitions}
      filterValues={filterValues}
      quickSearchFilter={quickSearchFilter}
      quickSearchPlaceholder={quickSearchPlaceholder}
      statusFilter={statusFilter}
      showStatusFilterInFilterMenu={showStatusFilterInFilterMenu}
      onFilterChange={onFilterChange}
      onDateRangeChange={onDateRangeChange}
      onRefresh={onRefresh}
      groupingControl={showApprovalGrouping ? (
        <DataTableGroupingControl
          value={approvalGrouping}
          options={APPROVAL_GROUPING_OPTIONS}
          onChange={setApprovalGrouping}
        />
      ) : undefined}
    />
    <ReportExecutionDiagnostic reportRun={reportRun} />
    <ReportPreviewContent
      preview={preview}
      loading={loading}
      reportCode={effectiveReportCode}
      filterValues={filterValues}
      approvalGrouping={approvalGrouping}
      pendingColumns={pendingColumns}
      sort={sort}
      onSortChange={onSortChange}
      onHideColumns={onHideColumns}
      pagination={pagination}
      onPageChange={onPageChange}
    />
  </section>;
}
