import { useEffect, useMemo, useRef, useState } from 'react';
import { useLocation, useSearchParams } from 'react-router-dom';
import { useSystemTimeZone, utcToSystemDateTimeInput } from '../../../services/systemTimeZone';
import { resolveDisplayTimeZone } from '../../../services/displayTimeZone';
import { reportTemplates } from '../reportCatalogDefinitions';
import {
  buildReportFilterDefinitions,
  defaultColumnsFor,
  reportPresentationColumns,
  reportSortForFilters,
  appliedFiltersForReport,
  filtersForTemplate,
  groupByCategory,
  isTechnicalColumn,
  looksLikeGuid,
  mergeReportColumnMetadata,
  selectedColumnsForGeneration,
  showInternalCodesKey,
} from '../reportCatalogModel';
import type { CustomReport, ReportAppliedFilter, ReportCenterDraft, ReportSortDirection, ReportSortState, ReportTemplate, ViewMode } from '../reportsCatalogTypes';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useReportDefinitionsQuery } from './useReportDefinitionsQuery';
import { useCustomReports } from './useCustomReports';
import { usePaginatedReportGeneration } from './usePaginatedReportGeneration';
import { readReportsCatalogNavigationState } from '../reportsCatalogNavigation';

export function useReportsCatalog() {
  const systemTimeZone = useSystemTimeZone();
  const displayTimeZone = resolveDisplayTimeZone(systemTimeZone.data?.ianaId);
  const systemLocalNow = utcToSystemDateTimeInput(new Date(), displayTimeZone);
  const [searchParams, setSearchParams] = useSearchParams();
  const location = useLocation();
  const navigationState = readReportsCatalogNavigationState(location.state);
  const navigationContext = navigationState?.certification;

  const requestedCode = String(navigationState?.templateCode ?? searchParams.get('template') ?? searchParams.get('report') ?? searchParams.get('code') ?? '').toUpperCase();
  const rawRequestedCampaign = String(searchParams.get('campaign') ?? '').trim();
  const requestedCampaignId = String(navigationContext?.id ?? searchParams.get('campaignId') ?? searchParams.get('certificationCampaignId') ?? (looksLikeGuid(rawRequestedCampaign) ? rawRequestedCampaign : '')).trim();
  const requestedCampaign = String(navigationContext?.name ?? searchParams.get('campaignName') ?? (looksLikeGuid(rawRequestedCampaign) ? '' : rawRequestedCampaign)).trim();
  const requestedRunId = String(navigationContext?.runId ?? searchParams.get('runId') ?? '').trim();
  const sourceCode = requestedCode === 'CERTIFICATION_EXECUTIVE_SUMMARY' ? 'CERT_CAMPAIGN_RESULTS' : requestedCode;
  const contextTemplateCode = sourceCode || (requestedCampaignId || requestedRunId || requestedCampaign ? 'CERT_CAMPAIGN_RESULTS' : '');
  const requestedTemplate = reportTemplates.find(item => item.code.toUpperCase() === contextTemplateCode) ?? reportTemplates[0];
  const hasRequestedContext = Boolean(requestedCode || requestedCampaignId || requestedRunId || requestedCampaign);
  const requestedContextKey = hasRequestedContext
    ? [requestedTemplate.code, requestedRunId, requestedCampaignId, requestedCampaign].filter(Boolean).join('|')
    : '';
  const requestedContextLabel = requestedCampaign || requestedCampaignId || requestedRunId;
  const requestedContextFilterLabel = requestedCampaignId || requestedRunId
    ? requestedCampaign || requestedCampaignId || requestedRunId : '';

  const {
    availableTemplates, accessibleTemplates, exportableCodes, refresh, isLoading: definitionsLoading, error: definitionsError,
  } = useReportDefinitionsQuery();
  const runtimeTemplates = useMemo(() => {
    const direct = accessibleTemplates.find(item => item.code === contextTemplateCode);
    return direct && !availableTemplates.some(item => item.code === direct.code)
      ? [...availableTemplates, direct] : availableTemplates;
  }, [accessibleTemplates, availableTemplates, contextTemplateCode]);
  const requestedReportDenied = Boolean(contextTemplateCode
    && !runtimeTemplates.some(item => item.code === contextTemplateCode));

  const [mode, setMode] = useState<ViewMode>('catalog');
  const [selectedCode, setSelectedCode] = useState(requestedTemplate.code);
  const [exportFormat, setExportFormat] = useState(requestedTemplate.defaultExportFormat);
  const [filters, setFilters] = useState<Record<string, string>>(() => filtersForTemplate(requestedTemplate, {}, systemLocalNow));
  const [selectedColumns, setSelectedColumns] = useState<string[]>(() => defaultColumnsFor(requestedTemplate));
  const [showInternalCodes, setShowInternalCodes] = useState(() => localStorage.getItem(showInternalCodesKey) === 'true');
  const [appliedFilters, setAppliedFilters] = useState<ReportAppliedFilter[]>([]);
  const [appliedFilterState, setAppliedFilterState] = useState<Record<string, string>>(() => filtersForTemplate(requestedTemplate, {}, systemLocalNow));
  const [appliedSort, setAppliedSort] = useState<ReportSortState>(() =>
    reportSortForFilters(requestedTemplate, filtersForTemplate(requestedTemplate, {}, systemLocalNow)),
  );
  const appliedFilterValues = useRef<Record<string, string>>(filtersForTemplate(requestedTemplate, {}, systemLocalNow));
  const appliedFilterLabels = useRef<Record<string, string>>({});
  const [autoGeneratedContext, setAutoGeneratedContext] = useState('');
  const autoGeneratedSelection = useRef('');

  const selected = runtimeTemplates.find(item => item.code === selectedCode) ?? runtimeTemplates[0] ?? reportTemplates[0];
  const grouped = useMemo(() => groupByCategory(availableTemplates), [availableTemplates]);
  const customSourceOptions = useMemo(
    () => availableTemplates.filter(item => item.code !== 'CUSTOM_REPORT' && item.category.toLowerCase() !== 'personalizado'),
    [availableTemplates],
  );

  const {
    customReports,
    customDraft,
    setCustomDraft,
    setCustomSource,
    toggleCustomColumn,
    selectAllCustomColumns,
    selectRequiredCustomColumns,
    updateCustomFilter,
    saveCustomReport,
  } = useCustomReports({
    systemLocalNow,
    customSourceOptions,
  });

  const {
    reportRun,
    setReportRun,
    preview,
    setPreview,
    error: generationError,
    setError: setGenerationError,
    generating,
    exporting,
    exportCapabilities,
    generate,
    changePage,
    pagination,
  } = usePaginatedReportGeneration({
    availableTemplates: runtimeTemplates,
    exportableCodes,
    systemTimeZoneData: systemTimeZone.data,
    displayTimeZone,
    systemLocalNow,
  });

  const sourceForCustom = customSourceOptions.find(item => item.code === customDraft.sourceCode) ?? customSourceOptions[0] ?? reportTemplates[0];
  const runtimeColumnMetadata = preview?.kind === 'json' && preview.data.reportCode === selected.code
    ? preview.data.availableColumns ?? preview.data.columns ?? []
    : [];
  const resolvedTemplateColumns = mergeReportColumnMetadata(selected.columns, runtimeColumnMetadata);
  const visibleTemplateColumns = resolvedTemplateColumns.filter(column => showInternalCodes || !isTechnicalColumn(column));
  const visibleCustomColumns = sourceForCustom.columns.filter(column => showInternalCodes || !isTechnicalColumn(column));
  const activeFilterDefinitions = useMemo(
    () => mode === 'catalog'
      ? buildReportFilterDefinitions(selected)
      : buildReportFilterDefinitions(sourceForCustom),
    [mode, selected, sourceForCustom],
  );
  const presentationColumnsFor = (template: ReportTemplate, values: Record<string, string> = filters, columns?: string[]) =>
    selectedColumnsForGeneration(template, reportPresentationColumns(template, values, columns), showInternalCodes);

  function commitAppliedFilters(template: ReportTemplate, values: Record<string, string>, contextLabel = '') {
    appliedFilterValues.current = { ...values };
    setAppliedFilterState({ ...values });
    setAppliedFilters(appliedFiltersForReport(template, values, contextLabel, appliedFilterLabels.current));
    const sortColumn = template.columns.find(column => column.key === values.sortBy && column.sortable !== false);
    setAppliedSort(sortColumn
      ? { field: sortColumn.key, direction: values.sortDir === 'desc' ? 'desc' : 'asc' }
      : null);
  }

  function clearAppliedFilters(template?: ReportTemplate, values: Record<string, string> = {}) {
    appliedFilterValues.current = { ...values };
    appliedFilterLabels.current = {};
    setAppliedFilterState({ ...values });
    setAppliedFilters([]);
    const sortColumn = template?.columns.find(
      column => column.key === values.sortBy && column.sortable !== false,
    );
    setAppliedSort(sortColumn
      ? { field: sortColumn.key, direction: values.sortDir === 'desc' ? 'desc' : 'asc' }
      : null);
  }

  async function applyTableSort(field: string, direction: ReportSortDirection | null) {
    const template = mode === 'custom' ? sourceForCustom : selected;
    const sortable = template.columns.some(column => column.key === field && column.sortable !== false);
    const nextFilters = { ...appliedFilterValues.current };

    if (!direction || !sortable) {
      delete nextFilters.sortBy;
      delete nextFilters.sortDir;
    } else {
      nextFilters.sortBy = field;
      nextFilters.sortDir = direction;
    }

    commitAppliedFilters(template, nextFilters, mode === 'catalog' ? requestedContextFilterLabel : '');

    if (mode === 'custom') {
      setCustomDraft(current => ({ ...current, filters: nextFilters }));
      await generate({
        reportCode: 'CUSTOM_REPORT',
        title: customDraft.name,
        sourceCode: customDraft.sourceCode,
        selectedColumns: presentationColumnsFor(sourceForCustom, nextFilters, customDraft.selectedColumns),
        filters: nextFilters,
        exportFormat: customDraft.exportFormat,
        download: false,
      });
      return;
    }

    setFilters(nextFilters);
    await generate({
      reportCode: selected.code,
      title: requestedContextLabel ? `${selected.name} · ${requestedContextLabel}` : selected.name,
      selectedColumns: presentationColumnsFor(selected, nextFilters, selectedColumns),
      filters: nextFilters,
      exportFormat,
      download: false,
    });
  }

  async function applyTableFilters(nextFilters: Record<string, string>) {
    const template = mode === 'custom' ? sourceForCustom : selected;
    commitAppliedFilters(template, nextFilters, mode === 'catalog' ? requestedContextFilterLabel : '');

    if (mode === 'custom') {
      setCustomDraft(current => ({ ...current, filters: nextFilters }));
      await generate({
        reportCode: 'CUSTOM_REPORT',
        title: customDraft.name,
        sourceCode: customDraft.sourceCode,
        selectedColumns: selectedColumnsForGeneration(sourceForCustom, customDraft.selectedColumns, showInternalCodes),
        filters: nextFilters,
        exportFormat: customDraft.exportFormat,
        download: false,
      });
      return;
    }

    setFilters(nextFilters);
    await generate({
      reportCode: selected.code,
      title: requestedContextLabel ? `${selected.name} · ${requestedContextLabel}` : selected.name,
      selectedColumns: selectedColumnsForGeneration(selected, selectedColumns, showInternalCodes),
      filters: nextFilters,
      exportFormat,
      download: false,
    });
  }

  function applyTableFilter(name: string, value: string, displayLabel?: string) {
    if ((appliedFilterValues.current[name] ?? '') === value) return;
    if (value && displayLabel) appliedFilterLabels.current[name] = displayLabel;
    else delete appliedFilterLabels.current[name];
    void applyTableFilters({ ...appliedFilterValues.current, [name]: value });
  }

  function applyTableDateRange(from: string, to: string) {
    void applyTableFilters({ ...appliedFilterValues.current, dateFrom: from, dateTo: to });
  }

  useEffect(() => {
    if (runtimeTemplates.length > 0 && !runtimeTemplates.some(item => item.code === selectedCode)) {
      selectTemplate(runtimeTemplates[0].code, false);
    }
  }, [availableTemplates, runtimeTemplates, selectedCode]);

  useEffect(() => {
    if (contextTemplateCode && !requestedReportDenied && requestedTemplate.code !== selectedCode)
      selectTemplate(requestedTemplate.code, false);
  }, [contextTemplateCode, requestedReportDenied, requestedTemplate.code]);

  useEffect(() => {
    if (definitionsLoading || requestedReportDenied || !requestedContextKey
      || autoGeneratedContext === requestedContextKey || selectedCode !== requestedTemplate.code) return;
    const template = reportTemplates.find(item => item.code === selectedCode) ?? requestedTemplate;
    const baseFilters = filtersForTemplate(template, filters, systemLocalNow);
    if (requestedCampaignId) {
      Object.assign(baseFilters, { dateFrom: '', dateTo: '', campaignId: requestedCampaignId, certificationCampaignId: requestedCampaignId });
    }
    if (requestedRunId) {
      Object.assign(baseFilters, { dateFrom: '', dateTo: '', runId: requestedRunId, certificationCampaignRunId: requestedRunId });
    }
    if (requestedCampaignId || requestedRunId) {
      delete baseFilters.campaign;
      delete baseFilters.campaña;
      if (requestedCampaign) baseFilters.campaignName = requestedCampaign;
    } else if (requestedCampaign) {
      // Un nombre sin ID delimita el reporte y usa la única búsqueda visible.
      delete baseFilters.campaignName;
      baseFilters.campaña = requestedCampaign;
    }
    const title = requestedContextLabel ? `${template.name} · ${requestedContextLabel}` : template.name;
    setFilters(baseFilters);
    if (requestedCampaignId || requestedRunId || requestedCampaign) {
      commitAppliedFilters(template, baseFilters, requestedContextFilterLabel);
    } else {
      clearAppliedFilters(template, baseFilters);
    }
    setAutoGeneratedContext(requestedContextKey);
    void generate({
      reportCode: template.code,
      title,
      selectedColumns: presentationColumnsFor(template, baseFilters),
      filters: baseFilters,
      exportFormat,
      download: false,
    });
  }, [definitionsLoading, requestedContextKey, requestedReportDenied, selectedCode]);

  useEffect(() => {
    if (!systemTimeZone.data || definitionsLoading || hasRequestedContext || runtimeTemplates.length === 0) return;
    const selectionKey = `catalog:${selected.code}`;
    if (autoGeneratedSelection.current === selectionKey) return;
    autoGeneratedSelection.current = selectionKey;
    clearAppliedFilters(selected, filters);
    void generate({
      reportCode: selected.code,
      title: selected.name,
      selectedColumns: presentationColumnsFor(selected),
      filters,
      exportFormat,
      download: false,
    });
  }, [definitionsLoading, hasRequestedContext, selected.code, systemTimeZone.data?.ianaId]);

  useEffect(() => {
    const handler = () => setShowInternalCodes(localStorage.getItem(showInternalCodesKey) === 'true');
    window.addEventListener('storage', handler);
    window.addEventListener('sataxis-internal-codes-changed', handler as EventListener);
    return () => {
      window.removeEventListener('storage', handler);
      window.removeEventListener('sataxis-internal-codes-changed', handler as EventListener);
    };
  }, []);

  function updateFilter(name: string, value: string, displayLabel?: string) {
    if (value && displayLabel) appliedFilterLabels.current[name] = displayLabel;
    else if (!value) delete appliedFilterLabels.current[name];
    setFilters(current => ({ ...current, [name]: value }));
  }

  function removeAppliedFilter(key: string) {
    delete appliedFilterLabels.current[key];
    const certificationContextKeys = [
      'runId',
      'certificationCampaignRunId',
      'campaignId',
      'certificationCampaignId',
      'campaignName',
      'campaign',
    ];

    if (mode === 'custom') {
      const nextFilters = { ...appliedFilterValues.current, [key]: '' };
      setCustomDraft(current => ({ ...current, filters: nextFilters }));
      commitAppliedFilters(sourceForCustom, nextFilters);
      void generate({
        reportCode: 'CUSTOM_REPORT',
        title: customDraft.name,
        sourceCode: customDraft.sourceCode,
        selectedColumns: presentationColumnsFor(sourceForCustom, nextFilters, customDraft.selectedColumns),
        filters: nextFilters,
        exportFormat: customDraft.exportFormat,
        download: false,
      });
      return;
    }

    const nextFilters = { ...appliedFilterValues.current };
    if (key === 'certification-context') {
      for (const contextKey of certificationContextKeys) delete nextFilters[contextKey];
      const nextSearchParams = new URLSearchParams(searchParams);
      for (const contextKey of certificationContextKeys) nextSearchParams.delete(contextKey);
      setFilters(nextFilters);
      commitAppliedFilters(selected, nextFilters);
      setAutoGeneratedContext('');
      setSearchParams(nextSearchParams, {
        replace: true,
        state: { templateCode: selected.code },
      });
      void generate({
        reportCode: selected.code,
        title: selected.name,
        selectedColumns: selectedColumnsForGeneration(selected, selectedColumns, showInternalCodes),
        filters: nextFilters,
        exportFormat,
        download: false,
      });
      return;
    }

    nextFilters[key] = '';
    setFilters(nextFilters);
    commitAppliedFilters(selected, nextFilters);
    void generate({
      reportCode: selected.code,
      title: selected.name,
      selectedColumns: presentationColumnsFor(selected, nextFilters, selectedColumns),
      filters: nextFilters,
      exportFormat,
      download: false,
    });
  }

  function toggleTemplateColumn(key: string) {
    const column = selected.columns.find(item => item.key === key);
    if (!column || (column.required && selectedColumns.includes(key))) return;
    setSelectedColumns(current => {
      const next = current.includes(key) ? current.filter(item => item !== key) : [...current, key];
      return next.length > 0 ? next : [key];
    });
  }

  function selectAllTemplateColumns() {
    setSelectedColumns(visibleTemplateColumns.map(column => column.key));
  }

  function clearOptionalTemplateColumns() {
    const required = visibleTemplateColumns.filter(column => column.required).map(column => column.key);
    setSelectedColumns(required.length > 0 ? required : [visibleTemplateColumns[0]?.key].filter(Boolean));
  }

  function resetTemplateColumnsToDefault() {
    setSelectedColumns(defaultColumnsFor(selected));
  }

  function resetCustomColumnsToDefault() {
    const defaults = defaultColumnsFor(sourceForCustom);
    setCustomDraft(current => ({ ...current, selectedColumns: defaults }));
  }

  async function applyColumnsAndRegenerate(columns: string[]) {
    if (mode === 'catalog') {
      const required = selected.columns.filter(c => c.required).map(c => c.key);
      const nextColumns = [...new Set([...required, ...columns])];
      setSelectedColumns(nextColumns);
      const generationFilters = { ...filters };
      commitAppliedFilters(selected, generationFilters, requestedContextLabel);
      await generate({
        reportCode: selected.code,
        title: selected.name,
        selectedColumns: presentationColumnsFor(selected, generationFilters, nextColumns),
        filters: generationFilters,
        exportFormat,
        download: false,
      });
    } else {
      const required = sourceForCustom.columns.filter(c => c.required).map(c => c.key);
      const nextColumns = [...new Set([...required, ...columns])];
      setCustomDraft(current => ({ ...current, selectedColumns: nextColumns }));
      saveCustomReport({ ...customDraft, selectedColumns: nextColumns });
      const generationFilters = { ...customDraft.filters };
      commitAppliedFilters(sourceForCustom, generationFilters);
      await generate({
        reportCode: 'CUSTOM_REPORT',
        title: customDraft.name,
        sourceCode: customDraft.sourceCode,
        selectedColumns: presentationColumnsFor(sourceForCustom, generationFilters, nextColumns),
        filters: generationFilters,
        exportFormat: customDraft.exportFormat,
        download: false,
      });
    }
  }

  function selectTemplate(code: string, requestPreview = true) {
    const next = runtimeTemplates.find(item => item.code === code);
    if (!next) return;
    const nextColumns = defaultColumnsFor(next);
    const nextFilters = filtersForTemplate(next, filters, systemLocalNow);
    setMode('catalog');
    setSelectedCode(next.code);
    setReportRun(null);
    setPreview(null);
    setGenerationError('');
    setExportFormat(next.defaultExportFormat);
    setSelectedColumns(nextColumns);
    setFilters(nextFilters);
    clearAppliedFilters(next, nextFilters);

    if (requestPreview && systemTimeZone.data) {
      autoGeneratedSelection.current = `catalog:${next.code}`;
      void generate({
        reportCode: next.code,
        title: next.name,
        selectedColumns: presentationColumnsFor(next, nextFilters, nextColumns),
        filters: nextFilters,
        exportFormat: next.defaultExportFormat,
        download: false,
      });
    }
  }

  function selectCustomReport(report: CustomReport, requestPreview = true) {
    const source = customSourceOptions.find(item => item.code === report.sourceCode);
    if (!source) return;
    setMode('custom');
    setCustomDraft(report);
    setReportRun(null);
    setPreview(null);
    setGenerationError('');
    commitAppliedFilters(source, report.filters);

    if (requestPreview && systemTimeZone.data) {
      autoGeneratedSelection.current = `custom:${report.id}`;
      void generate({
        reportCode: 'CUSTOM_REPORT',
        title: report.name,
        sourceCode: report.sourceCode,
        selectedColumns: presentationColumnsFor(source, report.filters),
        filters: report.filters,
        exportFormat: report.exportFormat,
        download: false,
      });
    }
  }

  const generateTemplate = (download = false) => {
    const generationFilters = download
      ? { ...appliedFilterValues.current }
      : { ...filters };
    if (!download) commitAppliedFilters(selected, generationFilters, requestedContextLabel);
    return generate({
      reportCode: selected.code,
      title: selected.name,
      selectedColumns: download
        ? selectedColumnsForGeneration(selected, selectedColumns, showInternalCodes)
        : presentationColumnsFor(selected, generationFilters, selectedColumns),
      filters: generationFilters,
      exportFormat,
      download,
    });
  };

  async function generateCustom(download = false) {
    saveCustomReport();
    const generationFilters = download
      ? { ...appliedFilterValues.current }
      : { ...customDraft.filters };
    if (!download) commitAppliedFilters(sourceForCustom, generationFilters);
    await generate({
      reportCode: 'CUSTOM_REPORT',
      title: customDraft.name,
      sourceCode: customDraft.sourceCode,
      selectedColumns: download
        ? selectedColumnsForGeneration(sourceForCustom, customDraft.selectedColumns, showInternalCodes)
        : presentationColumnsFor(sourceForCustom, generationFilters, customDraft.selectedColumns),
      filters: generationFilters,
      exportFormat: customDraft.exportFormat,
      download,
    });
  }

  async function applyReportCenterDraft(draft: ReportCenterDraft) {
    if (draft.mode === 'custom') {
      if (!customSourceOptions.some(source => source.code === draft.report.sourceCode)) return;
      const normalized = saveCustomReport(draft.report);
      const source = customSourceOptions.find(item => item.code === normalized.sourceCode)
        ?? customSourceOptions[0]
        ?? reportTemplates[0];
      setMode('custom');
      setCustomDraft(normalized);
      setReportRun(null);
      setPreview(null);
      setGenerationError('');
      commitAppliedFilters(source, normalized.filters);
      autoGeneratedSelection.current = `custom:${normalized.id}`;
      await generate({
        reportCode: 'CUSTOM_REPORT',
        title: normalized.name,
        sourceCode: normalized.sourceCode,
        selectedColumns: presentationColumnsFor(source, normalized.filters, normalized.selectedColumns),
        filters: normalized.filters,
        exportFormat: normalized.exportFormat,
        download: false,
      });
      return;
    }

    const next = availableTemplates.find(item => item.code === draft.templateCode)
      ?? availableTemplates[0]
      ?? reportTemplates[0];
    const nextColumns = selectedColumnsForGeneration(next, draft.selectedColumns, showInternalCodes);
    const nextFilters = { ...draft.filters };
    setMode('catalog');
    setSelectedCode(next.code);
    setSelectedColumns(nextColumns);
    setFilters(nextFilters);
    setExportFormat(draft.exportFormat || next.defaultExportFormat);
    setReportRun(null);
    setPreview(null);
    setGenerationError('');
    commitAppliedFilters(next, nextFilters, requestedContextFilterLabel);
    autoGeneratedSelection.current = `catalog:${next.code}`;
    await generate({
      reportCode: next.code,
      title: next.name,
      selectedColumns: next.code === 'APPROVAL_HISTORY' ? presentationColumnsFor(next, nextFilters, nextColumns) : nextColumns,
      filters: nextFilters,
      exportFormat: draft.exportFormat || next.defaultExportFormat,
      download: false,
    });
  }

  return {
    mode,
    setMode,
    selected,
    selectedColumns,
    exportFormat,
    setExportFormat,
    filters,
    reportRun,
    preview,
    error: generationError || definitionsError,
    generating,
    exporting,
    exportCapabilities,
    pagination,
    changePage,
    selectedLocked: Boolean(selected.governedOperation && hasActiveGovernedOperationWork(selected.governedOperation)),
    customReports: customReports.filter(report => customSourceOptions.some(source => source.code === report.sourceCode)),
    customDraft,
    setCustomDraft,
    showInternalCodes,
    definitionsLoading,
    requestedReportDenied,
    reportAvailable: runtimeTemplates.length > 0 && (mode !== 'custom' || customSourceOptions.some(source => source.code === customDraft.sourceCode)),
    canExport: exportableCodes.includes(mode === 'custom' ? customDraft.sourceCode : selected.code),
    refreshDefinitions: refresh,
    grouped,
    customSourceOptions,
    sourceForCustom,
    visibleTemplateColumns,
    visibleCustomColumns,
    activeFilterDefinitions,
    requestedContextLabel,
    availableTemplates,
    systemLocalNow,
    appliedFilters,
    appliedFilterValues: appliedFilterState,
    appliedSort,
    applyTableSort,
    applyTableFilter,
    applyTableDateRange,
    removeAppliedFilter,
    updateFilter,
    toggleTemplateColumn,
    selectAllTemplateColumns,
    clearOptionalTemplateColumns,
    resetTemplateColumnsToDefault,
    resetCustomColumnsToDefault,
    applyColumnsAndRegenerate,
    selectTemplate,
    setCustomSource,
    toggleCustomColumn,
    selectAllCustomColumns,
    selectRequiredCustomColumns,
    updateCustomFilter,
    saveCustomReport,
    selectCustomReport,
    generateTemplate,
    generateCustom,
    applyReportCenterDraft,
  };
}
