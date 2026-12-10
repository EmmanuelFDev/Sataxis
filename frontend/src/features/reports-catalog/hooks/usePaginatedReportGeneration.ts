import { useCanDownloadReport } from './useReportAccess';
import { useEffect, useRef, useState } from 'react';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  saveReportDownload,
  getReportExportStatus,
  queryReportPage,
  requestReportExport,
} from '../api/reportsCatalogRepository';
import { reportTemplates } from '../reportCatalogDefinitions';
import { buildReportPayload, extensionFor, safeFileName } from '../reportCatalogModel';
import {
  DEFAULT_REPORT_EXPORT_CAPABILITIES,
  normalizeReportExportCapabilities,
} from '../reportExportCapacity';
import type {
  ReportGenerationInput,
  ReportPaginationState,
  ReportPreview,
  ReportRunDto,
  ReportTemplate,
} from '../reportsCatalogTypes';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';

interface UsePaginatedReportGenerationOptions {
  availableTemplates: ReportTemplate[];
  exportableCodes: string[];
  systemTimeZoneData: { ianaId: string; localNow: string } | undefined;
  displayTimeZone: string;
  systemLocalNow: string;
}

const terminalExportStatuses = new Set(['Completed', 'Failed', 'Cancelled']);
const DEFAULT_PREVIEW_PAGE_SIZE = 20;

