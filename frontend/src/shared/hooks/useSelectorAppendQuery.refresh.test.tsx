// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClientProvider, focusManager } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { createSataxisQueryClient } from '@/shared/query/queryClient';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSysRoleAssignmentOptions } from '@/features/sysroles/hooks/useSysRoleAssignmentOptions';
import * as rolesRepository from '@/features/sysroles/api/sysRolesRepository';
import { useSelectorAppendQuery, type SelectorPagedResult } from './useSelectorAppendQuery';

const clients: ReturnType<typeof createSataxisQueryClient>[] = [];
let visible = true;
function wrapper() {
  const client = createSataxisQueryClient();
  client.setDefaultOptions({ queries: { ...client.getDefaultOptions().queries, retry: false } });
  clients.push(client);
  return { client, Wrapper: ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider> };
}
async function focusTab() {
  await act(async () => {
    visible = false;
    document.dispatchEvent(new Event('visibilitychange', { bubbles: true }));
    visible = true;
    document.dispatchEvent(new Event('visibilitychange', { bubbles: true }));
  });
}
beforeEach(() => {
  visible = true;
  focusManager.setFocused(undefined);
  vi.spyOn(document, 'visibilityState', 'get').mockImplementation(() => visible ? 'visible' : 'hidden');
});
afterEach(() => {
  cleanup(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); focusManager.setFocused(undefined);
});

it('actualiza la primera página de un selector acumulativo al recuperar el foco', async () => {
  let rows = [{ id: 'anterior' }];
  const fetchPage = vi.fn(async () => ({ items: rows, total: rows.length }));
  const { Wrapper } = wrapper();
  const { result } = renderHook(() => useSelectorAppendQuery({
    queryKeyPrefix: DOMAIN_QUERIES.persons.keys.select,
    fetchPage, mapToSelectorItem: item => item,
  }), { wrapper: Wrapper });
  await waitFor(() => expect(result.current.data).toHaveLength(1));
  rows = [...rows, { id: 'nuevo' }];
  await focusTab();
  await waitFor(() => expect(result.current.data).toHaveLength(2));
  expect(fetchPage).toHaveBeenCalledTimes(2);
});

it('no mezcla la primera página nueva con páginas anexadas anteriores', async () => {
  let rows = ['a', 'b', 'c', 'd'].map(id => ({ id }));
  const { Wrapper, client } = wrapper();
  const prefix = DOMAIN_QUERIES.persons.keys.list;
  const { result } = renderHook(() => useSelectorAppendQuery({
    queryKeyPrefix: prefix, pageSize: 2,
    fetchPage: async (page, size) => ({ items: rows.slice((page - 1) * size, page * size), total: rows.length }),
    mapToSelectorItem: item => item,
  }), { wrapper: Wrapper });
  await waitFor(() => expect(result.current.data).toHaveLength(2));
  await act(async () => { await result.current.fetchNextPage(); });
  await waitFor(() => expect(result.current.data).toHaveLength(4));
  rows = ['a', 'e'].map(id => ({ id }));
  await act(async () => { await client.invalidateQueries({ queryKey: prefix }); });
  await waitFor(() => expect(result.current.data[1].id).toBe('e'));
  expect(result.current.data.map(item => item.id)).toEqual(['a', 'e']);
});

it('actualiza los roles de un Grupo al recuperar el foco', async () => {
  const role = { id: '11111111-1111-4111-8111-111111111111', code: 'UNO', name: 'Uno', description: '', isActive: true, isSystemRole: false, rowVersion: '', sysMenuPermissionsJson: '{}', deletionPending: false, deletionTaskId: null, directUserCount: 0, groupCount: 0, sysUserIds: [], sysGroupIds: [], sysUserCollectionVersion: '', sysGroupCollectionVersion: '', assignedUsers: [], assignedGroups: [] };
  let rows = [role];
  vi.spyOn(rolesRepository, 'listSysRoles').mockImplementation(async () => ({ items: rows, total: rows.length, page: 1, pageSize: 100 }));
  const { Wrapper } = wrapper();
  const { result } = renderHook(() => useSysRoleAssignmentOptions(''), { wrapper: Wrapper });
  await waitFor(() => expect(result.current.data).toHaveLength(1));
  rows = [...rows, { ...role, id: '22222222-2222-4222-8222-222222222222', code: 'DOS', name: 'Dos' }];
  await focusTab();
  await waitFor(() => expect(result.current.data).toHaveLength(2));
  expect(rolesRepository.listSysRoles).toHaveBeenCalledTimes(2);
});

