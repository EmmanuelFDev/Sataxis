import { useEffect, useMemo, useState } from 'react';
import { AlertCircle, CheckCircle2, FileText } from 'lucide-react';
import { EmptyState } from '@/shared/ui/EmptyState';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { PdfPreview } from '@/shared/ui/PdfPreview/PdfPreview';
import type {
  ReportColumn,
  ReportJsonPreviewResult,
  ReportPaginationState,
  ReportPreview,
  ReportSortDirection,
  ReportSortState,
} from '../../reportsCatalogTypes';
import { ReportDataTable } from './ReportDataTable';
import {
  AuditActivityReportDrawer,
  readAuditActivityReportDetail,
  type AuditActivityReportDetail,
} from './AuditActivityReportDrawer';
import { approvalReportRowGrouping, type ApprovalReportGroupingMode } from './approvalReportGrouping';
import { resolveReportTableColumns } from './resolveReportTableColumns';
import { reportTableProfile } from './reportTableProfiles';
import type { ReportTableRow } from './reportTableTypes';

interface TablePreviewProps {
  data: ReportJsonPreviewResult;
  preview: Exclude<ReportPreview, { kind: 'error' }> | null;
  loading: boolean;
  pendingColumns: ReportColumn[];
  sort: ReportSortState;
  onSortChange: (field: string, direction: ReportSortDirection | null) => void;
  onHideColumns?: (keys: string[]) => void;
  pagination: ReportPaginationState;
  onPageChange: (page: number, pageSize: number) => void;
  filterValues: Record<string, string>;
  approvalGrouping: ApprovalReportGroupingMode;
}

function ReportContractError() {
  return <div className="flex min-h-[300px] flex-1 items-center justify-center p-6 text-center">
    <div className="flex max-w-md flex-col items-center gap-2">
      <AlertCircle className="size-8 text-placeholder-color" />
      <strong className="text-sm text-primary-color">El reporte no declaró las columnas de la vista.</strong>
      <p className="text-xs text-secondary-color">La respuesta no cumple el contrato de presentación canónica y no puede inferirse desde los datos.</p>
    </div>
  </div>;
}

function JsonReportView({
  data,
  preview,
  loading,
  pendingColumns,
  sort,
  onSortChange,
  onHideColumns,
  pagination,
  onPageChange,
  filterValues,
  approvalGrouping,
}: TablePreviewProps) {
  const [auditDetail, setAuditDetail] = useState<AuditActivityReportDetail | null>(null);
  const rows = useMemo<ReportTableRow[]>(() => data.rows.map((row, index) => ({
    ...row,
    _rowId: `${preview?.runNumber ?? 'consulta-pendiente'}_${index}`,
  })), [data.rows, preview?.runNumber]);

  const responseColumns = data.columns ?? [];
  const columns = useMemo(
    () => resolveReportTableColumns(data.reportCode, responseColumns, pendingColumns),
    [data.reportCode, pendingColumns, responseColumns],
  );
  const missingColumnContract = !loading && responseColumns.length === 0 && pendingColumns.length === 0;
  const rowGrouping = useMemo(
    () => approvalReportRowGrouping(data.reportCode, filterValues.detalle, approvalGrouping, rows),
    [approvalGrouping, data.reportCode, filterValues.detalle, rows],
  );
  const tableProfile = reportTableProfile(data.reportCode);
  const isAuditActivity = data.reportCode.toUpperCase() === 'AUD_ACTIVITY';

  useEffect(() => {
    setAuditDetail(null);
  }, [data.generatedAt, data.reportCode]);

  if (missingColumnContract) return <ReportContractError />;

  return <div className="flex h-full min-h-0 flex-1 flex-col gap-3">
    <div className="flex h-full min-h-0 flex-1 flex-col gap-2 overflow-hidden">
      <ReportDataTable
        key={data.reportCode}
        horizontalNavigation={tableProfile.horizontalNavigation}
        rows={rows}
        columns={columns}
        loading={loading}
        sort={sort}
        onSortChange={onSortChange}
        onHideColumns={onHideColumns}
        onRowClick={isAuditActivity
          ? row => setAuditDetail(readAuditActivityReportDetail(row))
          : undefined}
        rowGrouping={rowGrouping}
      />
      {(rows.length > 0 || loading && preview !== null) && <Pagination
        page={pagination.page}
        pageSize={pagination.pageSize}
        total={pagination.total}
        loading={loading}
        itemLabel="registros"
        pageSizeOptions={[10, 20, 50, 100]}
        onPageChange={onPageChange}
      />}
    </div>
    {isAuditActivity && (
      <AuditActivityReportDrawer detail={auditDetail} onClose={() => setAuditDetail(null)} />
    )}
  </div>;
}

