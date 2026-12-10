// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api, getApiBaseUrl } from '../../../services/api';
import { getReportDownload, queryReportPage, saveReportDownload } from './reportsCatalogRepository';
import type { ReportPageDto, ReportQueryRequest } from '../reportsCatalogTypes';

vi.mock('../../../services/api', () => ({ api: { raw: vi.fn(), post: vi.fn() }, getApiBaseUrl: vi.fn(), getToken: vi.fn() }));

const request: ReportQueryRequest = { reportCode: 'PLATFORM_CHANGE_EVIDENCE', filtersJson: '{}', page: 2, pageSize: 20 };
const page: ReportPageDto = {
  reportCode: request.reportCode, title: 'Evidencia', generatedAt: '2026-11-01T10:00:00Z', timeZone: 'UTC',
  page: 2, pageSize: 20, total: 21, items: [{ fecha: '2026-11-01' }], kpis: {}, columns: [], availableColumns: [],
};

beforeEach(() => {
  vi.useFakeTimers();
  vi.mocked(api.raw).mockReset().mockResolvedValue(undefined);
});
afterEach(() => { vi.clearAllTimers(); vi.useRealTimers(); vi.unstubAllGlobals(); vi.restoreAllMocks(); document.querySelectorAll('iframe[data-report-download]').forEach(frame => frame.remove()); });

it('solicita una página al Worker y conserva la consulta y el resultado', async () => {
  vi.mocked(api.raw).mockResolvedValueOnce({ status: 'Queued' }).mockResolvedValueOnce({ status: 'Completed', page });
  const pending = queryReportPage(request);
  await vi.advanceTimersByTimeAsync(250);
  expect(await pending).toBe(page);
  const [path, options] = vi.mocked(api.raw).mock.calls[0];
  expect(path).toBe('/api/reports/views');
  const body = JSON.parse(String(options?.body));
  expect(body.query).toEqual(request);
  expect(vi.mocked(api.raw).mock.calls[1][0]).toBe(`/api/reports/views/${body.requestId}`);
  expect(api.raw).toHaveBeenCalledTimes(2);
});

it('reconoce una consulta ya terminada sin volver a consultar SQL por HTTP', async () => {
  vi.mocked(api.raw).mockResolvedValueOnce({ status: 'Completed', page });
  expect(await queryReportPage(request)).toBe(page);
  expect(api.raw).toHaveBeenCalledTimes(1);
});

it('conserva la consulta vigente después de tres minutos y recibe su página', async () => {
  vi.mocked(api.raw).mockResolvedValue({ status: 'Running' }).mockResolvedValueOnce({ status: 'Queued' });
  const pending = queryReportPage(request);
  const settled = vi.fn();
  void pending.then(settled, settled);
  await vi.advanceTimersByTimeAsync(181000);
  expect(settled).not.toHaveBeenCalled();
  expect(vi.mocked(api.raw).mock.calls.some(([, options]) => options?.method === 'DELETE')).toBe(false);
  vi.mocked(api.raw).mockResolvedValueOnce({ status: 'Completed', page });
  await vi.advanceTimersByTimeAsync(2000);
  expect(await pending).toBe(page);
});

it('respeta el vencimiento autoritativo después de una espera larga', async () => {
  vi.mocked(api.raw).mockResolvedValue({ status: 'Running' }).mockResolvedValueOnce({ status: 'Queued' });
  const pending = queryReportPage(request);
  const rejected = expect(pending).rejects.toThrow('La consulta venció.');
  await vi.advanceTimersByTimeAsync(181000);
  vi.mocked(api.raw).mockResolvedValueOnce({ status: 'Expired', message: 'La consulta venció.' });
  await vi.advanceTimersByTimeAsync(2000);
  await rejected;
  expect(vi.mocked(api.raw).mock.calls.some(([, options]) => options?.method === 'DELETE')).toBe(true);
});