it('no anexa una página tardía del filtro anterior después de cambiar de ámbito', async () => {
  let completePage: (value: SelectorPagedResult<{ id: string }>) => void = () => { throw new Error('No se inició la página de prueba.'); };
  const { Wrapper } = wrapper();
  const { result, rerender } = renderHook(({ scope }) => useSelectorAppendQuery({
    queryKeyPrefix: [...DOMAIN_QUERIES.persons.keys.list, scope], pageSize: 2,
    fetchPage: async page => page === 1
      ? { items: [{ id: `${scope}-1` }, { id: `${scope}-2` }], total: 4 }
      : new Promise<SelectorPagedResult<{ id: string }>>(resolve => { completePage = resolve; }),
    mapToSelectorItem: item => item,
  }), { wrapper: Wrapper, initialProps: { scope: 'anterior' } });
  await waitFor(() => expect(result.current.data[0]?.id).toBe('anterior-1'));
  let pendingPage: Promise<void> | undefined;
  act(() => { pendingPage = result.current.fetchNextPage(); });
  rerender({ scope: 'nuevo' });
  await waitFor(() => expect(result.current.data[0]?.id).toBe('nuevo-1'));
  await act(async () => {
    completePage({ items: [{ id: 'anterior-3' }, { id: 'anterior-4' }], total: 4 });
    await pendingPage;
  });
  expect(result.current.data.map(item => item.id)).toEqual(['nuevo-1', 'nuevo-2']);
});

it('reabrir muestra la caché y recupera sólo la primera página con una lectura nueva', async () => {
  let rows = ['a', 'b', 'c', 'd'].map(id => ({ id }));
  const fetchPage = vi.fn(async (page: number, size: number) => ({
    items: rows.slice((page - 1) * size, page * size), total: rows.length,
  }));
  const { Wrapper } = wrapper();
  const { result, rerender } = renderHook(({ enabled }) => useSelectorAppendQuery({
    queryKeyPrefix: DOMAIN_QUERIES.persons.keys.list, pageSize: 2, enabled,
    fetchPage, mapToSelectorItem: item => item,
  }), { wrapper: Wrapper, initialProps: { enabled: true } });
  await waitFor(() => expect(result.current.data).toHaveLength(2));
  await act(async () => { await result.current.fetchNextPage(); });
  await waitFor(() => expect(result.current.data).toHaveLength(4));
  rerender({ enabled: false });
  const priorCalls = fetchPage.mock.calls.length;
  rows = ['a', 'e', 'f', 'g'].map(id => ({ id }));
  rerender({ enabled: true });
  expect(result.current.data.map(item => item.id)).toEqual(['a', 'b']);
  await waitFor(() => expect(result.current.data.map(item => item.id)).toEqual(['a', 'e']));
  expect(fetchPage).toHaveBeenCalledTimes(priorCalls + 1);
  expect(fetchPage).toHaveBeenLastCalledWith(1, 2, '', expect.any(AbortSignal));
});

it('no inicia consultas al volver a la pestaña si el selector está deshabilitado', async () => {
  const fetchPage = vi.fn(async () => ({ items: [{ id: 'a' }], total: 1 }));
  const { Wrapper } = wrapper();
  const { result } = renderHook(() => useSelectorAppendQuery({
    queryKeyPrefix: DOMAIN_QUERIES.persons.keys.list, enabled: false,
    fetchPage, mapToSelectorItem: item => item,
  }), { wrapper: Wrapper });
  await focusTab();
  await act(async () => { await result.current.refetch(); });
  expect(fetchPage).not.toHaveBeenCalled();
});

