import type { CustomReport, GenerateReportRequest, ReportAppliedFilter, ReportColumn, ReportFilter, ReportGenerationInput, ReportJsonPreviewResult, ReportPreview, ReportRunDto, ReportSortState, ReportTemplate } from './reportsCatalogTypes';
import { addDaysToSystemDate, systemLocalDateTimeToUtc } from '../../services/systemTimeZone';
import { frontendReportColumnFilter, reportValueDomainOptions } from './reportFilterCatalog';

export const previewFormat = 'JSON';
export const customStorageKey = 'sataxis_custom_reports_v1';
export const showInternalCodesKey = 'sataxis_show_internal_codes';

const trailingReportStatusColumnKeys = new Set([
  'estado',
  'estado_laboral',
  'resultado',
  'comparacion_accesos',
  'verificacion',
  'decision',
  'resultado_solicitud',
  'estado_flujo',
  'estado_ejecucion',
  'vigencia_flujo',
]);

export function isTrailingReportStatusColumn(key: string) {
  return trailingReportStatusColumnKeys.has(key);
}

const REPORT_DATE_COLUMN_KEYS = new Set([
  'fecha',
  'creado',
  'modificado',
  'vencimiento',
  'inicio_ejecucion',
  'fin_ejecucion',
  'alta',
  'baja',
  'ultimo_login',
  'vence',
  'finalizado',
  'detectado',
  'evidencia_fecha',
  'evidencia_desde',
  'esperado_calculado_al',
  'fecha_decision',
  'fecha_resolucion',
  'fecha_solicitud',
  'fecha_verificacion',
  'finalizacion_tecnica',
  'inicio_ciclo',
]);

const REPORT_BOOLEAN_COLUMN_KEYS = new Set([
  'privilegiada',
  'tecnica',
  'huerfana',
  'requerido',
  'permitido',
  'prohibido',
  'relaciones_completas',
]);

function isColumnAlreadyFiltered(column: ReportColumn, primaryFilters: ReportFilter[]): boolean {
  const normColKey = column.key.toLowerCase();
  const normColLabel = column.label.trim().toLowerCase();
  for (const filter of primaryFilters) {
    const normFilterName = filter.name.toLowerCase();
    const normFilterLabel = filter.label.trim().toLowerCase();
    if (normFilterName === normColKey || normFilterName === `column_${normColKey}`) return true;
    if (normFilterLabel === normColLabel) return true;
    if (normColKey === 'persona' && filter.type === 'person') return true;
    if (normColKey === 'tipo' && filter.type === 'organization-unit-type') return true;
    if (normColKey === 'posicion_principal' && filter.type === 'position') return true;
    if (normColKey === 'puesto' && (filter.type === 'position' || filter.type === 'labor-role')) return true;
    if (normColKey === 'aplicacion' && (normFilterName === 'applicationid' || filter.type === 'application')) return true;
    if (
      normColKey === 'plataforma_tecnica'
      && (filter.type === 'technical-platform' || normFilterName === 'plataforma_tecnica')
    ) return true;
    if (
      normColKey === 'plataforma'
      && column.valueDomain !== 'PlatformProvider'
      && (filter.type === 'technical-platform' || normFilterName === 'plataforma_tecnica' || normFilterName === 'plataforma')
    ) return true;
    if ((normColKey === 'fecha' || normColKey === 'detectado') && (normFilterName === 'datefrom' || normFilterName === 'dateto')) return true;
  }
  return false;
}

export function buildReportFilterDefinitions(template: ReportTemplate): ReportFilter[] {
  const primaryFilters = template.filters.map(filter => {
    const columnKey = filter.name.replace(/^column_/, '');
    const column = template.columns.find(item => item.key === columnKey);
    const valueDomain = filter.valueDomain ?? column?.valueDomain;
    const domainOptions = reportValueDomainOptions(valueDomain);
    if ((filter.type !== 'select' && filter.type !== 'multi-select') || filter.options?.length || domainOptions.length === 0) return filter;
    return {
      ...filter,
      valueDomain,
      options: [{ value: '', label: 'Todos' }, ...domainOptions],
    };
  });

  const advancedFieldFilters: ReportFilter[] = template.additionalColumnFilters === false ? [] : template.columns
    .filter(column => column.filterable !== false && !isColumnAlreadyFiltered(column, primaryFilters))
    .map(column => {
      const canonical = frontendReportColumnFilter(
        column.key,
        column.label,
        column.valueDomain,
        column.filterType,
        column.filterOptions,
      );
      if (canonical) return canonical;
      const isDate = REPORT_DATE_COLUMN_KEYS.has(column.key);
      const isBoolean = REPORT_BOOLEAN_COLUMN_KEYS.has(column.key);

      if (isDate) {
        return {
          name: `column_${column.key}`,
          label: column.label,
          type: 'date',
          placeholder: 'Seleccionar fecha...',
          group: 'additional',
        };
      }

      if (isBoolean) {
        return {
          name: `column_${column.key}`,
          label: column.label,
          type: 'select',
          options: [
            { value: '', label: 'Todos' },
            { value: 'Sí', label: 'Sí' },
            { value: 'No', label: 'No' },
          ],
          group: 'additional',
        };
      }

      return {
        name: `column_${column.key}`,
        label: column.label,
        type: 'text',
        placeholder: `Filtrar ${column.label.toLowerCase()}...`,
        group: 'additional',
      };
    });

  return [
    ...primaryFilters,
    ...advancedFieldFilters,
  ];
}