function InitialReportLoading(props: Omit<TablePreviewProps, 'data' | 'preview'> & { reportCode?: string }) {
  const columns = props.pendingColumns.length > 0
    ? props.pendingColumns
    : [{ key: 'resultado', label: 'Resultado' }];
  return <JsonReportView
    {...props}
    data={{
      reportCode: props.reportCode ?? '',
      title: '',
      generatedAt: '',
      timeZone: '',
      kpis: {},
      columns,
      availableColumns: columns,
      total: 0,
      rows: [],
    }}
    preview={null}
    pendingColumns={columns}
  />;
}

export function ReportPreviewContent({
  preview,
  loading,
  reportCode,
  pendingColumns,
  sort,
  onSortChange,
  onHideColumns,
  pagination,
  onPageChange,
  filterValues = {},
  approvalGrouping = 'request',
}: {
  preview: ReportPreview | null;
  loading: boolean;
  reportCode?: string;
  pendingColumns: ReportColumn[];
  sort: ReportSortState;
  onSortChange: (field: string, direction: ReportSortDirection | null) => void;
  onHideColumns?: (keys: string[]) => void;
  pagination: ReportPaginationState;
  onPageChange: (page: number, pageSize: number) => void;
  filterValues?: Record<string, string>;
  approvalGrouping?: ApprovalReportGroupingMode;
}) {
  const tableProps = {
    loading,
    pendingColumns,
    sort,
    onSortChange,
    onHideColumns,
    pagination,
    onPageChange,
    filterValues,
    approvalGrouping,
  };
  if (loading && !preview) return <InitialReportLoading {...tableProps} reportCode={reportCode} />;

  if (!preview) {
    return (
      <EmptyState
        size="lg"
        className="w-full flex-1"
        icon={<FileText className="size-8" />}
        title="Este reporte todavía no fue generado."
        description="Seleccioná otro reporte o aplicá una configuración para volver a consultar el resultado."
      />
    );
  }

  switch (preview.kind) {
    case 'error':
      return (
        <InlineCallout tone="danger" title={`No se pudo generar ${preview.title}.`}>
          <p className="text-secondary-color">La ejecución no pudo completarse. La causa queda disponible para soporte y auditoría.</p>
          <details className="mt-2">
            <summary className="cursor-pointer font-medium text-primary-color hover:underline">Ver detalle técnico del error</summary>
            <pre className="mt-2 overflow-auto whitespace-pre-wrap rounded bg-black/5 p-2.5 font-mono text-[11px] dark:bg-white/5">{preview.message}</pre>
          </details>
        </InlineCallout>
      );
    case 'json':
      return <JsonReportView data={preview.data} preview={preview} {...tableProps} />;
    case 'pdf':
      return <div className="flex flex-col gap-3"><div className="h-[520px] overflow-hidden rounded-lg border border-soft">
        <PdfPreview content={preview.content} className="h-full w-full" />
      </div></div>;
    case 'html':
      return <iframe
        title={`Vista previa de ${preview.title}`}
        srcDoc={preview.html}
        sandbox=""
        className="h-[520px] w-full rounded-lg border border-soft bg-white"
      />;
    case 'text':
      return <pre className="max-h-[460px] overflow-auto whitespace-pre-wrap rounded-lg border border-soft bg-muted/30 p-4 font-mono text-xs text-primary-color">
        {preview.content}
      </pre>;
    case 'generated':
      return (
        <EmptyState
          size="md"
          iconTone="success"
          className="w-full flex-1"
          icon={<CheckCircle2 className="size-8" />}
          title="La exportación fue generada con éxito."
          description="El archivo fue procesado por el servidor y queda registrado en el historial de ejecuciones."
        />
      );
    default: {
      const exhaustive: never = preview;
      return exhaustive;
    }
  }
}
