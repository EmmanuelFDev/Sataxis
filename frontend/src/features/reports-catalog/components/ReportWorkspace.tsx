import { AdvancedFiltersButton } from '@/shared/ui/Buttons/AdvancedFiltersButton';
import { KpiStrip, type KpiMetricItem } from '@/shared/ui/KpiStrip/KpiStrip';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { BreadcrumbActionGroup, BreadcrumbActions } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import { ReportRunPreview } from './ReportRunPreview';
import { ReportExportAction } from './ReportExportAction';
import { ReportColumnsAction } from './ReportColumnsAction';
import { resolveReportCategoryIcon } from './reportCategoryIcon';
import type { ReportAppliedFilter, ReportColumn, ReportExportCapabilities, ReportFilter, ReportPaginationState, ReportPreview, ReportRunDto, ReportSortDirection, ReportSortState } from '../reportsCatalogTypes';
import { reportKpiPresentation } from '../reportKpiPresentation';
import { ReportKpiValue } from './ReportKpiValue';

interface ReportWorkspaceProps {
  canExport?: boolean;
  reportCode: string;
  title: string;
  description: string;
  category?: string;
  selectedColumnCount: number;
  exportFormat: string;
  exportCapabilities: ReportExportCapabilities;
  exportColumns: ReportColumn[];
  selectedExportColumns: string[];
  defaultExportColumns?: string[];
  previewColumns: ReportColumn[];
  generating: boolean;
  exporting: boolean;
  locked?: boolean;
  reportRun: ReportRunDto | null;
  preview: ReportPreview | null;
  appliedFilters: ReportAppliedFilter[];
  filterDefinitions: ReportFilter[];
  filterValues: Record<string, string>;
  quickSearchFilter?: string;
  quickSearchPlaceholder?: string;
  statusFilter?: string;
  showStatusFilterInFilterMenu?: boolean;
  sort: ReportSortState;
  onSortChange: (field: string, direction: ReportSortDirection | null) => void;
  onFilterChange: (name: string, value: string, displayLabel?: string) => void;
  onDateRangeChange: (from: string, to: string) => void;
  onConfigure: () => void;
  configureLabel?: string;
  onToggleExportColumn: (key: string) => void;
  onSelectAllExportColumns: () => void;
  onRequiredExportColumns: () => void;
  onExportFormatChange: (format: string) => void;
  onApplyExportColumns: (columns: string[]) => void | Promise<void>;
  onExport: () => void | Promise<void>;
  pagination: ReportPaginationState;
  onPageChange: (page: number, pageSize: number) => void;
  onRefresh: () => void;
}

function reportKpiLabel(label: string) {
  const visibleLabel = label.toLocaleLowerCase('es-AR') === 'personas' ? 'Identidades' : label;
  return visibleLabel.replace(/_/g, ' ').toUpperCase();
}

const KPI_PRIORITY: Record<string, number> = {
  avance: 0,
  '% sin desvíos': 0,
  correctos: 0,
  completados: 0,
  ejecutadas: 0,
  'sin desvíos': 0,
  remediados: 0,
  errores: 1,
  'con error': 1,
  'con desvío': 1,
  'no evaluables': 1,
  'críticos/altos': 1,
  pendientes: 1,
  abiertos: 1,
  desvíos: 1,
  advertencias: 1,
};

// El acceso al Centro de reportes se conserva implementado para poder reactivarlo,
// pero por ahora no forma parte de las acciones operativas de la vista.
const REPORT_CENTER_ACTION_ENABLED = false;

function reportKpiPriority(label: string) {
  return KPI_PRIORITY[label.toLocaleLowerCase('es-AR')] ?? 2;
}