export function mergeReportColumnMetadata(columns: ReportColumn[], metadata: ReportColumn[]): ReportColumn[] {
  const metadataByKey = new Map(metadata.map(column => [column.key.toLowerCase(), column]));
  return columns.map(column => {
    const runtime = metadataByKey.get(column.key.toLowerCase());
    return runtime ? {
      ...column,
      valueKind: column.valueKind ?? runtime.valueKind,
      // `null` desactiva deliberadamente cualquier dominio inferido por el backend:
      // el campo sigue siendo textual y no debe convertirse en un select genérico.
      valueDomain: column.valueDomain === undefined ? runtime.valueDomain : column.valueDomain,
      emptyValue: runtime.emptyValue ?? column.emptyValue,
      technical: runtime.technical ?? column.technical,
      // La definición de filtros pertenece a la UI. El contrato de ejecución sólo
      // aporta metadatos de representación y nunca opciones para popular controles.
      filterType: column.filterType,
      filterOptions: column.filterOptions,
    } : column;
  });
}

export function initialFiltersFor(template: ReportTemplate, _systemLocalNow?: string): Record<string, string> {
  const values: Record<string, string> = {};
  for (const filter of buildReportFilterDefinitions(template)) {
    if (filter.defaultValue !== undefined) values[filter.name] = filter.defaultValue;
    else values[filter.name] = filter.defaultValue ?? '';
  }
  return values;
}

export function reportPresentationColumns(template: ReportTemplate, filters: Record<string, string>, selected?: string[]) {
  if (template.code !== 'APPROVAL_HISTORY') return selected ?? defaultColumnsFor(template);
  if (selected?.length) return selected;
  const common = ['solicitud', 'accion', 'fecha_solicitud', 'solicitante', 'recurso', 'resultado_solicitud'];
  const columns = filters.detalle === 'solicitudes'
    ? [...common, 'fecha_resolucion', 'politica', 'contexto_afectado', 'justificacion', 'observaciones']
    : defaultColumnsFor(template);
  return columns;
}

export function filtersForTemplate(template: ReportTemplate, source: Record<string, string>, systemLocalNow: string) {
  const values = initialFiltersFor(template, systemLocalNow);
  const allowed = new Set(['reportTimeZone', ...(template.quickSearchFilter ? [template.quickSearchFilter] : []),
    ...buildReportFilterDefinitions(template).map(filter => filter.name)]);
  for (const [key, value] of Object.entries(source)) if (allowed.has(key)) values[key] = value;
  if (template.columns.some(column => column.key === source.sortBy && column.sortable !== false)) {
    values.sortBy = source.sortBy;
    values.sortDir = source.sortDir === 'desc' ? 'desc' : 'asc';
  } else {
    const defaultSortColumn = template.columns.find(column =>
      column.sortable !== false && column.key === template.defaultSort?.field,
    ) ?? template.columns.find(column => column.sortable !== false);
    if (defaultSortColumn) {
      values.sortBy = defaultSortColumn.key;
      values.sortDir = defaultSortColumn.key === template.defaultSort?.field
        ? template.defaultSort.direction
        : 'asc';
    }
  }
  return values;
}

export function reportSortForFilters(template: ReportTemplate, filters: Record<string, string>): ReportSortState {
  const column = template.columns.find(item => item.key === filters.sortBy && item.sortable !== false);
  return column ? { field: column.key, direction: filters.sortDir === 'desc' ? 'desc' : 'asc' } : null;
}

