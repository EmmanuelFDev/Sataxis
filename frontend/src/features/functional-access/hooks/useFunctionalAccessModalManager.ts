import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { EntityId } from '@/shared/entityId';
import { ApiError } from '@/services/api';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import {
  useModalManager,
  type ModalContentMode,
} from '@/shared/ui/SplitLayout/useModalManager';
import {
  useFunctionalAccessNavigation,
  type FunctionalAccessNavigationKey,
} from './useFunctionalAccessNavigation';

interface FunctionalAccessModalManagerOptions<T> {
  navigationEnabled?: boolean;
  initialContent?: ModalContentMode;
  initialId?: EntityId | null;
  onClose?: () => void;
  resolveItem?: (id: EntityId) => Promise<T | null>;
  canEdit?: boolean;
  canCreate?: boolean;
}

function itemId(item: unknown): string | null {
  if (!item || typeof item !== 'object') return null;
  const id = (item as Record<string, unknown>).id;
  return id === null || id === undefined || id === '' ? null : String(id);
}

export function useFunctionalAccessModalManager<T>(
  navigationKey: FunctionalAccessNavigationKey,
  {
    navigationEnabled = true,
    initialContent = 'none',
    initialId = null,
    onClose,
    resolveItem,
    canEdit = true,
    canCreate = true,
  }: FunctionalAccessModalManagerOptions<T> = {},
) {
  const baseManager = useModalManager<T>(initialContent, null, initialId);
  const currentManagerRef = useRef(baseManager);
  currentManagerRef.current = baseManager;
  const closedRef = useRef(!baseManager.isOpen);
  closedRef.current = !baseManager.isOpen;
  const pendingSelectionRef = useRef<{ id: string | null; mode: 'view' | 'edit' | 'create' } | null>(null);
  const isClosingFromHistoryRef = useRef(false);
  const entityNavigation = useFunctionalAccessNavigation(navigationKey, {
    enabled: navigationEnabled,
  });
  const currentNavigationRef = useRef(entityNavigation);
  currentNavigationRef.current = entityNavigation;
  const knownItemsRef = useRef(new Map<string, T>());
  const [, refreshResolvedItem] = useState(0);
  const selectedId = entityNavigation.navigation.id === null
    ? null
    : String(entityNavigation.navigation.id);
  const selectedItemIsAvailable = selectedId === null
    || knownItemsRef.current.has(selectedId);

  useEffect(() => {
    const pending = pendingSelectionRef.current;
    if (pending && pending.id === selectedId && pending.mode === entityNavigation.navigation.mode)
      pendingSelectionRef.current = null;
  }, [entityNavigation.navigation.mode, selectedId]);

  const restoreCurrentSelection = useCallback(() => {
    if (!navigationEnabled) return;
    if (baseManager.isCreating) {
      entityNavigation.replaceSelection(null, 'create');
    } else if (baseManager.selectedId !== null) {
      entityNavigation.replaceSelection(
        String(baseManager.selectedId),
        baseManager.isEditing ? 'edit' : 'view',
      );
    } else {
      entityNavigation.clearSelection();
    }
  }, [baseManager.isCreating, baseManager.isEditing, baseManager.selectedId, entityNavigation, navigationEnabled]);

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
    openModal: async () => baseManager.isCreating || canCreate && baseManager.openModal(),
    // Un cierre anterior del historial no debe cancelar una apertura local nueva.
    closeModal: async () => {
      if (pendingSelectionRef.current) return true;
      isClosingFromHistoryRef.current = true;
      try {
        return currentManagerRef.current.isOpen
          ? await currentManagerRef.current.closeModal()
          : true;
      } finally {
        isClosingFromHistoryRef.current = false;
      }
    },
  }), [baseManager, canCreate]);

  useModalSelection({
    manager: historySelectionManager,
    id: navigationEnabled ? entityNavigation.navigation.id : null,
    mode: navigationEnabled ? entityNavigation.navigation.mode === 'edit' && !canEdit && !baseManager.isEditing
      ? 'view' : entityNavigation.navigation.mode : null,
    ready: !navigationEnabled || selectedItemIsAvailable,
    closeWhenUnselected: navigationEnabled,
    onRejected: restoreCurrentSelection,
  });

  useEffect(() => {
    if (
      !navigationEnabled
      || selectedId === null
      || selectedItemIsAvailable
      || !resolveItem
    ) return;

    let active = true;
    void resolveItem(selectedId).then((item) => {
      if (!active) return;
      if (item) {
        knownItemsRef.current.set(selectedId, item);
        refreshResolvedItem((value) => value + 1);
        return;
      }
      void baseManager.closeModal(true);
      entityNavigation.replaceSelection(null, null);
    }).catch((error: unknown) => {
      if (!active) return;
      if (error instanceof ApiError && error.status === 404) {
        void baseManager.closeModal(true);
        entityNavigation.replaceSelection(null, null);
      }
    });

    return () => {
      active = false;
    };
  }, [
    baseManager.closeModal,
    entityNavigation.replaceSelection,
    navigationEnabled,
    resolveItem,
    selectedId,
    selectedItemIsAvailable,
  ]);

  const openSelection = useCallback(async (
    id: string | null,
    mode: 'view' | 'edit' | 'create',
    open: () => Promise<boolean>,
  ) => {
    pendingSelectionRef.current = { id, mode };
    const opened = await open();
    if (!opened || !navigationEnabled) pendingSelectionRef.current = null;
    if (opened && navigationEnabled) {
      if (selectedId === id && entityNavigation.navigation.mode === mode)
        pendingSelectionRef.current = null;
      if (mode === 'create') entityNavigation.selectCreate();
      else if (id) entityNavigation.selectEntity(id, mode);
    }
    return opened;
  }, [entityNavigation, navigationEnabled, selectedId]);

  const openView = useCallback(async (item: T) => {
    const id = itemId(item);
    if (!id) return false;
    knownItemsRef.current.set(id, item);
    return openSelection(id, 'view', () => baseManager.openView(item));
  }, [baseManager, openSelection]);

  const openEdit = useCallback(async (item: T) => {
    if (!canEdit) return openView(item);
    const id = itemId(item);
    if (!id) return false;
    knownItemsRef.current.set(id, item);
    return openSelection(id, 'edit', () => baseManager.openEdit(item));
  }, [baseManager, canEdit, openSelection, openView]);

  const openViewById = useCallback(async (id: EntityId) => {
    return openSelection(String(id), 'view', () => historySelectionManager.openViewById(id));
  }, [historySelectionManager, openSelection]);

  const openEditById = useCallback(async (id: EntityId) => {
    if (!canEdit) return openViewById(id);
    return openSelection(String(id), 'edit', () => historySelectionManager.openEditById(id));
  }, [canEdit, historySelectionManager, openSelection, openViewById]);

  const openModal = useCallback(async () => {
    return canCreate && openSelection(null, 'create', baseManager.openModal);
  }, [baseManager, canCreate, openSelection]);

  const closeModal = useCallback(async (force = false) => {
    const closed = await baseManager.closeModal(force);
    if (!closed) return false;
    closedRef.current = true;
    if (navigationEnabled) entityNavigation.clearSelection();
    onClose?.();
    return true;
  }, [baseManager, entityNavigation, navigationEnabled, onClose]);

  const closeModalReplacing = useCallback(async (force = false) => {
    const closed = await baseManager.closeModal(force);
    if (!closed) return false;
    closedRef.current = true;
    if (navigationEnabled) entityNavigation.replaceSelection(null, null);
    onClose?.();
    return true;
  }, [baseManager, entityNavigation, navigationEnabled, onClose]);

  const setIsEditing = useCallback((editing: boolean) => {
    const current = currentManagerRef.current;
    // El panel puede terminar su guardado después de cerrar o cambiar de ficha.
    if (closedRef.current || current.isCreating || current.selectedId !== baseManager.selectedId) return;
    current.setIsEditing(editing);
    if (isClosingFromHistoryRef.current) return;
    if (!navigationEnabled || current.selectedId === null) return;
    if (String(currentNavigationRef.current.navigation.id) !== String(current.selectedId)) return;
    currentNavigationRef.current.replaceSelection(
      String(current.selectedId),
      editing ? 'edit' : 'view',
    );
  }, [baseManager, entityNavigation, navigationEnabled]);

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
  }), [baseManager, closeModal, closeModalReplacing, openEdit, openEditById, openModal, openView, openViewById, setIsEditing]);

  return { manager, navigation: entityNavigation.navigation };
}

export default useFunctionalAccessModalManager;
