import { useResourcePermission } from '@/features/auth/AuthContext';
import { useMemo, useState } from 'react';
import { Save } from 'lucide-react';
import Button from '@/components/ui/AxisButton/Button';
import { useCatalogEntityNavigation } from '@/shared/hooks/useCatalogEntityNavigation';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { ReportCatalogError } from '../components/ReportCatalogError';
import { ReportCatalogSidebar } from '../components/ReportCatalogSidebar';
import { ReportCenterDrawer, type ReportCenterTab } from '../components/ReportCenterDrawer';
import { ReportDefinitionViewDrawer } from '../components/ReportDefinitionViewDrawer';
import { ReportWorkspace } from '../components/ReportWorkspace';
import { CustomReportBuilder, ReportCatalogBuilder } from '../components/ModernReportWorkbenchPanels';
import { useReportsCatalog } from '../hooks/useReportsCatalog';
import {
  createDraft,
  defaultColumnsFor,
  initialFiltersFor,
  isTechnicalColumn,
  mergeReportColumnMetadata,
  reportPresentationColumns,
} from '../reportCatalogModel';
import { evaluateReportExportCapabilities } from '../reportExportCapacity';
import type { CustomReport, ReportCenterDraft, ReportColumn, ViewMode } from '../reportsCatalogTypes';

function columnsInSelectionOrder(columns: ReportColumn[], selectedKeys: string[]): ReportColumn[] {
  const columnsByKey = new Map(columns.map(column => [column.key, column]));
  return selectedKeys.flatMap(key => {
    const column = columnsByKey.get(key);
    return column ? [column] : [];
  });
}

function cloneCustomReport(report: CustomReport): CustomReport {
  return {
    ...report,
    filters: { ...report.filters },
    selectedColumns: [...report.selectedColumns],
  };
}

export function ReportsCatalogPage() {
  const canRead = useResourcePermission('ReportCenter.Read');
  const canReadDefinition = useResourcePermission('ReportDefinition.Read');
  if (canRead) return <AuthorizedReportsCatalogPage />;
  if (canReadDefinition) return <StandaloneReportDefinition />;
  return (
    <PageContainer><p className="p-4 text-secondary-color">No tenés permiso para consultar el Centro de reportes.</p></PageContainer>
  );
}

function StandaloneReportDefinition() {
  const { navigation, clearSelection } = useCatalogEntityNavigation('reportDefinitionId');
  return (
    <PageContainer>
      {navigation.id
        ? <ReportDefinitionViewDrawer id={String(navigation.id)} onClose={clearSelection} />
        : <p className="p-4 text-secondary-color">No tenés permiso para consultar el Centro de reportes.</p>}
    </PageContainer>
  );
}