export function usePaginatedReportGeneration({
  availableTemplates,
  exportableCodes,
  systemTimeZoneData,
  displayTimeZone,
  systemLocalNow,
}: UsePaginatedReportGenerationOptions) {
  const [reportRun, setReportRun] = useState<ReportRunDto | null>(null);
  const [preview, setPreview] = useState<ReportPreview | null>(null);
  const [error, setError] = useState('');
  const [generating, setGenerating] = useState(false);
  const [pagination, setPagination] = useState<ReportPaginationState>({ page: 1, pageSize: DEFAULT_PREVIEW_PAGE_SIZE, total: 0 });
  const [exportCapabilities, setExportCapabilities] = useState(DEFAULT_REPORT_EXPORT_CAPABILITIES);
  const [exporting, setExporting] = useState(false);
  const generationSequence = useRef(0);
  const queryAbort = useRef<AbortController | null>(null);
  const exportAbort = useRef<AbortController | null>(null);
  const lastPreviewInput = useRef<ReportGenerationInput | null>(null);
  const { notifyPromise } = useToastNotification();
  const canDownload = useCanDownloadReport();
  const downloadAllowed = useRef(canDownload);
  downloadAllowed.current = canDownload;

  async function downloadReportRunFile(id: string, format: string, title: string, contentType?: string) {
    await saveReportDownload(id, `sataxis-${safeFileName(title)}-${systemLocalNow.slice(0, 10)}.${extensionFor(format, contentType)}`);
  }

  function validateInput(input: ReportGenerationInput) {
    const sourceCode = String(input.sourceCode ?? input.reportCode).toUpperCase();
    const report = availableTemplates.find(item => item.code.toUpperCase() === sourceCode);
    if (!report || (input.download && !exportableCodes.includes(sourceCode)))
      throw new Error('No tenés permiso para esta operación del reporte.');
    const governedOperation = report.governedOperation;
    if (governedOperation && hasActiveGovernedOperationWork(governedOperation)) {
      throw new Error('La definición de reporte tiene un cambio gobernado pendiente y no admite nuevas ejecuciones.');
    }
    if (!systemTimeZoneData) throw new Error('La zona horaria general no está disponible.');
  }

  async function queryPreview(input: ReportGenerationInput, page = 1, pageSize = pagination.pageSize) {
    const sequence = ++generationSequence.current;
    queryAbort.current?.abort();
    const controller = new AbortController();
    queryAbort.current = controller;
    setGenerating(true);
    setExportCapabilities(DEFAULT_REPORT_EXPORT_CAPABILITIES);
    setError('');
    lastPreviewInput.current = { ...input, download: false };
    try {
      validateInput(input);
      const payload = buildReportPayload(input, 'JSON', reportTemplates, displayTimeZone);
      const filters = JSON.parse(payload.filtersJson) as Record<string, string>;
      const sortBy = filters.sortBy || undefined;
      const sortDir = filters.sortDir === 'desc' ? 'desc' as const : sortBy ? 'asc' as const : undefined;
      const result = await queryReportPage({
        reportCode: payload.reportCode,
        dateFrom: payload.dateFrom,
        dateTo: payload.dateTo,
        filtersJson: payload.filtersJson,
        page,
        pageSize,
        sortBy,
        sortDir,
      }, controller.signal);
      if (sequence !== generationSequence.current) return;
      setReportRun(null);
      setPagination({ page: result.page, pageSize: result.pageSize, total: result.total });
      setExportCapabilities(normalizeReportExportCapabilities(result.exportCapabilities));
      setPreview({
        kind: 'json',
        title: input.title || result.title,
        sourceCode: input.sourceCode || input.reportCode,
        format: 'JSON',
        runNumber: `consulta:${result.reportCode}`,
        status: 'Completed',
        columnCount: result.columns.length,
        data: {
          reportCode: result.reportCode,
          title: result.title,
          generatedAt: result.generatedAt,
          timeZone: result.timeZone,
          dateFrom: result.dateFrom,
          dateTo: result.dateTo,
          kpis: result.kpis,
          columns: result.columns,
          availableColumns: result.availableColumns,
          total: result.total,
          rows: result.items,
        },
      });
    } catch (reason) {
      if (controller.signal.aborted || sequence !== generationSequence.current) return;
      const message = reason instanceof Error ? reason.message : 'No se pudo consultar el reporte.';
      setError(message);
      setPreview({ kind: 'error', title: input.title || 'Reporte SATAxis', message });
    } finally {
      if (sequence === generationSequence.current) setGenerating(false);
    }
  }

  async function requestExport(input: ReportGenerationInput) {
    setError('');
    exportAbort.current?.abort();
    const controller = new AbortController();
    exportAbort.current = controller;
    setExporting(true);
    try {
      validateInput(input);
      const payload = buildReportPayload(input, input.exportFormat, reportTemplates, displayTimeZone);
      const requestId = crypto.randomUUID();
      const title = input.title || 'reporte';

      await notifyPromise((async () => {
        let result = await requestReportExport({ ...payload, requestId });
        setReportRun({
          id: result.reportId,
          runNumber: '',
          reportCode: payload.reportCode,
          format: result.format,
          status: result.status,
          contentType: result.contentType,
        });

        while (!terminalExportStatuses.has(result.status)) {
          await new Promise<void>((resolve, reject) => {
            const timer = window.setTimeout(resolve, 2000);
            controller.signal.addEventListener('abort', () => {
              window.clearTimeout(timer);
              reject(new DOMException('Exportación cancelada.', 'AbortError'));
            }, { once: true });
          });

          result = await getReportExportStatus(requestId, controller.signal);
          setReportRun(current => current ? {
            ...current,
            id: result.reportId,
            status: result.status,
            format: result.format,
            contentType: result.contentType,
          } : current);
        }

        if (result.status !== 'Completed') {
          throw new Error(result.message || 'La exportación no pudo completarse.');
        }

        if (downloadAllowed.current)
          await downloadReportRunFile(result.reportId, result.format, title, result.contentType);
        return result;
      })(), {
        loading: 'Generando el reporte…',
        success: 'Reporte generado.',
        errorMessage: 'No se pudo exportar el reporte',
      });
    } catch {
      // notifyPromise ya presenta el resultado transitorio mediante un toast.
      // No se persiste como error de la consulta para evitar un segundo aviso.
    } finally {
      if (exportAbort.current === controller) {
        exportAbort.current = null;
        setExporting(false);
      }
    }
  }

  async function generate(input: ReportGenerationInput) {
    if (input.download) return requestExport(input);
    return queryPreview(input, 1, pagination.pageSize);
  }

  async function changePage(page: number, pageSize: number) {
    if (lastPreviewInput.current) await queryPreview(lastPreviewInput.current, page, pageSize);
  }

  useEffect(() => () => {
    queryAbort.current?.abort();
    exportAbort.current?.abort();
  }, []);

  return {
    reportRun,
    setReportRun,
    preview,
    setPreview,
    error,
    setError,
    generating,
    exporting,
    exportCapabilities,
    generate,
    changePage,
    pagination,
  };
}