it('cancela el pedido del servidor cuando cambia la consulta', async () => {
  vi.mocked(api.raw).mockResolvedValueOnce({ status: 'Queued' });
  const controller = new AbortController();
  const pending = queryReportPage(request, controller.signal);
  const rejected = expect(pending).rejects.toMatchObject({ name: 'AbortError' });
  await Promise.resolve();
  controller.abort();
  await rejected;
  expect(vi.mocked(api.raw).mock.calls.some(([path, options]) => path.startsWith('/api/reports/views/') && options?.method === 'DELETE')).toBe(true);
});

it.each(['Failed', 'Cancelled', 'Expired'])('muestra el resultado terminal %s y libera el pedido', async status => {
  vi.mocked(api.raw).mockResolvedValueOnce({ status, message: 'Consulta interrumpida.' });
  await expect(queryReportPage(request)).rejects.toThrow('Consulta interrumpida.');
  expect(vi.mocked(api.raw).mock.calls[1][1]?.method).toBe('DELETE');
});

it.each(['AUD_ACTIVITY', 'APPROVAL_HISTORY', 'CERT_CAMPAIGN_RESULTS', 'LIST_PERSONS'])('consulta %s mediante el Worker', async reportCode => {
  vi.mocked(api.raw).mockResolvedValueOnce({ status: 'Completed', page });
  const query = { ...request, reportCode };
  expect(await queryReportPage(query)).toBe(page);
  expect(api.raw).toHaveBeenCalledWith('/api/reports/views', expect.objectContaining({ method: 'POST' }));
  expect(JSON.parse(String(vi.mocked(api.raw).mock.calls[0][1]?.body)).query).toEqual(query);
});

it('descarga mediante el navegador sin crear un Blob con el archivo completo', async () => {
  vi.mocked(getApiBaseUrl).mockResolvedValue('https://sataxis.test');
  vi.mocked(api.raw).mockResolvedValueOnce({ ticket: 'permiso-protegido', deliveryId: 'entrega' }).mockResolvedValueOnce({ status: 200 });
  const fetch = vi.fn(); vi.stubGlobal('fetch', fetch);
  const submit = vi.spyOn(HTMLFormElement.prototype, 'submit').mockImplementation(function (this: HTMLFormElement) {
    expect(this.action).toBe('https://sataxis.test/api/reports/runs/reporte/download');
    expect(this.method).toBe('post');
    expect(this.querySelector<HTMLInputElement>('input[name="ticket"]')?.value).toBe('permiso-protegido');
  });
  await saveReportDownload('reporte', 'reporte.csv');
  expect(submit).toHaveBeenCalledTimes(1); expect(fetch).not.toHaveBeenCalled();
  expect(api.raw).toHaveBeenCalledWith('/api/reports/runs/reporte/download-link', expect.objectContaining({ method: 'POST' }));
  expect(api.raw).toHaveBeenNthCalledWith(2, '/api/reports/runs/reporte/download-status/entrega');
});

it.each([
  [403, 'Ya no tenés permiso'],
  [404, 'El archivo ya no está disponible'],
  [0, 'No se pudo confirmar el inicio'],
])('informa el resultado %i después de solicitar la descarga', async (status, message) => {
  vi.mocked(getApiBaseUrl).mockResolvedValue('https://sataxis.test');
  vi.mocked(api.raw).mockResolvedValueOnce({ ticket: 'permiso-protegido', deliveryId: 'entrega' }).mockResolvedValueOnce({ status });
  const submit = vi.spyOn(HTMLFormElement.prototype, 'submit').mockImplementation(() => undefined);
  await expect(saveReportDownload('reporte', 'reporte.csv')).rejects.toThrow(message);
  expect(submit).toHaveBeenCalledTimes(1);
  expect(document.querySelector('iframe[data-report-download]') !== null).toBe(status === 0);
});

it('rechaza una vista de archivo demasiado grande antes de leer su cuerpo', async () => {
  vi.mocked(getApiBaseUrl).mockResolvedValue('https://sataxis.test');
  const cancel = vi.fn();
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, headers: new Headers({ 'Content-Length': String(20 * 1024 * 1024) }), body: { cancel } }));
  await expect(getReportDownload('reporte')).rejects.toThrow('capacidad de vista previa');
  expect(cancel).toHaveBeenCalledTimes(1);
});
