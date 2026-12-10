// @vitest-environment jsdom
import { act, renderHook } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import { useModalManager } from './useModalManager';

it('usa el control anidado vigente y restaura el anterior al desmontarlo', async () => {
  const item = { id: 'uno' };
  const hook = renderHook(() => useModalManager('view', item));
  const outer = vi.fn().mockResolvedValue(true);
  const inner = vi.fn().mockResolvedValue(false);
  const removeOuter = hook.result.current.registerBeforeEdit(outer);
  const removeInner = hook.result.current.registerBeforeEdit(inner);
  let allowed = true;
  await act(async () => { allowed = await hook.result.current.openEditById(item.id); });
  expect(allowed).toBe(false);
  expect(hook.result.current.isViewing).toBe(true);
  expect(outer).not.toHaveBeenCalled();
  removeInner();
  await act(async () => { allowed = await hook.result.current.openEdit(item); });
  expect(allowed).toBe(true);
  expect(outer).toHaveBeenCalledOnce();
  expect(hook.result.current.isEditing).toBe(true);
  removeOuter();
});

it('no vuelve a abrir la ficha si se cierra mientras espera la lectura', async () => {
  const item = { id: 'uno' };
  const hook = renderHook(() => useModalManager('view', item));
  let resolve!: (value: boolean) => void;
  hook.result.current.registerBeforeEdit(() => new Promise(done => { resolve = done; }));
  let pending!: Promise<boolean>;
  act(() => { pending = hook.result.current.openEditById(item.id); });
  await act(async () => { await hook.result.current.closeModal(true); });
  await act(async () => { resolve(true); expect(await pending).toBe(false); });
  expect(hook.result.current.isOpen).toBe(false);
});

it('permite definir una identidad de selección distinta del id de dominio', async () => {
  const item = { id: 'entidad-uno', navigationKey: 'Tribe:entidad-uno' };
  const hook = renderHook(() => useModalManager<typeof item>(
    'none',
    null,
    null,
    { getItemId: current => current.navigationKey },
  ));

  await act(async () => { await hook.result.current.openView(item); });

  expect(hook.result.current.selectedItem).toBe(item);
  expect(hook.result.current.selectedId).toBe('Tribe:entidad-uno');
  expect(hook.result.current.isViewing).toBe(true);
});

it('un cierre anterior no borra una ficha abierta mientras esperaba su guard', async () => {
  const hook = renderHook(() => useModalManager<{ id: string }>('view', { id: 'anterior' }));
  let resolve!: (value: boolean) => void;
  hook.result.current.registerBeforeClose(() => new Promise(done => { resolve = done; }));
  let closing!: Promise<boolean>;
  act(() => { closing = hook.result.current.closeModal(); });
  hook.result.current.registerBeforeClose(null);
  await act(async () => { await hook.result.current.openViewById('nueva'); });
  await act(async () => { resolve(true); expect(await closing).toBe(false); });
  expect(hook.result.current.selectedId).toBe('nueva');
  expect(hook.result.current.isViewing).toBe(true);
});
