// @vitest-environment jsdom
import { act, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query';
import { expect, it, vi } from 'vitest';
import { useFreshDetailForEdit } from './useFreshDetailForEdit';

it('relee al abrir y reabrir con caché reciente, pero editar conserva lo mostrado sin otra petición', async () => {
  const previous = { id: 'uno', name: 'Anterior', rowVersion: 'anterior', blocked: false };
  const current = { ...previous, name: 'Actual', rowVersion: 'actual' };
  let resolve!: (item: typeof previous) => void;
  const read = vi.fn().mockImplementationOnce(() => new Promise<typeof previous>(done => { resolve = done; }))
    .mockResolvedValue({ ...current, rowVersion: 'posterior' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData(['detail', previous.id], previous);
  const open = () => renderHook(() => {
    const query = useQuery({ queryKey: ['detail', previous.id], queryFn: read, staleTime: 60_000, refetchOnMount: 'always' });
    return useFreshDetailForEdit(previous.id, query);
  }, { wrapper: ({ children }) => <QueryClientProvider client={client}>{children}</QueryClientProvider> });
  const hook = open();
  const prepare = vi.fn();
  const setEditing = vi.fn();
  expect(hook.result.current.item).toBeUndefined();
  await act(async () => {
    expect(await hook.result.current.beginEdit(prepare, setEditing, item => item.blocked)).toBe(false);
    resolve(current);
  });
  await waitFor(() => expect(hook.result.current.item).toEqual(current));
  await act(async () => { expect(await hook.result.current.beginEdit(prepare, setEditing, item => item.blocked)).toBe(true); });
  expect(prepare).toHaveBeenCalledExactlyOnceWith(current);
  expect(setEditing).toHaveBeenCalledExactlyOnceWith(true);
  expect(read).toHaveBeenCalledTimes(1);
  hook.unmount();
  const reopened = open();
  await waitFor(() => expect(reopened.result.current.item?.rowVersion).toBe('posterior'));
  expect(read).toHaveBeenCalledTimes(2);
  reopened.unmount(); client.clear();
});

it('una consulta de fondo pendiente no agrega otra lectura ni cambia la versión usada para empezar a editar', async () => {
  const item = { id: 'uno', name: 'Mostrado', rowVersion: 'original' };
  let resolve!: (value: typeof item) => void;
  const read = vi.fn().mockResolvedValueOnce(item).mockImplementationOnce(
    () => new Promise<typeof item>(done => { resolve = done; }),
  );
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const hook = renderHook(() => {
    const query = useQuery({ queryKey: ['detail', item.id], queryFn: read });
    return useFreshDetailForEdit(item.id, query);
  }, { wrapper: ({ children }) => <QueryClientProvider client={client}>{children}</QueryClientProvider> });
  await waitFor(() => expect(hook.result.current.item).toEqual(item));
  let refresh!: Promise<void>;
  act(() => { refresh = client.invalidateQueries({ queryKey: ['detail', item.id] }); });
  const prepare = vi.fn(); const setEditing = vi.fn();
  await act(async () => { await hook.result.current.beginEdit(prepare, setEditing, () => false); });
  expect(prepare).toHaveBeenCalledExactlyOnceWith(item);
  expect(read).toHaveBeenCalledTimes(2);
  await act(async () => { resolve({ ...item, rowVersion: 'remota' }); await refresh; });
  expect(prepare).toHaveBeenCalledTimes(1);
  hook.unmount(); client.clear();
});

it.each(['error', 'bloqueo'])('no inicia edición con %s ni intenta otra lectura para eludirlo', async state => {
  const item = { id: 'uno', blocked: state === 'bloqueo' };
  const read = state === 'error' ? vi.fn().mockRejectedValue(new Error('Sin conexión')) : vi.fn().mockResolvedValue(item);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const hook = renderHook(() => {
    const query = useQuery({ queryKey: ['detail', item.id], queryFn: read });
    return useFreshDetailForEdit(item.id, query);
  }, { wrapper: ({ children }) => <QueryClientProvider client={client}>{children}</QueryClientProvider> });
  await waitFor(() => expect(state === 'error' ? hook.result.current.isError : Boolean(hook.result.current.item)).toBe(true));
  const prepare = vi.fn(); const setEditing = vi.fn();
  await act(async () => { expect(await hook.result.current.beginEdit(prepare, setEditing, value => value.blocked)).toBe(false); });
  expect(read).toHaveBeenCalledTimes(1);
  expect(prepare).not.toHaveBeenCalled();
  expect(setEditing).not.toHaveBeenCalled();
  hook.unmount(); client.clear();
});
