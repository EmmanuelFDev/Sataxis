import { useCanDownloadReport, useReportAccess } from './useReportAccess';
import { useEffect, useRef, useState } from 'react';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  saveReportDownload,
  getReportExportStatus,
  requestReportExport,
} from '../api/reportsCatalogRepository';
import { extensionFor, safeFileName } from '../reportCatalogModel';

const terminalStatuses = new Set(['Completed', 'Failed', 'Cancelled']);

export interface ReportExportCommand {
  reportCode: string;
  title: string;
  format: string;
  selectedColumns: readonly string[];
  filters: Readonly<Record<string, string>>;
}

function waitForNextStatus(signal: AbortSignal) {
  return new Promise<void>((resolve, reject) => {
    const timer = window.setTimeout(resolve, 2_000);
    signal.addEventListener('abort', () => {
      window.clearTimeout(timer);
      reject(new DOMException('Exportación cancelada.', 'AbortError'));
    }, { once: true });
  });
}

async function downloadReport(id: string, format: string, title: string, contentType?: string) {
  await saveReportDownload(id, `sataxis-${safeFileName(title)}-${new Date().toISOString().slice(0, 10)}.${extensionFor(format, contentType)}`);
}

export function useReportExportRequest() {
  const [exporting, setExporting] = useState(false);
  const activeRequest = useRef<AbortController | null>(null);
  const { notifyPromise, notifyError } = useToastNotification();
  const { reports } = useReportAccess();
  const canDownload = useCanDownloadReport();
  const downloadAllowed = useRef(canDownload);
  downloadAllowed.current = canDownload;

  const exportReport = async (command: ReportExportCommand) => {
    const code = (command.filters.sourceCode || command.reportCode).toUpperCase();
    if (!reports.some(report => report.code === code && report.canExport)) {
      notifyError('No tenés permiso para exportar este reporte.');
      return;
    }
    activeRequest.current?.abort();
    const controller = new AbortController();
    activeRequest.current = controller;
    setExporting(true);

    try {
      await notifyPromise((async () => {
        const requestId = crypto.randomUUID();
        const filtersJson = JSON.stringify({
          ...command.filters,
          customReportName: command.title,
          selectedColumns: command.selectedColumns.join(','),
        });
        let result = await requestReportExport({
          requestId,
          reportCode: command.reportCode,
          format: command.format,
          filtersJson,
        });

        while (!terminalStatuses.has(result.status)) {
          await waitForNextStatus(controller.signal);
          result = await getReportExportStatus(requestId, controller.signal);
        }

        if (result.status !== 'Completed') {
          throw new Error(result.message || 'La exportación no pudo completarse.');
        }

        if (downloadAllowed.current) await downloadReport(result.reportId, result.format, command.title, result.contentType);
        return result;
      })(), {
        loading: 'Generando el reporte…',
        success: 'Reporte generado.',
        errorMessage: 'No se pudo exportar el reporte',
      });
    } catch {
      // notifyPromise ya presenta el error autoritativo al usuario.
    } finally {
      if (activeRequest.current === controller) {
        activeRequest.current = null;
        setExporting(false);
      }
    }
  };

  useEffect(() => () => activeRequest.current?.abort(), []);

  return { exporting, exportReport };
}
