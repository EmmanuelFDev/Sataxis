import type { ReportExportCapabilities } from './reportsCatalogTypes';

export const REPORT_EXPORT_FORMATS = ['PDF', 'HTML', 'CSV', 'EXCEL', 'JSON', 'TXT'] as const;
export const MAXIMUM_PDF_COLUMNS = 12;

export const reportExportFormatLabel = (value: string) =>
  value === 'EXCEL' ? 'Excel' : value === 'TXT' ? 'Texto' : value;

export const DEFAULT_REPORT_EXPORT_CAPABILITIES: ReportExportCapabilities = {
  availableFormats: [...REPORT_EXPORT_FORMATS],
  bulkOnly: false,
  message: '',
  maximumDocumentRows: 5_000,
  maximumDocumentCells: 100_000,
  maximumPdfColumns: MAXIMUM_PDF_COLUMNS,
};

export function normalizeReportExportCapabilities(
  value: ReportExportCapabilities | null | undefined,
): ReportExportCapabilities {
  if (!value) return DEFAULT_REPORT_EXPORT_CAPABILITIES;
  return {
    ...value,
    availableFormats: value.availableFormats.map(format => format.toUpperCase()),
    maximumPdfColumns: value.maximumPdfColumns ?? MAXIMUM_PDF_COLUMNS,
  };
}

export function isReportExportFormatAvailable(
  capabilities: ReportExportCapabilities,
  format: string,
) {
  return capabilities.availableFormats.includes(format.toUpperCase());
}

export function reportExportFormatOptions(capabilities: ReportExportCapabilities) {
  const availableFormats = new Set(capabilities.availableFormats.map(format => format.toUpperCase()));
  return REPORT_EXPORT_FORMATS.map(value => ({
    value,
    label: reportExportFormatLabel(value),
    disabled: !availableFormats.has(value),
  }));
}

export function resolveReportExportFormat(
  capabilities: ReportExportCapabilities,
  format: string,
) {
  const normalizedFormat = format.toUpperCase();
  if (isReportExportFormatAvailable(capabilities, normalizedFormat)) return normalizedFormat;
  return capabilities.availableFormats
    .map(value => value.toUpperCase())
    .find(value => REPORT_EXPORT_FORMATS.includes(value as typeof REPORT_EXPORT_FORMATS[number])) ?? '';
}

export function reportExportFormatAdjustmentNotice(capabilities: ReportExportCapabilities) {
  if (!capabilities.bulkOnly) return null;
  const formats = new Set(capabilities.availableFormats.map(format => format.toUpperCase()));
  const restrictedByVolume = formats.size === 2 && formats.has('EXCEL') && formats.has('CSV');
  return restrictedByVolume
    ? {
        title: 'Formato de exportación cambiado a Excel',
        subtitle: 'Para este volumen sólo están disponibles Excel o CSV.',
      }
    : {
        title: 'Formato de exportación cambiado a Excel',
        subtitle: `PDF admite hasta ${capabilities.maximumPdfColumns} columnas.`,
      };
}

export function evaluateReportExportCapabilities(
  rowCount: number,
  columnCount: number,
  limits: Pick<ReportExportCapabilities, 'maximumDocumentRows' | 'maximumDocumentCells' | 'maximumPdfColumns'> = DEFAULT_REPORT_EXPORT_CAPABILITIES,
): ReportExportCapabilities {
  const normalizedRows = Math.max(0, rowCount);
  const normalizedColumns = Math.max(1, columnCount);
  const cells = normalizedRows * normalizedColumns;
  const pdfUnavailable = normalizedColumns > limits.maximumPdfColumns;
  const volumeRequiresBulkFormat = normalizedRows > limits.maximumDocumentRows || cells > limits.maximumDocumentCells;
  const restricted = pdfUnavailable || volumeRequiresBulkFormat;
  return {
    availableFormats: volumeRequiresBulkFormat
      ? ['EXCEL', 'CSV']
      : pdfUnavailable
        ? ['EXCEL', 'HTML', 'CSV', 'JSON', 'TXT']
        : [...REPORT_EXPORT_FORMATS],
    bulkOnly: restricted,
    message: volumeRequiresBulkFormat
      ? `El reporte contiene ${normalizedRows.toLocaleString('es-AR')} registros y ${cells.toLocaleString('es-AR')} celdas. Para este volumen sólo están disponibles Excel o CSV.`
      : pdfUnavailable
        ? `La selección contiene ${normalizedColumns.toLocaleString('es-AR')} columnas. El formato PDF admite hasta ${limits.maximumPdfColumns}. Podés usar otro formato o reducir la selección.`
        : '',
    maximumDocumentRows: limits.maximumDocumentRows,
    maximumDocumentCells: limits.maximumDocumentCells,
    maximumPdfColumns: limits.maximumPdfColumns,
  };
}
