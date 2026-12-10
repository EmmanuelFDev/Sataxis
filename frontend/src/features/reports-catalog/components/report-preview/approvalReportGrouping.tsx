import type { DataTableRowGrouping } from '@/shared/ui/DataTable/DataTable.types';
import type { ReportTableRow } from './reportTableTypes';

export type ApprovalReportGroupingMode = 'none' | 'request';
export const DEFAULT_APPROVAL_REPORT_GROUPING: ApprovalReportGroupingMode = 'none';

function approvalGroupId(row: ReportTableRow): string {
  return row.solicitud?.trim() || row._rowId;
}

function approvalGroupTitle(row: ReportTableRow): string {
  const requestId = row.solicitud?.trim();
  const visibleRequestId = requestId && /^[0-9a-f]{8}-[0-9a-f-]{27}$/i.test(requestId)
    ? requestId.slice(0, 8)
    : requestId;
  const operation = row.accion?.trim() || 'Solicitud de aprobación';
  const resource = row.recurso?.trim();
  const context = resource ? `${operation} · ${resource}` : operation;
  return visibleRequestId ? `Solicitud ${visibleRequestId} · ${context}` : context;
}

export function approvalReportRowGrouping(
  reportCode: string,
  detailMode: string | undefined,
  groupingMode: ApprovalReportGroupingMode,
  rows: ReportTableRow[],
): DataTableRowGrouping<ReportTableRow> | undefined {
  if (
    reportCode !== 'APPROVAL_HISTORY'
    || detailMode === 'solicitudes'
    || groupingMode === 'none'
    || rows.length === 0
  ) {
    return undefined;
  }

  const groups = Array.from(new Map(rows.map(row => {
    const type = approvalGroupId(row);
    return [type, {
      type,
      title: approvalGroupTitle(row),
    }] as const;
  })).values());

  return {
    getRowType: approvalGroupId,
    groups,
    showCount: true,
  };
}
