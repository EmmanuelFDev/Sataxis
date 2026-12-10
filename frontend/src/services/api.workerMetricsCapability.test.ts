// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it, vi } from 'vitest';

beforeEach(() => { vi.resetModules(); localStorage.clear(); });
afterEach(() => { vi.unstubAllGlobals(); localStorage.clear(); });

it.each([true, false])('conserva la capacidad explícita en ingreso y recuperación de sesión: %s', async canReadWorkerMetrics => {
  const sysUser = { sysUserPublicId: '339d9129-08b6-4ecb-8e13-aa650493ec33', username: 'prueba',
    email: 'prueba@example.invalid', displayName: 'Prueba', roles: ['ROL_PERSONALIZADO'], canReadWorkerMetrics };
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL) => {
    const url = String(input);
    const body = url.includes('sataxis-runtime-config.json') ? { apiBaseUrl: 'https://sataxis.example.invalid' }
      : url.endsWith('/api/auth/login') ? { accessToken: 'token-sólo-de-prueba', expiresAt: '2026-11-22T23:00:00Z', sysUser }
      : sysUser;
    return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } });
  }));
  const { api } = await import('./api');
  expect((await api.me()).canReadWorkerMetrics).toBe(canReadWorkerMetrics);
  expect((await api.login('prueba', 'clave-sólo-de-prueba')).sysUser.canReadWorkerMetrics).toBe(canReadWorkerMetrics);
});
