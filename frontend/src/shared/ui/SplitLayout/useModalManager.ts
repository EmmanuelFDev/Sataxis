import { useCallback, useMemo, useRef, useState } from 'react';
import type { EntityId } from '@/shared/entityId';

export type ModalContentMode = 'none' | 'view' | 'edit' | 'create';

export interface UseModalManagerOptions<T> {
  getItemId?: (item: T) => EntityId | null;
}

export function useModalManager<T = any>(
  initialContent: ModalContentMode = 'none',
  initialItem: T | null = null,
  initialId: EntityId | null = null,
  options: UseModalManagerOptions<T> = {},
) {
  const resolveItemId = useCallback((item: T | null): EntityId | null => {
    if (!item) return null;
    return options.getItemId?.(item)
      ?? ((item as Record<string, unknown>).id as EntityId | null | undefined)
      ?? null;
  }, [options.getItemId]);
  const [selectedItem, setSelectedItem] = useState<T | null>(initialItem);
  const [selectedId, setSelectedId] = useState<EntityId | null>(
    initialId ?? resolveItemId(initialItem)
  );
  const [activeContent, setActiveContent] = useState<ModalContentMode>(initialContent);
  const beforeChangeRef = useRef<(() => Promise<boolean>) | null>(null);
  const beforeEditRef = useRef(new Map<symbol, () => Promise<boolean>>());
  // Un guard anterior no puede aplicar su resultado sobre una selección nueva.
  const selectionChangeRef = useRef(0);
  const currentSelection = useRef({ selectedId, activeContent });
  currentSelection.current = { selectedId, activeContent };

  const registerBeforeClose = useCallback((fn: (() => Promise<boolean>) | null) => {
    beforeChangeRef.current = fn;
  }, []);

  const registerBeforeEdit = useCallback((fn: () => Promise<boolean>) => {
    const token = Symbol('before-edit');
    beforeEditRef.current.set(token, fn);
    return () => { beforeEditRef.current.delete(token); };
  }, []);

  const allowSameItemEdit = useCallback(async (id: EntityId) => {
    const guard = Array.from(beforeEditRef.current.values()).pop();
    if (guard && !await guard()) return false;
    return currentSelection.current.activeContent === 'view'
      && String(currentSelection.current.selectedId) === String(id);
  }, []);

  const openView = useCallback(async (item: T): Promise<boolean> => {
    const request = ++selectionChangeRef.current;
    const itemId = resolveItemId(item);
    if (
      itemId !== null
      && selectedId !== null
      && String(itemId) === String(selectedId)
      && (activeContent === 'view' || activeContent === 'edit')
    ) {
      setSelectedItem(item);
      setActiveContent('view');
      return true;
    }
    if (beforeChangeRef.current) {
      const allowed = await beforeChangeRef.current();
      if (!allowed) return false;
    }
    if (request !== selectionChangeRef.current) return false;
    setSelectedItem(item);
    setSelectedId(itemId);
    setActiveContent('view');
    return true;
  }, [activeContent, resolveItemId, selectedId]);

  const handleEdit = useCallback(async (item: T): Promise<boolean> => {
    const request = ++selectionChangeRef.current;
    const itemId = resolveItemId(item);
    if (
      itemId !== null
      && selectedId !== null
      && String(itemId) === String(selectedId)
      && (activeContent === 'view' || activeContent === 'edit')
    ) {
      if (activeContent === 'view' && !await allowSameItemEdit(itemId)) return false;
      if (request !== selectionChangeRef.current) return false;
      setSelectedItem(item);
      setActiveContent('edit');
      return true;
    }
    if (beforeChangeRef.current) {
      const allowed = await beforeChangeRef.current();
      if (!allowed) return false;
    }
    if (request !== selectionChangeRef.current) return false;
    setSelectedItem(item);
    setSelectedId(itemId);
    setActiveContent('edit');
    return true;
  }, [activeContent, selectedId, allowSameItemEdit, resolveItemId]);

  const openViewById = useCallback(async (id: EntityId): Promise<boolean> => {
    const request = ++selectionChangeRef.current;
    if (
      selectedId !== null
      && String(id) === String(selectedId)
      && (activeContent === 'view' || activeContent === 'edit')
    ) {
      setActiveContent('view');
      return true;
    }
    if (beforeChangeRef.current) {
      const allowed = await beforeChangeRef.current();
      if (!allowed) return false;
    }
    if (request !== selectionChangeRef.current) return false;
    setSelectedId(id);
    setSelectedItem((prev) => (resolveItemId(prev) === id ? prev : null));
    setActiveContent('view');
    return true;
  }, [activeContent, resolveItemId, selectedId]);

  const openEditById = useCallback(async (id: EntityId): Promise<boolean> => {
    const request = ++selectionChangeRef.current;
    if (
      selectedId !== null
      && String(id) === String(selectedId)
      && (activeContent === 'view' || activeContent === 'edit')
    ) {
      if (activeContent === 'view' && !await allowSameItemEdit(id)) return false;
      if (request !== selectionChangeRef.current) return false;
      setActiveContent('edit');
      return true;
    }
    if (beforeChangeRef.current) {
      const allowed = await beforeChangeRef.current();
      if (!allowed) return false;
    }
    if (request !== selectionChangeRef.current) return false;
    setSelectedId(id);
    setSelectedItem((prev) => (resolveItemId(prev) === id ? prev : null));
    setActiveContent('edit');
    return true;
  }, [activeContent, selectedId, allowSameItemEdit, resolveItemId]);

  const openModal = useCallback(async (): Promise<boolean> => {
    const request = ++selectionChangeRef.current;
    if (beforeChangeRef.current) {
      const allowed = await beforeChangeRef.current();
      if (!allowed) return false;
    }
    if (request !== selectionChangeRef.current) return false;
    setSelectedItem(null);
    setSelectedId(null);
    setActiveContent('create');
    return true;
  }, []);

  const closeModal = useCallback(async (force: boolean = false): Promise<boolean> => {
    const request = ++selectionChangeRef.current;
    // Sólo true explícito autoriza omitir el guard; un evento de UI no lo hace.
    if (force !== true && beforeChangeRef.current) {
      const allowed = await beforeChangeRef.current();
      if (!allowed) return false;
    }
    if (request !== selectionChangeRef.current) return false;
    setActiveContent('none');
    setSelectedItem(null);
    setSelectedId(null);
    return true;
  }, []);

  const setIsEditing = useCallback((editing: boolean) => {
    // Un callback de guardado puede terminar después de cerrar el modal.
    // Resolver contra el modo vigente evita volver a abrir una ficha vacía.
    setActiveContent(current =>
      current === 'view' || current === 'edit'
        ? (editing ? 'edit' : 'view')
        : current
    );
  }, []);

  return useMemo(() => ({
    selectedItem,
    selectedId,
    activeContent,
    isViewing: activeContent === 'view',
    isEditing: activeContent === 'edit',
    isCreating: activeContent === 'create',
    isOpen: activeContent !== 'none',
    openView,
    openEdit: handleEdit,
    handleEdit,
    openViewById,
    openEditById,
    openModal,
    closeModal,
    setIsEditing,
    setSelectedItem,
    setSelectedId,
    setActiveContent,
    registerBeforeClose,
    registerBeforeEdit,
  }), [
    activeContent,
    closeModal,
    handleEdit,
    openEditById,
    openModal,
    openView,
    openViewById,
    registerBeforeClose,
    registerBeforeEdit,
    selectedId,
    selectedItem,
    setIsEditing,
  ]);
}

export default useModalManager;
