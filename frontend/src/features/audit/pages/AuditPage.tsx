import { useCanExportReport } from '@/features/reports-catalog/hooks/useReportAccess';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { useMemo, useState } from 'react';
import { ScrollText } from 'lucide-react';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { DataTableGroupingControl } from '@/shared/ui/DataTable';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import { reportPeriodPresets } from '@/features/reports-catalog/reportPeriodPresets';
import { AuditDetail } from '../components/AuditDetail';
import {
  AUDIT_GROUPING_OPTIONS,
  AUDIT_STATUS_ROW_GROUPING,
  type AuditGroupingMode,
} from '../components/auditGrouping';
import { createAuditColumns } from '../components/auditColumns';
import {
  categories,
  moduleOptions,
  type AuditCategory,
} from '../auditModel';
import { useAuditPage } from '../hooks/useAuditPage';
import type { PageSizeProps } from '@/shared/pagination';
import { ReportExportAction } from '@/features/reports-catalog/components/ReportExportAction';
import { useReportExportRequest } from '@/features/reports-catalog/hooks/useReportExportRequest';
import { auditActivityColumns } from '@/features/reports-catalog/report-columns/auditActivityColumns';
import { evaluateReportExportCapabilities } from '@/features/reports-catalog/reportExportCapacity';

const severityOptions = [
  { value: 'C', label: 'Crítico' },
  { value: 'E', label: 'Error' },
  { value: 'S', label: 'Severo' },
  { value: 'W', label: 'Advertencia' },
  { value: 'I', label: 'Informativo' },
];

const categoryFilterOptions = categories
  .filter(item => item.value !== 'all')
  .map(item => ({ value: item.value, label: item.label }));

const moduleFilterOptions = moduleOptions.filter(item => item.value !== '');

export function AuditPage({ pageSize = 20 }: PageSizeProps) {
  const canRead = useResourcePermission('AuditLog.Read');
  return canRead ? <AuthorizedAuditPage pageSize={pageSize} /> : (
    <PageContainer><p className="p-4 text-secondary-color">No tenés permiso para consultar la auditoría.</p></PageContainer>
  );
}

