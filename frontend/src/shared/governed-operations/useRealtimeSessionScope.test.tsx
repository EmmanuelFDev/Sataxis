// @vitest-environment jsdom
import { cleanup, renderHook, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { useRealtimeSessionScope } from './useRealtimeSessionScope';

beforeEach(() => vi.stubGlobal('crypto', {
  subtle: {
    // Digest determinista para comprobar el ámbito y la separación de protocolos.
    digest: vi.fn(async (_algorithm: string, input: Uint8Array) => {
      const bytes = new Uint8Array(32);
      input.forEach((value, index) => { bytes[index % 16] = (bytes[index % 16] * 31 + value) % 256; });
      return bytes.buffer;
    }),
  },
}));
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

it('separa la coordinación de una pestaña con el protocolo anterior', async () => {
  const userId = 'usuario-de-prueba';
  const legacyDigest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(userId));
  const legacyScope = Array.from(new Uint8Array(legacyDigest).slice(0, 16),
    byte => byte.toString(16).padStart(2, '0')).join('');
  const { result } = renderHook(() => useRealtimeSessionScope(userId, false));
  await waitFor(() => expect(result.current).not.toBeNull());
  expect(result.current).not.toBe(legacyScope);
  expect(result.current).not.toContain(userId);
});

it('comparte ámbito entre pestañas del mismo usuario y lo separa de otro usuario', async () => {
  const first = renderHook(() => useRealtimeSessionScope('usuario-uno', false));
  const second = renderHook(() => useRealtimeSessionScope('usuario-uno', false));
  const other = renderHook(() => useRealtimeSessionScope('usuario-dos', false));
  await waitFor(() => {
    expect(first.result.current).not.toBeNull();
    expect(second.result.current).not.toBeNull();
    expect(other.result.current).not.toBeNull();
  });
  expect(second.result.current).toBe(first.result.current);
  expect(other.result.current).not.toBe(first.result.current);
});

it('retira el ámbito al vencer la sesión y conserva su identidad al recuperarla', async () => {
  const { result, rerender } = renderHook(
    ({ expired }) => useRealtimeSessionScope('usuario-de-prueba', expired),
    { initialProps: { expired: false } },
  );
  await waitFor(() => expect(result.current).not.toBeNull());
  const scope = result.current;
  rerender({ expired: true });
  expect(result.current).toBeNull();
  rerender({ expired: false });
  await waitFor(() => expect(result.current).toBe(scope));
});

it('separa sesiones AD y cambia el ámbito cuando se revoca una concesión', async () => {
  const { result, rerender } = renderHook(
    ({ session, grants }) => useRealtimeSessionScope('usuario-ad', false, session, grants),
    { initialProps: { session: 'sesión-1', grants: ['Position.Read'] } },
  );
  await waitFor(() => expect(result.current).not.toBeNull());
  const first = result.current;
  rerender({ session: 'sesión-2', grants: ['Position.Read'] });
  expect(result.current).toBeNull();
  await waitFor(() => expect(result.current).not.toBeNull());
  expect(result.current).not.toBe(first);
  const second = result.current;
  rerender({ session: 'sesión-2', grants: [] });
  expect(result.current).toBeNull();
  await waitFor(() => expect(result.current).not.toBeNull());
  expect(result.current).not.toBe(second);
});
