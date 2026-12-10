import { useEffect, useState } from 'react';
import { createDraft, customStorageKey, loadCustomReports } from '../reportCatalogModel';
import { reportTemplates } from '../reportCatalogDefinitions';
import type { CustomReport, ReportTemplate } from '../reportsCatalogTypes';

interface UseCustomReportsOptions {
  systemLocalNow: string;
  customSourceOptions: ReportTemplate[];
}

export function useCustomReports({ systemLocalNow, customSourceOptions }: UseCustomReportsOptions) {
  const [customReports, setCustomReports] = useState<CustomReport[]>(loadCustomReports);
  const [customDraft, setCustomDraft] = useState<CustomReport>(() =>
    createDraft(reportTemplates[0], systemLocalNow)
  );

  useEffect(() => {
    localStorage.setItem(customStorageKey, JSON.stringify(customReports));
  }, [customReports]);

  function setCustomSource(sourceCode: string) {
    const source =
      customSourceOptions.find(item => item.code === sourceCode) ??
      customSourceOptions[0] ??
      reportTemplates[0];
    setCustomDraft(createDraft(source, systemLocalNow));
  }

  function toggleCustomColumn(key: string) {
    setCustomDraft(current => {
      const source = customSourceOptions.find(item => item.code === current.sourceCode) ?? reportTemplates[0];
      const column = source.columns.find(item => item.key === key);
      if (!column || (column.required && current.selectedColumns.includes(key))) return current;
      const next = current.selectedColumns.includes(key)
        ? current.selectedColumns.filter(item => item !== key)
        : [...current.selectedColumns, key];
      return next.length > 0 ? { ...current, selectedColumns: next } : current;
    });
  }

  function selectAllCustomColumns(keys: string[]) {
    if (keys.length === 0) return;
    setCustomDraft(current => ({ ...current, selectedColumns: [...keys] }));
  }

  function selectRequiredCustomColumns(keys: string[]) {
    if (keys.length === 0) return;
    setCustomDraft(current => ({ ...current, selectedColumns: [...keys] }));
  }

  function updateCustomFilter(name: string, value: string) {
    setCustomDraft(current => ({
      ...current,
      filters: { ...current.filters, [name]: value },
    }));
  }

  function saveCustomReport(report: CustomReport = customDraft, select = true) {
    const source =
      customSourceOptions.find(item => item.code === report.sourceCode) ??
      customSourceOptions[0] ??
      reportTemplates[0];

    const normalized: CustomReport = {
      ...report,
      id: report.id || crypto.randomUUID(),
      name: report.name.trim() || `Reporte personalizado - ${source.name}`,
      description: report.description.trim() || `Reporte basado en ${source.name}`,
      selectedColumns:
        report.selectedColumns.length > 0
          ? report.selectedColumns
          : source.columns.map(column => column.key),
      exportFormat: report.exportFormat || source.defaultExportFormat,
    };

    setCustomReports(current => [normalized, ...current.filter(item => item.id !== normalized.id)].slice(0, 30));
    if (select) setCustomDraft(normalized);
    return normalized;
  }

  return {
    customReports,
    setCustomReports,
    customDraft,
    setCustomDraft,
    setCustomSource,
    toggleCustomColumn,
    selectAllCustomColumns,
    selectRequiredCustomColumns,
    updateCustomFilter,
    saveCustomReport,
  };
}
