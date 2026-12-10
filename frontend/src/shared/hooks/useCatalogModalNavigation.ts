import { useCallback, useMemo, useRef } from 'react';
import type { EntityId } from '@/shared/entityId';
import type { SplitLayoutManager } from '@/shared/ui/SplitLayout/types';
import {
  useCatalogEntityNavigation,
  type CatalogEntityNavigationKey,
} from './useCatalogEntityNavigation';
import { useModalSelection } from './useModalSelection';

interface CatalogModalManager<T> extends SplitLayoutManager<T> {
  selectedId: EntityId | null;
  isEditing: boolean;
  openViewById: (id: EntityId) => Promise<boolean>;
  openEditById: (id: EntityId) => Promise<boolean>;
  setIsEditing: (isEditing: boolean) => void;
}

type SelectionManager = Pick<
  CatalogModalManager<never>,
  'openViewById' | 'openEditById'
> & {
  closeModal?: () => Promise<unknown>;
};

type CatalogEntityNavigation = ReturnType<typeof useCatalogEntityNavigation>;

export interface CatalogModalCoordinatorOptions {
  selectionManager?: SelectionManager;
  id?: EntityId | null;
  mode?: 'view' | 'edit' | null;
  ready?: boolean;
  canRequestEdit?: boolean;
}

export function useCatalogModalCoordinator<T extends { id: EntityId }>(
  entityNavigation: CatalogEntityNavigation,
  manager: CatalogModalManager<T>,
  options: CatalogModalCoordinatorOptions = {},
) {
  const {
    navigation,
    replaceSelection,
    clearSelection,
  } = entityNavigation;
  const currentManagerRef = useRef(manager);
  currentManagerRef.current = manager;
  const currentNavigationRef = useRef(entityNavigation);
  currentNavigationRef.current = entityNavigation;
  const canRequestEdit = useRef(options.canRequestEdit !== false);
  canRequestEdit.current = options.canRequestEdit !== false;
  const selectionManager = useMemo<SelectionManager>(() => ({
    openViewById: options.selectionManager?.openViewById ?? manager.openViewById,
    openEditById: options.selectionManager?.openEditById ?? manager.openEditById,
    closeModal: options.selectionManager?.closeModal
      ? () => options.selectionManager!.closeModal!()
      : async () => manager.closeModal(),
  }), [manager, options.selectionManager]);
  const currentSelectionManagerRef = useRef(selectionManager);
  currentSelectionManagerRef.current = selectionManager;
  const isClosingFromNavigationRef = useRef(false);
  const closeFromNavigation = useCallback(async () => {
    isClosingFromNavigationRef.current = true;
    try {
      return await selectionManager.closeModal?.();
    } finally {
      isClosingFromNavigationRef.current = false;
    }
  }, [selectionManager]);

  useModalSelection({
    manager: {
      isOpen: manager.isOpen,
      openViewById: selectionManager.openViewById,
      openEditById: selectionManager.openEditById,
      closeModal: closeFromNavigation,
    },
    id: options.id === undefined ? navigation.id : options.id,
    mode: options.mode === undefined ? navigation.mode : options.mode,
    ready: options.ready,
    closeWhenUnselected: true,
    onRejected: () => {
      if (manager.selectedId === null) {
        clearSelection();
        return;
      }
      replaceSelection(
        String(manager.selectedId),
        manager.isEditing ? 'edit' : 'view',
      );
    },
  });

  const setEditing = useCallback((isEditing: boolean) => {
    if (isEditing && !canRequestEdit.current) return;
    const current = currentManagerRef.current;
    if (!current.isOpen || current.isCreating || current.selectedId !== manager.selectedId) return;
    const selectedId = current.selectedId;
    if (selectedId === null) return;
    current.setIsEditing(isEditing);
    if (isClosingFromNavigationRef.current) return;
    // El formulario que se descarta no puede reemplazar la ficha de destino.
    if (String(currentNavigationRef.current.navigation.id) !== String(selectedId)) return;
    currentNavigationRef.current.replaceSelection(String(selectedId), isEditing ? 'edit' : 'view');
  }, [manager.selectedId]);

  const closeModal = useCallback(async (force = false) => {
    const closed = await manager.closeModal?.(force);
    if (closed !== false) clearSelection();
    return closed !== false;
  }, [clearSelection, manager]);

  const openSelection = useCallback(async (
    id: EntityId,
    mode: 'view' | 'edit',
  ) => {
    if (mode === 'edit' && !canRequestEdit.current) return false;
    const current = currentManagerRef.current;
    const route = currentNavigationRef.current;
    const keepsClosedSelection = !current.isOpen
      && route.navigation.id !== null
      && String(route.navigation.id) === String(id)
      && route.navigation.mode === mode;

    // Una operación gobernada puede cerrar la superficie antes de que la
    // entrada de navegación pierda su selección. Volver a escribir el mismo
    // ID no produce una transición y, por lo tanto, no vuelve a ejecutar
    // useModalSelection. Reabrir el manager en ese caso conserva la entrada
    // existente y permite seleccionar inmediatamente la misma fila.
    if (keepsClosedSelection) {
      return mode === 'edit'
        ? currentSelectionManagerRef.current.openEditById(id)
        : currentSelectionManagerRef.current.openViewById(id);
    }

    route.selectEntity(String(id), mode);
    return true;
  }, []);

  const navigationManager = useMemo<CatalogModalManager<T>>(() => ({
    ...manager,
    openView: async (item: T) => {
      return openSelection(item.id, 'view');
    },
    openEdit: async (item: T) => {
      return openSelection(item.id, 'edit');
    },
    handleEdit: async (item: T) => {
      return openSelection(item.id, 'edit');
    },
    closeModal,
  }), [closeModal, manager, openSelection]);

  return {
    manager: navigationManager,
    selectEntity: openSelection,
    setEditing,
    closeModal,
  } as const;
}

/**
 * Coordina un catálogo navegable con su modal controlado.
 *
 * Contrato de historial:
 * - la primera apertura crea una única entrada hija;
 * - cambiar de entidad o de view/edit reemplaza esa entrada;
 * - Back la elimina y cierra el modal; Forward la restaura;
 * - el modo visual cambia en la misma interacción, sin un frame intermedio.
 */
export function useCatalogModalNavigation<T extends { id: EntityId }>(
  idKey: CatalogEntityNavigationKey,
  manager: CatalogModalManager<T>,
  canRequestEdit = true,
) {
  const entityNavigation = useCatalogEntityNavigation(idKey);
  const id = entityNavigation.navigation.id;
  const mode = entityNavigation.navigation.mode;
  const keepsCurrentDraft = manager.isEditing && id !== null && String(manager.selectedId) === String(id);
  const coordinator = useCatalogModalCoordinator(entityNavigation, manager, {
    mode: mode === 'edit' && !canRequestEdit && !keepsCurrentDraft ? 'view' : mode,
    canRequestEdit,
  });
  return { ...entityNavigation, ...coordinator } as const;
}
