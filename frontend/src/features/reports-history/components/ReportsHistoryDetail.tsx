import { useCanDownloadReport } from '@/features/reports-catalog/hooks/useReportAccess';
import { Download, FileClock, LoaderCircle } from 'lucide-react';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { KpiStrip, type KpiMetricItem } from '@/shared/ui/KpiStrip/KpiStrip';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { DetailActions, SplitHeaderButton } from '@/shared/ui/SplitLayout/SplitHeaderButton';
import { ReportExecutionDiagnostic } from '../../reports-catalog/components/report-preview/ReportExecutionDiagnostic';
import type { ReportRunDto } from '../../reports-catalog/reportsCatalogTypes';
import { ArchivedReportPreview } from './ArchivedReportPreview';
import type { ReportRun } from '../domain/reportRunTypes';
import {
  formatLabel,
  friendlyReportCode,
  hasDownloadableEvidence,
  parseStringFilters,
  reportRunMeta,
  translateStatus,
} from '../domain/reportRunPresentation';
import { useReportRunDetail } from '../hooks/useReportRunDetail';
import { reportTemplates } from '../../reports-catalog/reportCatalogDefinitions';

interface ReportsHistoryDetailProps {
  id: string;
  downloadingId: string | null;
  onDownload: (row: ReportRun) => void;
}

export function ReportsHistoryDetail({
  id,
  downloadingId,
  onDownload,
}: ReportsHistoryDetailProps) {
  const canOpenFiles = useCanDownloadReport();
  const detail = useReportRunDetail(id);
  const run = detail.run;
  const filters = run ? parseStringFilters(run) : {};
  const meta = run ? reportRunMeta(run) : null;
  const title = filters.customReportName || run?.reportName || friendlyReportCode(run?.reportCode ?? '');
  const canDownload = Boolean(run && hasDownloadableEvidence(run));

  const kpis: KpiMetricItem[] = run ? [
    { label: 'Estado', value: translateStatus(run.status) },
    { label: 'Formato', value: formatLabel(run.format, run.contentType) },
    {
      label: 'Solicitado',
      value: <DateCell value={run.requestedAt} fallback="-" className="text-sm font-medium" />,
      className: 'min-w-[170px]',
    },
    {
      label: 'Finalizado',
      value: <DateCell value={run.completedAt} fallback="-" className="text-sm font-medium" />,
      className: 'min-w-[170px]',
    },
    { label: 'Ejecución', value: run.runNumber },
  ] : [];

  const template = run ? reportTemplates.find(item => item.code === run.reportCode) : null;
  const description = template?.description
    || (meta?.context && meta.context !== title ? meta.context : '')
    || 'Configuración y resultado de la exportación seleccionada.';

  const reportRun: ReportRunDto | null = run ? {
    id: run.id,
    runNumber: run.runNumber,
    reportCode: run.reportCode,
    format: run.format,
    status: run.status,
    contentType: run.contentType,
    error: run.error ?? undefined,
  } : null;

  return (
    <>
      {canOpenFiles && <DetailActions key={`${id}:${canDownload}:${downloadingId ?? ''}`}>
        <SplitHeaderButton
          title={canDownload ? 'Descargar archivo histórico' : 'El archivo todavía no está disponible'}
          disabled={!canDownload || downloadingId !== null}
          className="enabled:!text-primary-color enabled:hover:!bg-background-muted"
          onClick={() => { if (run) onDownload(run); }}
        >
          {downloadingId === run?.id
            ? <LoaderCircle className="size-4 animate-spin" />
            : <Download className="size-4" />}
        </SplitHeaderButton>
      </DetailActions>}

      <div className="flex h-full min-h-0 flex-1 flex-col gap-2 overflow-hidden px-2 pt-2">
        <PageHeader
          title={title || 'Detalle de exportación'}
          description={description}
          icon={(
            <IconBadge
              icon={<FileClock size={20} />}
              textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
              bgColor="bg-[#e4eafd]"
              className="shrink-0 rounded-lg"
            />
          )}
          BorderBottom={false}
          padding="pt-0 pb-2"
        />

        <OperationalAlerts
          governedOperations={run?.governedOperations ?? []}
          pendingOperations={run?.pendingOperations}
        />
        <KpiStrip
          items={kpis}
          isLoading={detail.runQuery.isLoading}
          skeletonCount={5}
          gap="gap-8"
          className="shrink-0 !flex-nowrap overflow-x-auto px-2 pb-3 pt-1"
        />

        <div className="flex min-h-0 flex-1 flex-col overflow-hidden px-2 pb-2">
          <ReportExecutionDiagnostic reportRun={reportRun} />
          {canOpenFiles ? <ArchivedReportPreview
            run={run}
            file={detail.artifactQuery.data}
            workbook={detail.workbookQuery.data}
            loading={detail.runQuery.isLoading || detail.artifactQuery.isLoading || detail.workbookQuery.isLoading}
            error={(detail.runQuery.error || detail.artifactQuery.error || detail.workbookQuery.error) as Error | null}
            isWorkbook={detail.isWorkbook}
            sheet={detail.sheet}
            onSheetChange={detail.changeSheet}
            onPageChange={detail.changePage}
          /> : <p className="p-4 text-secondary-color">Tenés acceso a los datos de la ejecución. Para abrir el archivo hace falta el permiso Abrir archivos.</p>}
        </div>
      </div>
    </>
  );
}