export function appliedFiltersForReport(
  template: ReportTemplate,
  filters: Record<string, string>,
  certificationContextLabel = '',
  displayLabels: Record<string, string> = {},
): ReportAppliedFilter[] {
  const applied: ReportAppliedFilter[] = [];
  const certificationContext = certificationContextLabel.trim();
  const hasCertificationContext = Boolean(
    certificationContext
    || filters.runId?.trim()
    || filters.certificationCampaignRunId?.trim()
    || filters.campaignId?.trim()
    || filters.certificationCampaignId?.trim()
    || filters.campaignName?.trim(),
  );

  if (hasCertificationContext) {
    applied.push({
      key: 'certification-context',
      label: 'Certificación',
      value: certificationContext
        || filters.campaignName?.trim()
        || filters.campaignId?.trim()
        || filters.certificationCampaignId?.trim()
        || filters.runId?.trim()
        || filters.certificationCampaignRunId?.trim()
        || '',
    });
  }

  const columns = template.columns;
  const allFilterDefinitions = buildReportFilterDefinitions(template);
  const primaryFilterDefinitions = allFilterDefinitions.filter(filter => filter.group !== 'additional');
  for (const filter of primaryFilterDefinitions) {
    const value = filters[filter.name]?.trim();
    if (!value) continue;
    const displayValue = displayLabels[filter.name]
      ?? (filter.type === 'multi-select'
        ? parseMultiSelectFilterValue(value)
          .map(selected => filter.options?.find(option => option.value === selected)?.label ?? selected)
          .join(', ')
        : filter.type === 'select'
        ? filter.options?.find(option => option.value === value)?.label ?? value
        : value);
    applied.push({ key: filter.name, label: filter.label, value: displayValue });
  }

  if (template.quickSearchFilter && !primaryFilterDefinitions.some(filter => filter.name === template.quickSearchFilter)) {
    const search = filters[template.quickSearchFilter]?.trim();
    if (search) applied.push({ key: template.quickSearchFilter, label: 'Búsqueda', value: search });
  }

  for (const [key, rawValue] of Object.entries(filters)) {
    if (!key.startsWith('column_')) continue;
    const value = rawValue.trim();
    if (!value) continue;
    const columnKey = key.slice('column_'.length);
    const column = columns.find(item => item.key === columnKey);
    const filterDef = allFilterDefinitions.find(item => item.name === key);
    const displayValue = displayLabels[key]
      ?? (filterDef?.type === 'select'
        ? filterDef.options?.find(option => option.value === value)?.label ?? value
        : value);
    applied.push({ key, label: column?.label ?? columnKey.replace(/_/g, ' '), value: displayValue });
  }

  return applied;
}

export function parseMultiSelectFilterValue(value: string): string[] {
  if (!value.trim()) return [];
  try {
    const parsed = JSON.parse(value) as unknown;
    return Array.isArray(parsed)
      ? parsed.filter((item): item is string => typeof item === 'string' && item.trim().length > 0)
      : [value];
  } catch {
    return [value];
  }
}

export function defaultColumnsFor(template: ReportTemplate) {
  const available = new Set(template.columns.map(column => column.key));
  const configured = template.defaultColumns.filter(key => available.has(key));
  const required = template.columns.filter(column => column.required).map(column => column.key);
  const columns = [...new Set([...configured, ...required])];
  const resolved = columns.length > 0 ? columns : template.columns.slice(0, 1).map(column => column.key);
  return [
    ...resolved.filter(key => !isTrailingReportStatusColumn(key)),
    ...resolved.filter(isTrailingReportStatusColumn),
  ];
}

export function isTechnicalColumn(column: ReportColumn) {
  const label = column.label.toLowerCase();
  return column.key === 'codigo_interno' || column.key === 'internal_code' || label.includes('código interno') || label.includes('codigo interno');
}

export const looksLikeGuid = (value: string) => /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(value.trim());

export function selectedColumnsForGeneration(template: ReportTemplate, selected: string[], showInternalCodes: boolean) {
  const visible = template.columns.filter(column => showInternalCodes || !isTechnicalColumn(column));
  const allowed = visible.map(column => column.key);
  const required = visible.filter(column => column.required).map(column => column.key);
  const value = [...new Set([...required, ...selected.filter(key => allowed.includes(key))])];
  return value.length > 0 ? value : allowed.slice(0, 1);
}

export function groupByCategory(items: ReportTemplate[]) {
  const map = new Map<string, ReportTemplate[]>();
  for (const item of items) map.set(item.category, [...(map.get(item.category) ?? []), item]);
  return Array.from(map, ([category, groupItems]) => ({ category, items: groupItems }));
}

export function createDraft(source: ReportTemplate, systemLocalNow: string): CustomReport {
  return { id: crypto.randomUUID(), name: `Reporte personalizado - ${source.name}`, description: `Reporte configurable basado en ${source.name}`, sourceCode: source.code, selectedColumns: source.columns.map(column => column.key), filters: initialFiltersFor(source, systemLocalNow), exportFormat: source.defaultExportFormat };
}

