// @vitest-environment jsdom
import { act, renderHook, waitFor } from '@testing-library/react';
import type { PropsWithChildren } from 'react';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { useCatalogModalCoordinator, useCatalogModalNavigation } from './useCatalogModalNavigation';
import { useCatalogEntityNavigation } from './useCatalogEntityNavigation';

interface Item {
  id: string;
}

function wrapper({ children }: PropsWithChildren) {
  return <MemoryRouter initialEntries={['/catalog']}>{children}</MemoryRouter>;
}

describe('useCatalogModalNavigation', () => {
  it.each([false, true])('una apertura directa respeta el permiso de editar (%s)', async canEdit => {
    const entry = { pathname: '/catalog', state: { positionId: 'same-id', mode: 'edit' } };
    const hook = renderHook(({ allowed }) => {
      const manager = useModalManager<Item>();
      useCatalogModalNavigation('positionId', manager, allowed);
      return manager;
    }, { wrapper: ({ children }) => <MemoryRouter initialEntries={[entry]}>{children}</MemoryRouter>,
      initialProps: { allowed: canEdit } });
    await waitFor(() => expect(hook.result.current.selectedId).toBe('same-id'));
    expect(hook.result.current.isEditing).toBe(canEdit);
    if (canEdit) {
      hook.rerender({ allowed: false });
      expect(hook.result.current.isEditing).toBe(true);
    }
  });

  it('rechaza un atajo a edición que quedó en pantalla antes de revocar el permiso', async () => {
    const hook = renderHook(({ canEdit }) => {
      const manager = useModalManager<Item>();
      return useCatalogModalNavigation('positionId', manager, canEdit);
    }, { wrapper, initialProps: { canEdit: true } });
    const edit = hook.result.current.manager.openEdit!;
    hook.rerender({ canEdit: false });
    await act(async () => { expect(await edit({ id: 'same-id' })).toBe(false); });
    expect(hook.result.current.manager.isOpen).toBe(false);
  });

  it.each(['view', 'edit'] as const)('una acción conservada reabre la ficha después de limpiar el historial (%s)', async mode => {
    const hook = renderHook(() => {
      const baseManager = useModalManager<Item>();
      const navigation = useCatalogModalNavigation('costCenterId', baseManager);
      return { baseManager, navigation };
    }, { wrapper });
    await act(async () => {
      if (mode === 'view') await hook.result.current.navigation.manager.openView({ id: 'same-id' });
      else await hook.result.current.navigation.manager.openEdit?.({ id: 'same-id' });
    });
    await waitFor(() => expect(hook.result.current.baseManager.isOpen).toBe(true));
    await act(async () => { await hook.result.current.baseManager.closeModal(true); });
    const reopen = mode === 'view' ? hook.result.current.navigation.manager.openView
      : hook.result.current.navigation.manager.openEdit!;
    await act(async () => { await hook.result.current.navigation.manager.closeModal(true); });
    await waitFor(() => expect(hook.result.current.navigation.navigation.id).toBeNull());
    await act(async () => { await reopen({ id: 'same-id' }); });
    await waitFor(() => {
      expect(hook.result.current.navigation.navigation.id).toBe('same-id');
      expect(hook.result.current.baseManager.isOpen).toBe(true);
      expect(hook.result.current.baseManager.isEditing).toBe(mode === 'edit');
    });
  });

  it('la reapertura conserva el control de entrada a edición vigente', async () => {
    const hook = renderHook(({ blocked }) => {
      const baseManager = useModalManager<Item>();
      const entityNavigation = useCatalogEntityNavigation('positionId');
      const navigation = useCatalogModalCoordinator(entityNavigation, baseManager, { selectionManager: {
        openViewById: baseManager.openViewById,
        openEditById: id => blocked ? Promise.resolve(false) : baseManager.openEditById(id),
      } });
      return { baseManager, navigation };
    }, { wrapper, initialProps: { blocked: false } });
    await act(async () => { await hook.result.current.navigation.manager.openEdit?.({ id: 'same-id' }); });
    await waitFor(() => expect(hook.result.current.baseManager.isEditing).toBe(true));
    await act(async () => { await hook.result.current.baseManager.closeModal(true); });
    hook.rerender({ blocked: true });
    await act(async () => {
      expect(await hook.result.current.navigation.manager.openEdit?.({ id: 'same-id' })).toBe(false);
    });
    expect(hook.result.current.baseManager.isOpen).toBe(false);
  });

  it('reabre la misma selección si la superficie se cerró antes de limpiar la navegación', async () => {
    const hook = renderHook(() => {
      const baseManager = useModalManager<Item>();
      const navigation = useCatalogModalNavigation('costCenterId', baseManager);
      return { baseManager, navigation };
    }, { wrapper });

    await act(async () => {
      await hook.result.current.navigation.manager.openView({ id: 'same-id' });
    });
    await waitFor(() => expect(hook.result.current.baseManager.isOpen).toBe(true));

    await act(async () => {
      await hook.result.current.baseManager.closeModal(true);
    });
    expect(hook.result.current.baseManager.isOpen).toBe(false);

    await act(async () => {
      await hook.result.current.navigation.manager.openView({ id: 'same-id' });
    });

    expect(hook.result.current.baseManager.isOpen).toBe(true);
    expect(hook.result.current.baseManager.selectedId).toBe('same-id');
  });
});
