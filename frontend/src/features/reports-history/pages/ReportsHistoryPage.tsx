import { useResourcePermission } from '@/features/auth/AuthContext';
import { useCanDownloadReport } from '@/features/reports-catalog/hooks/useReportAccess';
import { useMemo } from 'react';
import { FileClock } from 'lucide-react';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { FeedbackMessages } from '@/shared/components/FeedbackMessages';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { KpiStrip, type KpiMetricItem } from '@/shared/ui/KpiStrip/KpiStrip';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import { useReportHistoryNavigation } from '../hooks/useReportHistoryNavigation';
import { ReportsHistoryDetail } from '../components/ReportsHistoryDetail';
import { createReportsHistoryColumns } from '../components/reportsHistoryColumns';
import { useReportsHistory } from '../hooks/useReportsHistory';
import { reportKpiPresentation } from '../../reports-catalog/reportKpiPresentation';
import { ReportKpiValue } from '../../reports-catalog/components/ReportKpiValue';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { reportPeriodPresets } from '../../reports-catalog/reportPeriodPresets';

const statusOptions = [
  { label: 'Todos', value: 'all' },
  { label: 'Completados', value: 'Completed' },
  { label: 'En ejecución', value: 'Running' },
  { label: 'Pendientes', value: 'Pending' },
  { label: 'Fallidos', value: 'Failed' },
  { label: 'Cancelados', value: 'Cancelled' },
];

const formatOptions = [
  { value: 'PDF', label: 'PDF' },
  { value: 'EXCEL', label: 'Excel' },
  { value: 'CSV', label: 'CSV' },
  { value: 'HTML', label: 'HTML' },
  { value: 'JSON', label: 'JSON' },
  { value: 'TXT', label: 'Texto' },
];

export function ReportsHistoryPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps) {
  const canRead = useResourcePermission('ReportRun.Read');
  return canRead ? <AuthorizedReportsHistoryPage pageSize={pageSize} /> : (
    <PageContainer><p className="p-4 text-secondary-color">No tenés permiso para consultar el historial de exportaciones.</p></PageContainer>
  );
}