function AuthorizedAuditPage({ pageSize }: { pageSize: number }) {
  const canReadDetails = useResourcePermission('AuditLog.ReadDetails');
  const canExportAudit = useResourcePermission('AuditLog.Export');
  const canExport = canExportAudit && canReadDetails;
  const canReadTechnical = useResourcePermission('AuditLog.ReadTechnical');
  const [includeTechnical, setIncludeTechnical] = useState(false);
  const audit = useAuditPage(pageSize, includeTechnical && canReadTechnical);
  const [groupingMode, setGroupingMode] = useState<AuditGroupingMode>('status');
  const [exportFormat, setExportFormat] = useState('EXCEL');
  const reportExport = useReportExportRequest();
  const canExportReport = useCanExportReport('AUD_ACTIVITY');
  const exportColumns = useMemo(() => auditActivityColumns.map(column => column.key), []);
  const exportCapabilities = useMemo(
    () => evaluateReportExportCapabilities(audit.total, exportColumns.length),
    [audit.total, exportColumns.length],
  );
  const periodPresets = useMemo(() => reportPeriodPresets(), []);

  const columns = useMemo(() => createAuditColumns({
    sort: audit.sort,
    onSort: audit.changeSort,
    onView: audit.selectRow,
  }), [audit.changeSort, audit.selectRow, audit.sort]);

  const tableFilters = useMemo<TableFilterDefinition[]>(() => [
    {
      id: 'period',
      label: 'Período',
      kind: 'date-range',
      value: {
        from: audit.filters.from.slice(0, 10),
        to: audit.filters.to.slice(0, 10),
      },
      presets: periodPresets,
      modalTitle: 'Período de auditoría',
      modalSubtitle: 'Seleccioná el rango de fechas de los eventos a consultar',
      onValueChange: range => audit.applyFilters({
        ...audit.filters,
        from: range.from,
        to: range.to,
      }),
    },
    {
      id: 'category',
      label: 'Categoría',
      kind: 'single-select',
      value: audit.filters.category,
      emptyValue: 'all',
      options: categoryFilterOptions,
      onValueChange: value => audit.applyFilters({
        ...audit.filters,
        category: value as AuditCategory,
      }),
    },
    {
      id: 'module',
      label: 'Módulo',
      kind: 'single-select',
      value: audit.filters.module,
      emptyValue: '',
      buscador: true,
      searchPlaceholder: 'Buscar módulo...',
      options: moduleFilterOptions,
      onValueChange: value => audit.applyFilters({
        ...audit.filters,
        module: value,
      }),
    },
    {
      id: 'severity',
      label: 'Severidad',
      kind: 'single-select',
      value: audit.filters.severity,
      emptyValue: '',
      options: severityOptions,
      onValueChange: value => audit.applyFilters({
        ...audit.filters,
        severity: value,
      }),
    },
    {
      id: 'correlationId',
      label: 'Correlación técnica',
      kind: 'text',
      value: audit.filters.correlationId,
      placeholder: 'Pegá el identificador de soporte',
      onValueChange: value => audit.applyFilters({
        ...audit.filters,
        correlationId: value,
      }),
    },
  ], [audit.applyFilters, audit.filters, periodPresets]);

  return (
    <PageContainer className="flex h-full min-h-0 flex-col overflow-hidden">
      <SplitLayout
        pageHeader={(
          <PageHeader
            title="Auditoría de actividad"
            description={audit.activeCategory.description}
            icon={(
              <IconBadge
                icon={<ScrollText size={20} />}
                textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
                bgColor="bg-[#e4eafd]"
                className="shrink-0 rounded-lg"
              />
            )}
          />
        )}
        rows={audit.rows}
        breadcrumbActionsSlot={canExport && canExportReport ? (
          <ReportExportAction
            format={exportFormat}
            capabilities={exportCapabilities}
            disabled={audit.loading || audit.total === 0 || (includeTechnical && canReadTechnical)}
            pending={reportExport.exporting}
            onFormatChange={setExportFormat}
            onExport={() => reportExport.exportReport({
              reportCode: 'AUD_ACTIVITY',
              title: 'Auditoría de actividad',
              format: exportFormat,
              selectedColumns: exportColumns,
              filters: audit.reportContext,
            })}
          />
        ) : undefined}
        columns={columns}
        getRowId={row => row.id}
        total={audit.total}
        page={audit.page}
        pageSize={audit.pageSize}
        pageSizeOptions={[10, 25, 50, 100]}
        onPageChange={audit.onPageChange}
        manager={audit.detailManager}
        editSlot={row => <AuditDetail row={row} onCopy={audit.copySupportDetail} />}
        editTitle="Detalle de auditoría"
        layoutMode="drawer"
        drawerWidth={640}
        drawerStorageKey="audit-detail-v2"
        hasTabs
        detailHeaderBorder
        rowHeight="auto"
        loading={audit.loading}
        paginationMode="normal"
        showColumnHeaders
        showListHeader={false}
        entitySingular="evento"
        entityPlural="eventos"
        hasActiveFilters={audit.hasActiveFilters}
        onClearFilters={audit.clearFilters}
        rowGrouping={groupingMode === 'status' ? AUDIT_STATUS_ROW_GROUPING : undefined}
        searchSlot={(
          <SearchInput
            value={audit.search}
            onSearchChange={audit.changeSearch}
            placeholder="Buscar usuario, acción, código o entidad..."
          />
        )}
        filterSlot={(
          <div className="flex flex-wrap items-center gap-2">
            <PillGroup
              groups={{
                id: 'result',
                value: audit.filters.result || 'all',
                onChange: value => audit.changeResult(value === 'all' ? '' : value),
                options: [
                  { label: 'Todos', value: 'all' },
                  { label: 'Correctos', value: 'Success' },
                  { label: 'Errores', value: 'Failed' },
                  { label: 'Advertencias', value: 'Warning' },
                  { label: 'Cancelados', value: 'Cancelled' },
                ],
              }}
              maxVisible={3}
              wrap={false}
            />
            <TableFilters filters={tableFilters} />
            {canReadTechnical && <label className="inline-flex items-center gap-2 text-sm text-secondary-color">
              <input type="checkbox" checked={includeTechnical} onChange={event => setIncludeTechnical(event.target.checked)} />
              Incluir eventos técnicos
            </label>}
          </div>
        )}
        actionsSlot={(
          <div className="flex items-center gap-1">
            <DataTableGroupingControl
              value={groupingMode}
              options={AUDIT_GROUPING_OPTIONS}
              onChange={setGroupingMode}
            />
            <RefreshButton onRefresh={audit.refresh} loading={audit.loading} />
          </div>
        )}
      />
    </PageContainer>
  );
}