function AuthorizedReportsCatalogPage() {
  const catalog = useReportsCatalog();
  const canReadDefinition = useResourcePermission('ReportDefinition.Read');
  const definitionNavigation = useCatalogEntityNavigation('reportDefinitionId');
  const [reportCenterOpen, setReportCenterOpen] = useState(false);
  const [reportCenterTab, setReportCenterTab] = useState<ReportCenterTab>('reports');
  const [draftMode, setDraftMode] = useState<ViewMode>(catalog.mode);
  const [draftTemplateCode, setDraftTemplateCode] = useState(catalog.selected.code);
  const [draftFilters, setDraftFilters] = useState<Record<string, string>>({ ...catalog.filters });
  const [draftColumns, setDraftColumns] = useState<string[]>([...catalog.selectedColumns]);
  const [draftExportFormat, setDraftExportFormat] = useState(catalog.exportFormat);
  const [draftCustomReport, setDraftCustomReport] = useState<CustomReport>(() => cloneCustomReport(catalog.customDraft));

  const draftTemplate = catalog.availableTemplates.find(item => item.code === draftTemplateCode)
    ?? catalog.availableTemplates[0]
    ?? catalog.selected;
  const draftCustomSource = catalog.customSourceOptions.find(item => item.code === draftCustomReport.sourceCode)
    ?? catalog.customSourceOptions[0]
    ?? draftTemplate;
  const draftRuntimeColumns = draftTemplate.code === catalog.selected.code && catalog.preview?.kind === 'json'
    ? catalog.preview.data.availableColumns ?? catalog.preview.data.columns ?? []
    : [];
  const draftTemplateColumns = mergeReportColumnMetadata(draftTemplate.columns, draftRuntimeColumns)
    .filter(column => catalog.showInternalCodes || !isTechnicalColumn(column));
  const draftCustomColumns = draftCustomSource.columns.filter(column => catalog.showInternalCodes || !isTechnicalColumn(column));
  const draftLocked = Boolean(
    draftMode === 'catalog'
    && draftTemplate.governedOperation
    && hasActiveGovernedOperationWork(draftTemplate.governedOperation),
  );
  const drawerCustomReports = useMemo(() => (
    !catalog.customSourceOptions.some(source => source.code === draftCustomReport.sourceCode)
      || catalog.customReports.some(report => report.id === draftCustomReport.id)
      ? catalog.customReports
      : [draftCustomReport, ...catalog.customReports]
  ), [catalog.customReports, catalog.customSourceOptions, draftCustomReport]);

  const activeFormat = catalog.mode === 'catalog' ? catalog.exportFormat : catalog.customDraft.exportFormat;
  const activePreviewColumns = catalog.mode === 'catalog'
    ? columnsInSelectionOrder(catalog.visibleTemplateColumns,
      reportPresentationColumns(catalog.selected, catalog.filters, catalog.selectedColumns))
    : columnsInSelectionOrder(catalog.visibleCustomColumns,
      reportPresentationColumns(catalog.sourceForCustom, catalog.customDraft.filters, catalog.customDraft.selectedColumns));
  const activeColumnCount = catalog.preview?.kind === 'json'
    ? catalog.preview.data.columns?.length ?? activePreviewColumns.length
    : activePreviewColumns.length;
  const activeExportColumns = catalog.mode === 'catalog'
    ? catalog.visibleTemplateColumns
    : catalog.visibleCustomColumns;
  const requiredExportColumns = activeExportColumns.filter(column => column.required).map(column => column.key);
  const configuredExportColumns = catalog.mode === 'catalog' ? catalog.selectedColumns : catalog.customDraft.selectedColumns;
  const selectedExportColumns = [...new Set([
    ...requiredExportColumns,
    ...configuredExportColumns.filter(key => activeExportColumns.some(column => column.key === key)),
  ])];
  const activeExportCapabilities = evaluateReportExportCapabilities(
    catalog.pagination.total,
    selectedExportColumns.length,
    catalog.exportCapabilities,
  );
  const draftUsesActiveResult = draftMode === catalog.mode && (
    draftMode === 'catalog'
      ? draftTemplate.code === catalog.selected.code
      : draftCustomReport.id === catalog.customDraft.id
  );
  const draftSelectedColumnCount = draftMode === 'catalog'
    ? draftColumns.length
    : draftCustomReport.selectedColumns.length;
  const draftExportCapabilities = evaluateReportExportCapabilities(
    draftUsesActiveResult ? catalog.pagination.total : 0,
    draftSelectedColumnCount,
    catalog.exportCapabilities,
  );
  const activeTitle = catalog.mode === 'catalog' ? catalog.selected.name : catalog.customDraft.name;
  const activeDescription = catalog.mode === 'catalog' ? catalog.selected.description : catalog.customDraft.description;
  const activeTemplate = catalog.mode === 'catalog'
    ? catalog.selected
    : catalog.customSourceOptions.find(item => item.code === catalog.customDraft.sourceCode) ?? catalog.selected;

  const generatePreview = () => catalog.mode === 'catalog'
    ? catalog.generateTemplate(false)
    : catalog.generateCustom(false);
  const refreshPreview = () => catalog.preview
    ? catalog.changePage(catalog.pagination.page, catalog.pagination.pageSize)
    : generatePreview();
  const exportReport = () => catalog.mode === 'catalog'
    ? catalog.generateTemplate(true)
    : catalog.generateCustom(true);
  const applyAndExportReport = () => exportReport();
  const defaultExportColumns = defaultColumnsFor(activeTemplate);
  const toggleExportColumn = (key: string) => catalog.mode === 'catalog'
    ? catalog.toggleTemplateColumn(key)
    : catalog.toggleCustomColumn(key);
  const selectAllExportColumns = () => catalog.mode === 'catalog'
    ? catalog.selectAllTemplateColumns()
    : catalog.selectAllCustomColumns(activeExportColumns.map(column => column.key));
  const selectRequiredExportColumns = () => {
    const required = activeExportColumns.filter(column => column.required).map(column => column.key);
    const fallback = required.length > 0 ? required : [activeExportColumns[0]?.key].filter(Boolean);
    if (catalog.mode === 'catalog') catalog.clearOptionalTemplateColumns();
    else catalog.selectRequiredCustomColumns(fallback);
  };
  const setExportFormat = (format: string) => {
    if (catalog.mode === 'catalog') catalog.setExportFormat(format);
    else catalog.setCustomDraft(current => ({ ...current, exportFormat: format }));
  };

  const openReportCenter = () => {
    setDraftMode(catalog.mode);
    setDraftTemplateCode(catalog.selected.code);
    setDraftFilters({ ...catalog.filters });
    setDraftColumns([...catalog.selectedColumns]);
    setDraftExportFormat(catalog.exportFormat);
    setDraftCustomReport(cloneCustomReport(catalog.customDraft));
    setReportCenterTab('configuration');
    setReportCenterOpen(true);
  };

  const selectDraftTemplate = (code: string) => {
    const next = catalog.availableTemplates.find(item => item.code === code) ?? draftTemplate;
    setDraftTemplateCode(next.code);
    setDraftFilters(initialFiltersFor(next, catalog.systemLocalNow));
    setDraftColumns(defaultColumnsFor(next));
    setDraftExportFormat(next.defaultExportFormat);
  };

  const selectDraftCustomReport = (report: CustomReport) => {
    setDraftCustomReport(cloneCustomReport(report));
  };

  const setDraftCustomSource = (sourceCode: string) => {
    const source = catalog.customSourceOptions.find(item => item.code === sourceCode)
      ?? catalog.customSourceOptions[0]
      ?? draftTemplate;
    setDraftCustomReport(createDraft(source, catalog.systemLocalNow));
  };

  const toggleDraftTemplateColumn = (key: string) => {
    const column = draftTemplateColumns.find(item => item.key === key);
    if (!column || (column.required && draftColumns.includes(key))) return;
    setDraftColumns(current => {
      const next = current.includes(key) ? current.filter(item => item !== key) : [...current, key];
      return next.length > 0 ? next : current;
    });
  };

  const toggleDraftCustomColumn = (key: string) => {
    const column = draftCustomColumns.find(item => item.key === key);
    if (!column || (column.required && draftCustomReport.selectedColumns.includes(key))) return;
    setDraftCustomReport(current => {
      const next = current.selectedColumns.includes(key)
        ? current.selectedColumns.filter(item => item !== key)
        : [...current.selectedColumns, key];
      return next.length > 0 ? { ...current, selectedColumns: next } : current;
    });
  };

  const selectRequiredColumns = (columns: typeof draftTemplateColumns) => {
    const required = columns.filter(column => column.required).map(column => column.key);
    return required.length > 0 ? required : [columns[0]?.key].filter(Boolean);
  };

  const saveDraftCustomReport = () => {
    if (!catalog.customSourceOptions.some(source => source.code === draftCustomReport.sourceCode)) return;
    const normalized = catalog.saveCustomReport(draftCustomReport, false);
    setDraftCustomReport(cloneCustomReport(normalized));
  };

  const applyReportTypeSelection = async (
    selection: { mode: 'catalog'; code: string } | { mode: 'custom'; report: CustomReport },
  ) => {
    let draft: ReportCenterDraft;
    if (selection.mode === 'catalog') {
      const template = catalog.availableTemplates.find(item => item.code === selection.code) ?? draftTemplate;
      draft = {
          mode: 'catalog',
          templateCode: template.code,
          filters: initialFiltersFor(template, catalog.systemLocalNow),
          selectedColumns: defaultColumnsFor(template),
          exportFormat: template.defaultExportFormat,
        };
    } else {
      draft = { mode: 'custom', report: cloneCustomReport(selection.report) };
    }
    await catalog.applyReportCenterDraft(draft);
    setReportCenterOpen(false);
  };

  const applyReportCenter = async () => {
    const draft: ReportCenterDraft = draftMode === 'catalog'
      ? {
          mode: 'catalog',
          templateCode: draftTemplate.code,
          filters: draftFilters,
          selectedColumns: draftColumns,
          exportFormat: draftExportFormat,
        }
      : { mode: 'custom', report: draftCustomReport };
    await catalog.applyReportCenterDraft(draft);
    setReportCenterOpen(false);
  };

  if (catalog.definitionsLoading) return <PageContainer />;
  const showWorkspace = catalog.reportAvailable && !catalog.requestedReportDenied;
  if (!showWorkspace && !definitionNavigation.navigation.id) return (
    <PageContainer>
      {catalog.error
        ? <ReportCatalogError error={catalog.error} onRetry={() => void catalog.refreshDefinitions()} />
        : <p className="p-4 text-secondary-color">El reporte no está disponible para tus permisos actuales.</p>}
    </PageContainer>
  );

  return (
    <PageContainer className="flex h-full min-h-0 flex-col overflow-hidden">
      {catalog.error && catalog.preview?.kind !== 'error' && (
        <div className="px-4 pt-4 lg:px-6 lg:pt-6">
          <ReportCatalogError error={catalog.error} onRetry={() => void generatePreview()} />
        </div>
      )}

      {showWorkspace && <ReportWorkspace
        canExport={catalog.canExport}
        reportCode={activeTemplate.code}
        title={activeTitle}
        description={activeDescription}
        category={catalog.mode === 'custom' ? 'Personalizado' : activeTemplate.category}
        selectedColumnCount={activeColumnCount}
        exportFormat={activeFormat}
        exportCapabilities={activeExportCapabilities}
        exportColumns={activeExportColumns}
        selectedExportColumns={selectedExportColumns}
        defaultExportColumns={defaultExportColumns}
        previewColumns={activePreviewColumns}
        generating={catalog.generating}
        exporting={catalog.exporting}
        locked={catalog.mode === 'catalog' && catalog.selectedLocked}
        reportRun={catalog.reportRun}
        preview={catalog.preview}
        appliedFilters={catalog.appliedFilters}
        filterDefinitions={catalog.activeFilterDefinitions}
        filterValues={catalog.appliedFilterValues}
        quickSearchFilter={activeTemplate.quickSearchFilter}
        quickSearchPlaceholder={activeTemplate.quickSearchPlaceholder}
        statusFilter={activeTemplate.statusFilter}
        showStatusFilterInFilterMenu={activeTemplate.showStatusFilterInFilterMenu}
        sort={catalog.appliedSort}
        onSortChange={catalog.applyTableSort}
        onFilterChange={catalog.applyTableFilter}
        onDateRangeChange={catalog.applyTableDateRange}
        onConfigure={openReportCenter}
        configureLabel="Centro de reportes"
        onToggleExportColumn={toggleExportColumn}
        onSelectAllExportColumns={selectAllExportColumns}
        onRequiredExportColumns={selectRequiredExportColumns}
        onExportFormatChange={setExportFormat}
        onApplyExportColumns={catalog.applyColumnsAndRegenerate}
        onExport={applyAndExportReport}
        pagination={catalog.pagination}
        onPageChange={(page, pageSize) => void catalog.changePage(page, pageSize)}
        onRefresh={() => void refreshPreview()}
      />}

      <ReportCenterDrawer
        open={reportCenterOpen && showWorkspace}
        activeTab={reportCenterTab}
        applying={catalog.generating}
        applyDisabled={draftLocked || (draftMode === 'custom' && (!draftCustomReport.name.trim()
          || !catalog.customSourceOptions.some(source => source.code === draftCustomReport.sourceCode)))}
        onTabChange={setReportCenterTab}
        onClose={() => setReportCenterOpen(false)}
        onApply={applyReportCenter}
        footerExtraActions={draftMode === 'custom' ? (
          <Button type="button" variant="secondary" size="sm" onClick={saveDraftCustomReport}>
            <Save className="size-3.5" />
            Guardar definición
          </Button>
        ) : undefined}
        reportsContent={(
          <ReportCatalogSidebar
            mode={draftMode}
            selectedTemplateCode={draftTemplate.code}
            selectedCustomReportId={draftCustomReport.id}
            groupedTemplates={catalog.grouped}
            customReports={drawerCustomReports}
            onModeChange={setDraftMode}
            onSelectTemplate={selectDraftTemplate}
            onSelectCustomReport={selectDraftCustomReport}
            onAcceptSelection={selection => { void applyReportTypeSelection(selection); }}
          />
        )}
        configurationContent={draftMode === 'catalog' ? (
          <ReportCatalogBuilder
            selected={draftTemplate}
            requestedContextLabel={draftTemplate.code === catalog.selected.code ? catalog.requestedContextLabel : ''}
            showInternalCodes={catalog.showInternalCodes}
            columns={draftTemplateColumns}
            selectedColumns={draftColumns}
            exportFormat={draftExportFormat}
            exportCapabilities={draftExportCapabilities}
            filters={draftFilters}
            updateFilter={(name, value) => setDraftFilters(current => ({ ...current, [name]: value }))}
            locked={draftLocked}
            onToggleColumn={toggleDraftTemplateColumn}
            onSelectAllColumns={() => setDraftColumns(draftTemplateColumns.map(column => column.key))}
            onSelectRequiredColumns={() => setDraftColumns(selectRequiredColumns(draftTemplateColumns))}
            onExportFormatChange={setDraftExportFormat}
          />
        ) : (
          <CustomReportBuilder
            customDraft={draftCustomReport}
            setCustomDraft={setDraftCustomReport}
            customSourceOptions={catalog.customSourceOptions}
            setCustomSource={setDraftCustomSource}
            sourceForCustom={draftCustomSource}
            updateCustomFilter={(name, value) => setDraftCustomReport(current => ({
              ...current,
              filters: { ...current.filters, [name]: value },
            }))}
            columns={draftCustomColumns}
            selectedColumns={draftCustomReport.selectedColumns}
            exportFormat={draftCustomReport.exportFormat}
            exportCapabilities={draftExportCapabilities}
            onToggleColumn={toggleDraftCustomColumn}
            onSelectAllColumns={() => setDraftCustomReport(current => ({
              ...current,
              selectedColumns: draftCustomColumns.map(column => column.key),
            }))}
            onSelectRequiredColumns={() => setDraftCustomReport(current => ({
              ...current,
              selectedColumns: selectRequiredColumns(draftCustomColumns),
            }))}
            onExportFormatChange={format => setDraftCustomReport(current => ({ ...current, exportFormat: format }))}
          />
        )}
      />

      {definitionNavigation.navigation.id && !canReadDefinition &&
        <p className="p-4 text-secondary-color">No tenés permiso para consultar la definición del reporte.</p>}
      {canReadDefinition && definitionNavigation.navigation.id && (
        <ReportDefinitionViewDrawer
          key={String(definitionNavigation.navigation.id)}
          id={String(definitionNavigation.navigation.id)}
          onClose={definitionNavigation.clearSelection}
        />
      )}
    </PageContainer>
  );
}