export function loadCustomReports(): CustomReport[] {
  try {
    const raw = localStorage.getItem(customStorageKey);
    if (!raw) return [];
    const parsed = JSON.parse(raw) as CustomReport[];
    return Array.isArray(parsed) ? parsed : [];
  } catch {
    return [];
  }
}

function inclusiveEndOfDay(localDate: string, ianaId: string) {
  const nextDay = addDaysToSystemDate(localDate, 1);
  const boundary = Date.parse(systemLocalDateTimeToUtc(`${nextDay}T00:00`, ianaId));
  // DateTo es inclusivo; la API y SQL Server conservan siete decimales de segundo.
  return new Date(boundary - 1).toISOString().replace('.999Z', '.9999999Z');
}

export function buildReportPayload(input: Omit<ReportGenerationInput, 'download' | 'exportFormat'>, selectedFormat: string, templates: ReportTemplate[], ianaId: string): GenerateReportRequest {
  ianaId = input.filters.reportTimeZone || ianaId;
  const sourceCode = input.sourceCode ?? input.reportCode;
  const template = templates.find(item => item.code === sourceCode) ?? templates.find(item => item.code === input.reportCode);
  const supportsDateFrom = Boolean(template?.filters.some(filter => filter.name === 'dateFrom'));
  const supportsDateTo = Boolean(template?.filters.some(filter => filter.name === 'dateTo'));
  const dateFrom = supportsDateFrom && input.filters.dateFrom ? systemLocalDateTimeToUtc(`${input.filters.dateFrom}T00:00`, ianaId) : undefined;
  const dateTo = supportsDateTo && input.filters.dateTo ? inclusiveEndOfDay(input.filters.dateTo, ianaId) : undefined;
  const payloadFilters: Record<string, string> = { ...input.filters, reportTimeZone: ianaId, sourceCode, customReportName: input.title, selectedColumns: input.selectedColumns.join(',') };
  const sortColumn = template?.columns.find(column => column.key === input.filters.sortBy && column.sortable !== false && input.selectedColumns.includes(column.key));
  if (sortColumn) { payloadFilters.sortBy = sortColumn.key; payloadFilters.sortDir = input.filters.sortDir === 'desc' ? 'desc' : 'asc'; }
  else { delete payloadFilters.sortBy; delete payloadFilters.sortDir; }
  if (!supportsDateFrom) delete payloadFilters.dateFrom;
  if (!supportsDateTo) delete payloadFilters.dateTo;
  return { reportCode: input.reportCode, format: selectedFormat, dateFrom, dateTo, filtersJson: JSON.stringify(payloadFilters) };
}

function isRenderableReportContent(content: string) {
  const text = content.trim().toLowerCase();
  if (!text || text.startsWith('{') || text.startsWith('[')) return false;
  return text.startsWith('<!doctype') || text.startsWith('<html') || text.includes('<table') || text.includes('<body');
}

export function previewFromReportRun(input: ReportGenerationInput, requestedFormat: string, content: string, reportRun: ReportRunDto): ReportPreview {
  const metadata = { title: input.title || 'Reporte SATAxis', sourceCode: input.sourceCode || input.reportCode, format: requestedFormat.toUpperCase(), runNumber: reportRun.runNumber, status: reportRun.status, columnCount: input.selectedColumns.length };
  if (reportRun.contentType === 'application/pdf') return { kind: 'pdf', content, ...metadata };

  const trimmed = content.trim();
  if (metadata.format === 'JSON' || trimmed.startsWith('{')) {
    try {
      const parsed = JSON.parse(trimmed) as ReportJsonPreviewResult;
      if (parsed && typeof parsed === 'object' && Array.isArray(parsed.rows)) {
        return { kind: 'json', data: parsed, ...metadata };
      }
    } catch {
      // Si el parseo JSON falla, continuar al fallback
    }
  }

  if (['HTML', 'PDF', 'EXCEL'].includes(metadata.format) && isRenderableReportContent(content)) return { kind: 'html', html: content, ...metadata };
  return trimmed ? { kind: 'text', content: trimmed.slice(0, 1200), ...metadata } : { kind: 'generated', ...metadata };
}

export function extensionFor(format: string, contentType?: string) {
  if (contentType === 'application/pdf') return 'pdf';
  const value = format.toUpperCase();
  if (value === 'PDF' || value === 'HTML') return 'html';
  if (value === 'JSON') return 'json';
  if (value === 'TXT') return 'txt';
  if (value === 'EXCEL' || value === 'XLS' || value === 'XLSX') return 'xlsx';
  return 'csv';
}

export const safeFileName = (value: string) => value.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[^a-z0-9]+/g, '-').replace(/(^-|-$)/g, '') || 'reporte';
