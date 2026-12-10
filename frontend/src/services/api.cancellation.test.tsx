// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { act, renderHook, waitFor } from '@testing-library/react';
import { QueryClientProvider, useQuery } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import type { ReactNode } from 'react';

beforeEach(() => { vi.resetModules(); localStorage.clear(); });
afterEach(() => { vi.useRealTimers(); vi.unstubAllGlobals(); localStorage.clear(); });

function requests() {
  const reads: { url: string; signal: AbortSignal; headers: Headers }[] = [];
  const cancelled: { url: string; options?: RequestInit }[] = [];
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, options?: RequestInit) => {
    const url = String(input);
    if (url.includes('sataxis-runtime-config.json')) return new Response(JSON.stringify({ apiBaseUrl: 'https://sataxis.example.invalid' }));
    if (url.includes('/api/querycancellations/')) { cancelled.push({ url, options }); return new Response(null, { status: 204 }); }
    const signal = options?.signal as AbortSignal;
    reads.push({ url, signal, headers: new Headers(options?.headers) });
    return await new Promise<Response>((_resolve, reject) => {
      signal.addEventListener('abort', () => reject(signal.reason), { once: true });
    });
  }));
  localStorage.setItem('sataxis_token', 'sesion-sintetica-de-prueba');
  return { reads, cancelled };
}

it('cancela una lectura remota con el mismo identificador y conserva el motivo de aborto', async () => {
  const network = requests();
  const { api } = await import('./api');
  const controller = new AbortController();
  const pending = api.raw('/api/persons', { signal: controller.signal }).catch(error => error);
  await waitFor(() => expect(network.reads).toHaveLength(1));
  const id = network.reads[0].headers.get('X-SATAxis-Query-Id');
  controller.abort('Consulta reemplazada por otra búsqueda');
  expect(await pending).toMatchObject({ name: 'AbortError' });
  const requestBaseUrl = network.reads[0].url.replace(/\/api\/persons$/, '');
  expect(network.cancelled[0].url).toBe(`${requestBaseUrl}/api/querycancellations/${id}`);
  expect(network.cancelled[0].options).toMatchObject({ method: 'POST', keepalive: true });
});

it('no inicia una lectura con una señal ya cancelada', async () => {
  const network = requests();
  const { api } = await import('./api');
  const controller = new AbortController(); controller.abort('No se necesita');
  await expect(api.raw('/api/persons', { signal: controller.signal })).rejects.toMatchObject({ name: 'AbortError' });
  expect(network.reads).toHaveLength(0);
  expect(network.cancelled).toHaveLength(0);
});

it('la salida de página cancela lecturas y conserva las solicitudes de escritura', async () => {
  const network = requests();
  const { api } = await import('./api');
  const reads = new AbortController(); const write = new AbortController();
  const reading = api.raw('/api/persons', { signal: reads.signal }).catch(error => error);
  const saving = api.raw('/api/persons/guardar', { method: 'POST', signal: write.signal }).catch(error => error);
  await waitFor(() => expect(network.reads).toHaveLength(2));
  window.dispatchEvent(new Event('pagehide'));
  expect(network.cancelled).toHaveLength(1);
  expect(network.reads[1].headers.has('X-SATAxis-Query-Id')).toBe(false);
  reads.abort(); write.abort(); await Promise.all([reading, saving]);
});

it('el hook real de Identidades propaga el desmontaje hasta HTTP', async () => {
  const network = requests();
  const { createSataxisQueryClient } = await import('@/shared/query/queryClient');
  const { usePeopleQuery } = await import('@/features/persons/hooks/usePeopleQuery');
  const client = createSataxisQueryClient();
  const wrapper = ({ children }: { children: ReactNode }) => <MemoryRouter><QueryClientProvider client={client}>{children}</QueryClientProvider></MemoryRouter>;
  const view = renderHook(() => usePeopleQuery(true), { wrapper });
  await waitFor(() => expect(network.reads.some(read => read.url.includes('/api/persons?'))).toBe(true));
  view.unmount();
  await waitFor(() => expect(network.cancelled).toHaveLength(1));
  expect(network.reads[0].signal.aborted).toBe(true);
  client.clear();
});

it('cancelar un observador deshabilitado conserva la lectura que otro observador necesita', async () => {
  const network = requests();
  const { api } = await import('./api');
  const { createSataxisQueryClient } = await import('@/shared/query/queryClient');
  const client = createSataxisQueryClient();
  const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const options = (enabled: boolean) => ({ queryKey: ['lectura-compartida'], queryFn: ({ signal }: { signal: AbortSignal }) => api.raw('/api/persons', { signal }), enabled });
  const first = renderHook(({ enabled }) => useQuery(options(enabled)), { wrapper, initialProps: { enabled: true } });
  const second = renderHook(({ enabled }) => useQuery(options(enabled)), { wrapper, initialProps: { enabled: true } });
  await waitFor(() => expect(network.reads).toHaveLength(1));
  act(() => first.rerender({ enabled: false }));
  expect(network.reads[0].signal.aborted).toBe(false);
  act(() => second.rerender({ enabled: false }));
  await waitFor(() => expect(network.reads[0].signal.aborted).toBe(true));
  expect(network.cancelled).toHaveLength(1);
  first.unmount(); second.unmount(); client.clear();
});