export function ReportWorkspace({
  reportCode,
  title,
  description,
  category,
  selectedColumnCount,
  exportFormat,
  exportCapabilities,
  exportColumns,
  selectedExportColumns,
  defaultExportColumns,
  previewColumns,
  generating,
  exporting,
  locked = false,
  reportRun,
  preview,
  appliedFilters,
  filterDefinitions,
  filterValues,
  quickSearchFilter,
  quickSearchPlaceholder,
  statusFilter,
  showStatusFilterInFilterMenu,
  sort,
  onSortChange,
  onFilterChange,
  onDateRangeChange,
  onConfigure,
  configureLabel = 'Configurar',
  onToggleExportColumn,
  onExportFormatChange,
  onApplyExportColumns,
  onExport,
  pagination,
  onPageChange,
  onRefresh,
  canExport = true,
}: ReportWorkspaceProps) {
  const actionRegistrationKey = JSON.stringify({
    canExport,
    title,
    selectedColumnCount,
    exportFormat,
    locked,
    exporting,
    exportCapabilities,
    selectedExportColumns,
    filters: appliedFilters,
  });
  const reportSummaryItems: KpiMetricItem[] = preview?.kind === 'json'
    && preview.data.kpis
    && typeof preview.data.kpis === 'object'
    ? Object.entries(preview.data.kpis)
      .filter(([label]) => {
        const normalized = label.trim().toLocaleLowerCase('es-AR');
        if (normalized === 'eventos' || normalized === 'evento') return false;
        return !(reportCode === 'PLATFORM_CHANGE_EVIDENCE' && normalized === 'filas');
      })
      .map(([label, value], index) => ({ label, value, index }))
      .sort((left, right) => reportKpiPriority(left.label) - reportKpiPriority(right.label) || left.index - right.index)
      .map(({ label, value }) => {
        const presentation = reportKpiPresentation(reportCode, label, value);
        return {
          label: reportKpiLabel(label),
          value: <ReportKpiValue presentation={presentation} />,
        };
      })
    : [];

  const summaryItems: KpiMetricItem[] = reportSummaryItems;

  return (
    <>
      <BreadcrumbActions key={actionRegistrationKey} title={title}>
        <BreadcrumbActionGroup>
          {REPORT_CENTER_ACTION_ENABLED && (
            <AdvancedFiltersButton
              label={configureLabel}
              showText
              onClick={onConfigure}
            />
          )}
          <ReportColumnsAction
            columns={exportColumns}
            selectedColumns={selectedExportColumns}
            defaultColumns={defaultExportColumns}
            disabled={locked || exporting}
            onToggleColumn={onToggleExportColumn}
            onApply={onApplyExportColumns}
          />
          {canExport && <ReportExportAction
            format={exportFormat}
            capabilities={exportCapabilities}
            disabled={locked}
            pending={exporting}
            onFormatChange={onExportFormatChange}
            onExport={onExport}
          />}
        </BreadcrumbActionGroup>
      </BreadcrumbActions>

      <div className="flex min-h-0 flex-1 flex-col gap-2 overflow-hidden">
        <PageHeader
          title={title}
          description={description}
          icon={
            <IconBadge
              icon={resolveReportCategoryIcon(category, 'size-5')}
              textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
              bgColor="bg-[#e4eafd]"
              className="rounded-lg shrink-0"
            />
          }
          BorderBottom={false}
        />

        <KpiStrip
          items={summaryItems}
          gap="gap-8"
          className="min-h-[52px] shrink-0 !flex-nowrap overflow-x-auto border-b border-soft px-2 pb-3 pt-1"
          isLoading={generating || !preview}
          skeletonCount={5}
        />

        <div className="flex min-h-0 flex-1 flex-col overflow-hidden px-0 pb-2">
          <ReportRunPreview
            reportCode={reportCode}
            reportRun={reportRun}
            preview={preview}
            loading={generating}
            pendingColumns={previewColumns}
            filterDefinitions={filterDefinitions}
            filterValues={filterValues}
            quickSearchFilter={quickSearchFilter}
            quickSearchPlaceholder={quickSearchPlaceholder}
            statusFilter={statusFilter}
            showStatusFilterInFilterMenu={showStatusFilterInFilterMenu}
            onFilterChange={onFilterChange}
            onDateRangeChange={onDateRangeChange}
            sort={sort}
            onSortChange={onSortChange}
            onHideColumns={keys => keys.forEach(onToggleExportColumn)}
            pagination={pagination}
            onPageChange={onPageChange}
            onRefresh={locked || exporting ? undefined : onRefresh}
          />
        </div>
      </div>
    </>
  );
}
