// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it, vi } from 'vitest';

beforeEach(() => { vi.resetModules(); localStorage.clear(); vi.stubEnv('VITE_API_TIMEOUT_MS', '75000'); });
afterEach(() => { vi.useRealTimers(); vi.unstubAllGlobals(); vi.unstubAllEnvs(); localStorage.clear(); });

function pendingFetch() {
  let signal: AbortSignal | null | undefined;
  const fetch = vi.fn(async (input: RequestInfo | URL, options?: RequestInit) => {
    if (String(input).includes('sataxis-runtime-config.json')) return new Response(JSON.stringify({ apiBaseUrl: 'https://sataxis.example.invalid' }),
      { status: 200, headers: { 'Content-Type': 'application/json' } });
    if (String(input).includes('/api/querycancellations/')) return new Response(null, { status: 204 });
    expect(options).not.toHaveProperty('timeoutMs');
    signal = options?.signal;
    return new Promise<Response>((_resolve, reject) => {
      signal?.addEventListener('abort', () => reject(new DOMException('Solicitud cancelada', 'AbortError')), { once: true });
    });
  });
  vi.stubGlobal('fetch', fetch);
  return { signal: () => signal };
}

it.each([75000, 180000])('respeta el plazo de consulta %s y conserva el valor general cuando no hay excepción', async timeoutMs => {
  const pending = pendingFetch();
  const { api, ApiError } = await import('./api');
  vi.useFakeTimers();
  const result = api.raw('/api/consulta', timeoutMs === 75000 ? {} : { timeoutMs }).catch((error: unknown) => error);
  await vi.waitFor(() => expect(pending.signal()).toBeDefined());
  await vi.advanceTimersByTimeAsync(timeoutMs - 1000);
  expect(pending.signal()?.aborted).toBe(false);
  await vi.advanceTimersByTimeAsync(1100);
  const error = await result;
  expect(error).toBeInstanceOf(ApiError);
  expect(error instanceof Error ? error.message : '').toContain(`${timeoutMs / 1000} segundos`);
});

it('conserva la cancelación del usuario durante una consulta con plazo mayor', async () => {
  const pending = pendingFetch();
  const { api } = await import('./api');
  const controller = new AbortController();
  const result = api.raw('/api/consulta', { timeoutMs: 180000, signal: controller.signal }).catch((error: unknown) => error);
  await vi.waitFor(() => expect(pending.signal()).toBeDefined());
  controller.abort();
  const error = await result;
  expect(error).toBeInstanceOf(DOMException);
  expect(error instanceof DOMException ? error.name : '').toBe('AbortError');
});
