import { useCallback, useMemo, useRef } from 'react';
import type { EntityId } from '@/shared/entityId';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import {
  useAgileEntityNavigation,
  type AgileEntityNavigationKey,
} from './useAgileEntityNavigation';

/**
 * Compone el estado del modal con la entrada de React Router. Los eventos de UI
 * escriben history; Back/Forward aplica esa entrada nuevamente al manager.
 */
interface AgileModalManagerOptions<T extends { id: EntityId }> {
  items?: readonly T[];
  ready?: boolean;
  getItemId?: (item: T) => EntityId;
  canEdit?: boolean;
  canCreate?: boolean;
}

export function useAgileModalManager<T extends { id: EntityId }>(
  navigationKey: AgileEntityNavigationKey,
  { items, ready = true, getItemId, canEdit = true, canCreate = true }: AgileModalManagerOptions<T> = {},
) {
  const resolveItemId = useCallback(
    (item: T) => getItemId?.(item) ?? item.id,
    [getItemId],
  );
  const baseManager = useModalManager<T>('none', null, null, {
    getItemId: resolveItemId,
  });
  const entityNavigation = useAgileEntityNavigation(navigationKey);
  const knownItemsRef = useRef(new Map<string, T>());
  const isClosingFromHistoryRef = useRef(false);

  if (items) {
    for (const item of items) {
      const id = resolveItemId(item);
      if (id !== null && id !== '') knownItemsRef.current.set(String(id), item);
    }
  }

  const restoreCurrentSelection = useCallback(() => {
    if (baseManager.isCreating) {
      entityNavigation.replaceSelection(null, 'create');
      return;
    }
    if (baseManager.selectedId !== null) {
      entityNavigation.replaceSelection(
        String(baseManager.selectedId),
        baseManager.isEditing ? 'edit' : 'view',
      );
      return;
    }
    entityNavigation.clearSelection();
  }, [
    baseManager.isCreating,
    baseManager.isEditing,
    baseManager.selectedId,
    entityNavigation,
  ]);

  const historySelectionManager = useMemo(() => ({
    isOpen: baseManager.isOpen,
    openViewById: async (id: EntityId) => {
      if (
        baseManager.isViewing
        && baseManager.selectedId !== null
        && String(baseManager.selectedId) === String(id)
      ) return true;
      const knownItem = knownItemsRef.current.get(String(id));
      if (knownItem) return baseManager.openView(knownItem);
      return baseManager.openViewById(id);
    },
    openEditById: async (id: EntityId) => {
      if (
        baseManager.isEditing
        && baseManager.selectedId !== null
        && String(baseManager.selectedId) === String(id)
      ) return true;
      const knownItem = knownItemsRef.current.get(String(id));
      if (knownItem) return baseManager.openEdit(knownItem);
      return baseManager.openEditById(id);
    },
    openModal: async () => (
      baseManager.isCreating ? true : baseManager.openModal()
    ),
    closeModal: async () => {
      isClosingFromHistoryRef.current = true;
      try {
        return baseManager.isOpen ? await baseManager.closeModal() : true;
      } finally {
        isClosingFromHistoryRef.current = false;
      }
    },
  }), [baseManager]);

  const requestedMode = entityNavigation.navigation.mode;
  const mode = requestedMode === 'edit' && !canEdit && !baseManager.isEditing ? 'view'
    : requestedMode === 'create' && !canCreate && !baseManager.isCreating ? null : requestedMode;
  useModalSelection({
    manager: historySelectionManager,
    id: entityNavigation.navigation.id,
    mode,
    ready,
    closeWhenUnselected: true,
    onRejected: restoreCurrentSelection,
  });

  const openView = useCallback(async (item: T) => {
    const id = resolveItemId(item);
    if (id === null || id === '') return false;
    knownItemsRef.current.set(String(id), item);
    const opened = await baseManager.openView(item);
    if (opened) entityNavigation.selectEntity(id, 'view');
    return opened;
  }, [baseManager, entityNavigation, resolveItemId]);

  const openEdit = useCallback(async (item: T) => {
    if (!canEdit) return false;
    const id = resolveItemId(item);
    if (id === null || id === '') return false;
    knownItemsRef.current.set(String(id), item);
    const opened = await baseManager.openEdit(item);
    if (opened) entityNavigation.selectEntity(id, 'edit');
    return opened;
  }, [baseManager, canEdit, entityNavigation, resolveItemId]);

  const openViewById = useCallback(async (id: EntityId) => {
    const opened = await historySelectionManager.openViewById(id);
    if (opened) entityNavigation.selectEntity(String(id), 'view');
    return opened;
  }, [entityNavigation, historySelectionManager]);

  const openEditById = useCallback(async (id: EntityId) => {
    if (!canEdit) return false;
    const opened = await historySelectionManager.openEditById(id);
    if (opened) entityNavigation.selectEntity(String(id), 'edit');
    return opened;
  }, [canEdit, entityNavigation, historySelectionManager]);

  const openModal = useCallback(async () => {
    if (!canCreate) return false;
    const opened = await baseManager.openModal();
    if (opened) entityNavigation.selectCreate();
    return opened;
  }, [baseManager, canCreate, entityNavigation]);

  const closeModal = useCallback(async (force = false) => {
    const closed = await baseManager.closeModal(force);
    if (closed) {
      closedRef.current = true;
      entityNavigation.clearSelection();
    }
    return closed;
  }, [baseManager, entityNavigation]);

  const closeModalReplacing = useCallback(async (force = false) => {
    const closed = await baseManager.closeModal(force);
    if (closed) {
      closedRef.current = true;
      entityNavigation.replaceSelection(null, null);
    }
    return closed;
  }, [baseManager, entityNavigation]);

  const currentManagerRef = useRef(baseManager);
  currentManagerRef.current = baseManager;
  const currentNavigationRef = useRef(entityNavigation);
  currentNavigationRef.current = entityNavigation;
  const closedRef = useRef(!baseManager.isOpen);
  closedRef.current = !baseManager.isOpen;
  const setIsEditing = useCallback((editing: boolean) => {
    if (editing && !canEdit) return;
    const current = currentManagerRef.current;
    if (closedRef.current || current.isCreating || current.selectedId !== baseManager.selectedId) return;
    current.setIsEditing(editing);
    if (isClosingFromHistoryRef.current) return;
    if (current.selectedId === null) return;
    if (String(currentNavigationRef.current.navigation.id) !== String(current.selectedId)) return;
    currentNavigationRef.current.replaceSelection(
      String(current.selectedId),
      editing ? 'edit' : 'view',
    );
  }, [baseManager, canEdit, entityNavigation]);

  const manager = useMemo(() => ({
    ...baseManager,
    openView,
    openEdit,
    handleEdit: openEdit,
    openViewById,
    openEditById,
    openModal,
    closeModal,
    closeModalReplacing,
    setIsEditing,
  }), [
    baseManager,
    closeModal,
    closeModalReplacing,
    openEdit,
    openEditById,
    openModal,
    openView,
    openViewById,
    setIsEditing,
  ]);

  return {
    manager,
    navigation: entityNavigation.navigation,
  };
}

export default useAgileModalManager;