it('comparte una petición de página en curso frente a dos intentos simultáneos', async () => {
  let completePage: (value: SelectorPagedResult<{ id: string }>) => void = () => { throw new Error('No se inició la página.'); };
  const fetchPage = vi.fn(async (page: number) => page === 1
    ? { items: [{ id: 'a' }], total: 2 }
    : new Promise<SelectorPagedResult<{ id: string }>>(resolve => { completePage = resolve; }));
  const { Wrapper } = wrapper();
  const { result } = renderHook(() => useSelectorAppendQuery({
    queryKeyPrefix: DOMAIN_QUERIES.persons.keys.list, pageSize: 1,
    fetchPage, mapToSelectorItem: item => item,
  }), { wrapper: Wrapper });
  await waitFor(() => expect(result.current.data).toHaveLength(1));
  let first: Promise<void> | undefined;
  let second: Promise<void> | undefined;
  act(() => { first = result.current.fetchNextPage(); second = result.current.fetchNextPage(); });
  expect(fetchPage).toHaveBeenCalledTimes(2);
  await act(async () => { completePage({ items: [{ id: 'b' }], total: 2 }); await Promise.all([first, second]); });
  expect(result.current.data.map(item => item.id)).toEqual(['a', 'b']);
});

it('conserva sujetos de distinto tipo aunque compartan un identificador', async () => {
  const { Wrapper } = wrapper();
  const { result } = renderHook(() => useSelectorAppendQuery({
    queryKeyPrefix: DOMAIN_QUERIES.approvers.keys.list, pageSize: 1,
    fetchPage: async page => ({ items: [{ id: 'compartido', type: page === 1 ? 'User' : 'Group' }], total: 2 }),
    mapToSelectorItem: item => item,
    getItemId: item => `${item.type}:${item.id}`,
  }), { wrapper: Wrapper });
  await waitFor(() => expect(result.current.data).toHaveLength(1));
  await act(async () => { await result.current.fetchNextPage(); });
  expect(result.current.data.map(item => item.type)).toEqual(['User', 'Group']);
});

it.each(['desmontar', 'deshabilitar', 'cambiar filtro', 'refrescar'] as const)(
  'cancela una página adicional al %s sin publicar errores ni filas tardías', async action => {
    let continuationSignal: AbortSignal | undefined;
    const fetchPage = vi.fn(async (page: number, _size: number, _search: string, signal?: AbortSignal) => {
      if (page === 1) return { items: [{ id: 'primero' }], total: 2 };
      continuationSignal = signal;
      return await new Promise<SelectorPagedResult<{ id: string }>>((_resolve, reject) => {
        signal?.addEventListener('abort', () => reject(signal.reason), { once: true });
      });
    });
    const { Wrapper } = wrapper();
    const view = renderHook(({ enabled, search }) => useSelectorAppendQuery({
      queryKeyPrefix: DOMAIN_QUERIES.persons.keys.list, pageSize: 1, enabled, search,
      fetchPage, mapToSelectorItem: item => item,
    }), { wrapper: Wrapper, initialProps: { enabled: true, search: '' } });
    await waitFor(() => expect(view.result.current.data).toHaveLength(1));
    let pending: Promise<void> | undefined;
    act(() => { pending = view.result.current.fetchNextPage(); });
    await waitFor(() => expect(continuationSignal).toBeDefined());
    await act(async () => {
      if (action === 'desmontar') view.unmount();
      else if (action === 'deshabilitar') view.rerender({ enabled: false, search: '' });
      else if (action === 'cambiar filtro') view.rerender({ enabled: true, search: 'otro' });
      else await view.result.current.refetch();
    });
    await waitFor(() => expect(continuationSignal?.aborted).toBe(true));
    await act(async () => { await pending; });
    if (action !== 'desmontar') {
      expect(view.result.current.isError).toBe(false);
      expect(view.result.current.data.map(item => item.id)).toEqual(['primero']);
    }
  },
);
