import { api, getApiBaseUrl, getToken } from '../../../services/api';
import { trackQueryCancellation } from '@/services/queryCancellation';
import type { ReportDefinition, ReportExportRequest, ReportExportResult, ReportFilterOption, ReportPageDto, ReportQueryRequest, ReportViewResult } from '../reportsCatalogTypes';

export const getReportDefinitions = (codes: readonly string[], signal?: AbortSignal) => {
  const query = new URLSearchParams();
  codes.forEach(code => query.append('codes', code));
  return api.raw<ReportDefinition[]>(`/api/reports/definitions?${query}`, { signal });
};
export const getReportFilterOptions = (reportCode: string, filter: string, signal?: AbortSignal) =>
  api.raw<ReportFilterOption[]>(`/api/reports/filter-options?reportCode=${encodeURIComponent(reportCode)}&filter=${encodeURIComponent(filter)}`, { signal: signal });
export async function queryReportPage(payload: ReportQueryRequest, signal?: AbortSignal): Promise<ReportPageDto> {
  signal?.throwIfAborted();
  const requestId = crypto.randomUUID();
  const path = `/api/reports/views/${requestId}`;
  let completed = false;
  try {
    let result = await api.raw<ReportViewResult>('/api/reports/views', {
      method: 'POST', body: JSON.stringify({ requestId, query: payload }), signal,
    });
    const started = Date.now();
    while (result.status !== 'Completed') {
      if (['Failed', 'Cancelled', 'Expired'].includes(result.status)) {
        throw new Error(result.message || 'No se pudo completar la consulta del reporte.');
      }
      // El servidor controla el vencimiento del trabajo y de la página. Un
      // plazo menor en el navegador cancelaba consultas todavía vigentes.
      await waitForView(Date.now() - started >= 5000 ? 2000 : 250, signal);
      result = await api.raw<ReportViewResult>(path, { signal });
    }
    signal?.throwIfAborted();
    if (!result.page) throw new Error('El Worker no entregó una página válida.');
    completed = true;
    return result.page;
  } finally {
    if (!completed) void api.raw(path, { method: 'DELETE' }).catch(() => undefined);
  }
}

function waitForView(delay: number, signal?: AbortSignal) {
  return new Promise<void>((resolve, reject) => {
    const timer = window.setTimeout(() => {
      signal?.removeEventListener('abort', onAbort);
      resolve();
    }, delay);
    function onAbort() {
      window.clearTimeout(timer);
      signal?.removeEventListener('abort', onAbort);
      reject(new DOMException('Consulta de página cancelada.', 'AbortError'));
    }
    signal?.addEventListener('abort', onAbort, { once: true });
    if (signal?.aborted) onAbort();
  });
}
export const requestReportExport = (payload: ReportExportRequest) =>
  api.post<ReportExportResult>('/api/reports/exports', payload);
export const getReportExportStatus = (requestId: string, signal?: AbortSignal) =>
  api.raw<ReportExportResult>(`/api/reports/exports/${encodeURIComponent(requestId)}`, { signal });

// Sólo para mostrar un archivo histórico pequeño. La descarga completa usa
// saveReportDownload y nunca crea un Blob con todo el archivo.
export async function getReportDownload(id: string, signal?: AbortSignal) {
  signal?.throwIfAborted();
  const base = await getApiBaseUrl();
  signal?.throwIfAborted();
  const token = getToken();
  const requestSignal = signal ?? AbortSignal.timeout(75_000);
  const cancellation = trackQueryCancellation(base, token, requestSignal, 75_000);
  try {
    const response = await fetch(`${base}/api/reports/runs/${id}/download`, {
      headers: { ...(token ? { Authorization: `Bearer ${token}` } : {}), ...cancellation.headers }, signal: requestSignal,
    });
    if (!response.ok) throw new Error('No se pudo descargar el reporte generado.');
    const maximum = 16 * 1024 * 1024;
    const capacityMessage = 'El archivo supera la capacidad de vista previa. Use Descargar archivo para obtenerlo completo.';
    if (Number(response.headers.get('Content-Length')) > maximum) {
      cancellation.cancel();
      await response.body?.cancel(); throw new Error(capacityMessage);
    }
    if (!response.body) throw new Error('No se recibió el archivo del reporte.');
    const reader = response.body.getReader();
    const chunks: BlobPart[] = []; let bytes = 0;
    try {
      while (true) {
        const next = await reader.read();
        if (next.done) break;
        bytes += next.value.byteLength;
        if (bytes > maximum) { cancellation.cancel(); await reader.cancel(); throw new Error(capacityMessage); }
        chunks.push(new Uint8Array(next.value));
      }
    } finally { reader.releaseLock(); }
    return new Blob(chunks, { type: response.headers.get('Content-Type') ?? 'application/octet-stream' });
  } finally { cancellation.dispose(); }
}

export async function saveReportDownload(id: string, fileName: string): Promise<void> {
  const base = await getApiBaseUrl();
  const path = `/api/reports/runs/${encodeURIComponent(id)}`;
  const permission = await api.raw<{ ticket: string; deliveryId: string }>(`${path}/download-link`, {
    method: 'POST', body: JSON.stringify({ fileName }),
  });
  const frame = document.createElement('iframe');
  frame.hidden = true; frame.name = `report-download-${crypto.randomUUID()}`;
  frame.setAttribute('data-report-download', '');
  const form = document.createElement('form');
  form.hidden = true; form.method = 'POST'; form.target = frame.name;
  form.action = `${base}${path}/download`;
  const input = document.createElement('input');
  input.type = 'hidden'; input.name = 'ticket'; input.value = permission.ticket;
  form.append(input); document.body.append(frame, form);
  try { form.submit(); }
  catch (error) { frame.remove(); throw error; }
  finally { form.remove(); }
  window.setTimeout(() => frame.remove(), 300000);

  const { status } = await api.raw<{ status: number }>(`${path}/download-status/${encodeURIComponent(permission.deliveryId)}`);
  if (status >= 200 && status < 300) return;
  if (status !== 0) frame.remove();
  if (status === 403 || status === 404) {
    window.dispatchEvent(new Event('auth:permissions-denied'));
    throw new Error(status === 403 ? 'Ya no tenés permiso para abrir el archivo.' : 'El archivo ya no está disponible para tu usuario.');
  }
  if (status === 401) throw new Error('El enlace de descarga venció. Volvé a solicitar el archivo.');
  if (status === 0) throw new Error('No se pudo confirmar el inicio de la descarga.');
  throw new Error('El servidor no pudo entregar el archivo.');
}