function AuthorizedReportsHistoryPage({ pageSize }: { pageSize: number }) {
  const canDownload = useCanDownloadReport();
  const history = useReportsHistory(pageSize);
  const { manager, error: selectionError } = useReportHistoryNavigation();

  const tableFilters = useMemo<TableFilterDefinition[]>(() => [
    {
      id: 'entity',
      label: 'Pertenece a',
      kind: 'single-select',
      value: history.entityFilter,
      emptyValue: '',
      options: history.entityOptions,
      onValueChange: history.setEntityFilter,
      buscador: true,
    },
    {
      id: 'requested-period',
      label: 'Período solicitado',
      kind: 'date-range',
      value: history.requestedPeriod,
      onValueChange: history.setRequestedPeriod,
      presets: reportPeriodPresets(),
      modalTitle: 'Filtrar por fecha de solicitud',
      modalSubtitle: 'Incluye las exportaciones solicitadas dentro del período seleccionado.',
    },
    {
      id: 'completed-period',
      label: 'Período finalizado',
      kind: 'date-range',
      value: history.completedPeriod,
      onValueChange: history.setCompletedPeriod,
      presets: reportPeriodPresets(),
      modalTitle: 'Filtrar por fecha de finalización',
      modalSubtitle: 'Incluye las exportaciones finalizadas dentro del período seleccionado.',
    },
    {
      id: 'format',
      label: 'Formato',
      kind: 'single-select',
      value: history.formatFilter,
      emptyValue: '',
      options: formatOptions,
      onValueChange: history.setFormatFilter,
    },
  ], [
    history.completedPeriod,
    history.entityFilter,
    history.entityOptions,
    history.formatFilter,
    history.requestedPeriod,
    history.setCompletedPeriod,
    history.setEntityFilter,
    history.setFormatFilter,
    history.setRequestedPeriod,
  ]);

  const columns = useMemo(() => createReportsHistoryColumns({
    sort: history.sort,
    onSort: history.changeSort,
    onView: row => { void manager.openView(row); },
    onDownload: canDownload ? row => { void history.download(row); } : undefined,
    downloadingId: history.downloadingId,
  }), [canDownload, history.changeSort, history.download, history.downloadingId, history.sort, manager.openView]);

  const completedOnPage = history.items.filter(row => row.status.toLowerCase() === 'completed').length;
  const runningOnPage = history.items.filter(row => ['running', 'pending'].includes(row.status.toLowerCase())).length;
  const failedOnPage = history.items.filter(row => row.status.toLowerCase() === 'failed').length;
  const reportTypesOnPage = new Set(history.items.map(row => row.reportCode)).size;
  const kpis: KpiMetricItem[] = [
    ['Exportaciones', history.total],
    ['Tipos de reporte en página', reportTypesOnPage],
    ['Completadas en página', completedOnPage],
    ['En proceso en página', runningOnPage],
    ['Fallidas en página', failedOnPage],
  ].map(([label, value]) => ({
    label,
    value: <ReportKpiValue presentation={reportKpiPresentation('REPORTS_HISTORY', String(label), value)} />,
  }));
  const hasActiveFilters = Boolean(
    history.search || history.statusFilter || history.formatFilter || history.entityFilter
    || history.requestedPeriod.from || history.requestedPeriod.to
    || history.completedPeriod.from || history.completedPeriod.to,
  );

  return (
    <PageContainer className="flex h-full min-h-0 flex-col overflow-hidden">
      <SplitLayout
        manager={manager}
        pageHeader={(
          <>
            <PageHeader
              title="Historial de reportes"
              description="Consulta las exportaciones procesadas, su configuración y el archivo histórico generado."
              icon={(
                <IconBadge
                  icon={<FileClock size={20} />}
                  textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
                  bgColor="bg-[#e4eafd]"
                  className="shrink-0 rounded-lg"
                />
              )}
              BorderBottom={false}
              padding="pt-2 pb-2"
            />
            <KpiStrip
              items={kpis}
              isLoading={history.loading}
              skeletonCount={5}
              gap="gap-8"
              className="shrink-0 border-b border-soft px-2 pb-3 pt-1"
            />
            <FeedbackMessages messages={[{
              key: 'reports-history-error',
              variant: 'error',
              value: history.runsQuery.error ? (
                <>
                  <span>
                    {history.runsQuery.error instanceof Error
                      ? history.runsQuery.error.message
                      : 'No se pudo cargar el historial de reportes.'}
                  </span>
                  <button type="button" className="inlineRetryButton" onClick={() => history.runsQuery.refetch()}>
                    Reintentar
                  </button>
                </>
              ) : '',
            }, { key: 'selected-report-error', variant: 'error', value: selectionError }]} />
          </>
        )}
        rows={history.items}
        columns={columns}
        getRowId={row => row.id}
        total={history.total}
        page={history.page}
        pageSize={history.pageSize}
        pageSizeOptions={[10, 25, 50, 100]}
        onPageChange={history.changePage}
        editSlot={manager.selectedId ? (
          <ReportsHistoryDetail
            key={manager.selectedId}
            id={String(manager.selectedId)}
            downloadingId={history.downloadingId}
            onDownload={history.download}
          />
        ) : null}
        editTitle={manager.selectedItem
          ? manager.selectedItem.reportName
          : 'Detalle del reporte'}
        layoutMode="fullscreen"
        expandedMaxWidth="full"
        rowHeight="auto"
        loading={history.loading}
        paginationMode="normal"
        showColumnHeaders
        showListHeader={false}
        entitySingular="reporte"
        entityPlural="reportes"
        hasActiveFilters={hasActiveFilters}
        onClearFilters={history.clearFilters}
        searchSlot={(
          <SearchInput
            value={history.search}
            onSearchChange={history.setSearch}
            placeholder="Buscar reporte, ejecución o contexto..."
          />
        )}
        filterSlot={(
          <div className="flex flex-wrap items-center gap-2">
            <PillGroup
              groups={{
                id: 'status',
                value: history.statusFilter || 'all',
                onChange: value => history.setStatusFilter(value === 'all' ? '' : value),
                options: statusOptions,
              }}
              maxVisible={3}
              wrap={false}
            />
            <TableFilters filters={tableFilters} />
          </div>
        )}
        actionsSlot={(
          <RefreshButton
            onRefresh={history.refresh}
            loading={history.loading}
          />
        )}
      />
    </PageContainer>
  );
}