it('un vencimiento del servidor no reintenta automáticamente la consulta', async () => {
  const { ApiError } = await import('./api');
  const { createSataxisQueryClient } = await import('@/shared/query/queryClient');
  const client = createSataxisQueryClient();
  const queryFn = vi.fn(async () => { throw new ApiError(504, 'La consulta fue cancelada por tiempo.'); });
  await expect(client.fetchQuery({ queryKey: ['plazo'], queryFn })).rejects.toMatchObject({ status: 504 });
  expect(queryFn).toHaveBeenCalledTimes(1);
  client.clear();
});

it('retira la lectura cuando se desmonta el último observador habilitado aunque quede uno deshabilitado', async () => {
  const network = requests();
  const { api } = await import('./api');
  const { createSataxisQueryClient } = await import('@/shared/query/queryClient');
  const client = createSataxisQueryClient();
  const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const options = (enabled: boolean) => ({ queryKey: ['compartida-con-inactivo'], queryFn: ({ signal }: { signal: AbortSignal }) => api.raw('/api/persons', { signal }), enabled });
  const first = renderHook(() => useQuery(options(true)), { wrapper });
  const second = renderHook(() => useQuery(options(false)), { wrapper });
  await waitFor(() => expect(network.reads).toHaveLength(1));
  first.unmount();
  await waitFor(() => expect(network.reads[0].signal.aborted).toBe(true));
  expect(network.cancelled).toHaveLength(1);
  second.unmount(); client.clear();
});

it('conserva la lectura de una página suspendida para volver con Atrás', async () => {
  const network = requests();
  const { api } = await import('./api');
  const controller = new AbortController();
  const pending = api.raw('/api/persons', { signal: controller.signal }).catch(error => error);
  await waitFor(() => expect(network.reads).toHaveLength(1));
  window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }));
  expect(network.cancelled).toHaveLength(0);
  controller.abort(); await pending;
});

it.each(['JSON', 'archivo histórico'])('mantiene la cancelación remota durante la lectura del cuerpo: %s', async kind => {
  const cancelled: string[] = [];
  let bodyStarted = false;
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, options?: RequestInit) => {
    const url = String(input);
    if (url.includes('sataxis-runtime-config.json')) return new Response(JSON.stringify({ apiBaseUrl: 'https://sataxis.example.invalid' }));
    if (url.includes('/api/querycancellations/')) { cancelled.push(url); return new Response(null, { status: 204 }); }
    const body = new ReadableStream<Uint8Array>({
      start(controller) { options?.signal?.addEventListener('abort', () => controller.error(options.signal?.reason), { once: true }); },
      pull() { bodyStarted = true; },
    });
    return new Response(body, { headers: { 'Content-Type': kind === 'JSON' ? 'application/json' : 'application/pdf' } });
  }));
  localStorage.setItem('sataxis_token', 'sesion-sintetica-de-prueba');
  const { api } = await import('./api');
  const { getReportDownload } = await import('@/features/reports-catalog/api/reportsCatalogRepository');
  const controller = new AbortController();
  const pending = (kind === 'JSON' ? api.raw('/api/persons', { signal: controller.signal })
    : getReportDownload('reporte-de-prueba', controller.signal)).catch(error => error);
  await waitFor(() => expect(bodyStarted).toBe(true));
  controller.abort();
  expect(await pending).toMatchObject({ name: 'AbortError' });
  expect(cancelled).toHaveLength(1);
});

it('cancela la lectura remota si el archivo supera el límite de vista previa', async () => {
  const cancelled: string[] = [];
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL) => {
    const url = String(input);
    if (url.includes('sataxis-runtime-config.json')) return new Response(JSON.stringify({ apiBaseUrl: 'https://sataxis.example.invalid' }));
    if (url.includes('/api/querycancellations/')) { cancelled.push(url); return new Response(null, { status: 204 }); }
    return new Response('archivo', { headers: { 'Content-Length': String(17 * 1024 * 1024) } });
  }));
  localStorage.setItem('sataxis_token', 'sesion-sintetica-de-prueba');
  const { getReportDownload } = await import('@/features/reports-catalog/api/reportsCatalogRepository');
  await expect(getReportDownload('reporte-de-prueba')).rejects.toThrow('El archivo supera la capacidad');
  expect(cancelled).toHaveLength(1);
});
