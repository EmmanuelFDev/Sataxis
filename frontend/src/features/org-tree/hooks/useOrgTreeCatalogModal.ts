import { useCallback, useContext, useEffect, useMemo, useRef } from 'react';
import { useQuery } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { UnsavedChangesNavigationContext } from '@/shared/hooks/UnsavedChangesNavigationContext';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { orgTreeCatalogContextChanges, useOrgTreeEntitySelection, type OrgTreeEntityKind } from './useOrgTreeEntitySelection';
import type { OrgTreeNode } from '../domain/orgTreeTypes';

interface OrgTreeCatalogModalOptions<Row extends { id: EntityId }> {
  node: OrgTreeNode;
  kind: OrgTreeEntityKind;
  itemKey: (id: EntityId) => readonly unknown[];
  loadItem: (id: EntityId, rowKey: string | null | undefined, source: string | null | undefined, signal?: AbortSignal) => Promise<Row | undefined>;
  getRowKey: (row: Row) => string;
  getSource?: (row: Row) => string | undefined;
  canEdit?: boolean;
}

export function useOrgTreeCatalogModal<Row extends { id: EntityId }>({
  node, kind, itemKey, loadItem, getRowKey, getSource, canEdit = true,
}: OrgTreeCatalogModalOptions<Row>) {
  const modalManager = useModalManager<Row>();
  const selection = useOrgTreeEntitySelection(node.key, kind);
  const guard = useContext(UnsavedChangesNavigationContext);
  const contextualGuard = useMemo(() => guard && ({ ...guard,
    shouldBlockStateChange: orgTreeCatalogContextChanges, preventExitWhileSaving: true,
  }), [guard]);
  const selectedQuery = useQuery({
    queryKey: [...itemKey(selection.id ?? ''), 'organization-scope', node.sourceType, node.id, selection.rowKey, selection.source],
    queryFn: async ({ signal }) => selection.id ? (await loadItem(selection.id, selection.rowKey, selection.source, signal)) ?? null : null,
    enabled: selection.id !== null,
  });
  const selectedRef = useRef(selectedQuery.data);
  selectedRef.current = selectedQuery.data;
  const openRow = useCallback((row: Row, mode: 'view' | 'edit' = 'view', replace = false) => {
    selection.selectEntity(row.id, mode, replace, getRowKey(row), getSource?.(row));
  }, [getRowKey, getSource, selection.selectEntity]);
  const restore = useCallback(() => {
    if (modalManager.selectedItem) openRow(modalManager.selectedItem, modalManager.isEditing ? 'edit' : 'view', true);
    else selection.clearSelection(true);
  }, [modalManager.isEditing, modalManager.selectedItem, openRow, selection.clearSelection]);
  const selectionManager = useMemo(() => ({
    isOpen: modalManager.isOpen,
    openViewById: async (id: EntityId) => selectedRef.current?.id === id ? modalManager.openView(selectedRef.current) : false,
    openEditById: async (id: EntityId) => selectedRef.current?.id === id ? modalManager.openEdit(selectedRef.current) : false,
    closeModal: modalManager.closeModal,
  }), [modalManager.closeModal, modalManager.openEdit, modalManager.openView]);
  const mode = selection.mode === 'edit' && !canEdit && !modalManager.isEditing ? 'view' : selection.mode;
  useModalSelection({ manager: selectionManager, id: selection.id, mode,
    closeWhenUnselected: true, ready: !selection.id || (selectedQuery.isSuccess && Boolean(selectedQuery.data)), onRejected: restore });
  const { notifyError } = useToastNotification();
  const reportedError = useRef('');
  useEffect(() => {
    if (!selection.id || (!selectedQuery.isError && !(selectedQuery.isSuccess && !selectedQuery.data))) return;
    const key = `${selection.id}:${selectedQuery.dataUpdatedAt}:${selectedQuery.errorUpdatedAt}`;
    if (reportedError.current !== key) {
      reportedError.current = key;
      notifyError('No se pudo cargar la ficha dentro del alcance seleccionado. Se conservaron los cambios sin guardar.');
    }
    if (modalManager.selectedId !== selection.id) restore();
  }, [selection.id, selectedQuery.data, selectedQuery.isError, selectedQuery.isSuccess,
    selectedQuery.dataUpdatedAt, selectedQuery.errorUpdatedAt, modalManager.selectedId, notifyError, restore]);
  useEffect(() => {
    if (selectedQuery.data?.id === modalManager.selectedId) modalManager.setSelectedItem(selectedQuery.data);
  }, [modalManager.selectedId, modalManager.setSelectedItem, selectedQuery.data]);
  const close = useCallback(async (force = false) => {
    const closed = await modalManager.closeModal(force);
    if (closed) selection.clearSelection();
    return closed;
  }, [modalManager.closeModal, selection.clearSelection]);
  const manager = useMemo(() => ({ ...modalManager,
    openView: async (row: Row) => { openRow(row); return true; },
    openEdit: async (row: Row) => { openRow(row, 'edit'); return true; },
    handleEdit: async (row: Row) => { openRow(row, 'edit'); return true; },
    closeModal: close,
  }), [close, modalManager, openRow]);
  const setEditing = useCallback((editing: boolean) => {
    if (!modalManager.isOpen || editing === modalManager.isEditing) return;
    modalManager.setIsEditing(editing);
    if (modalManager.selectedItem && selection.id === modalManager.selectedItem.id)
      openRow(modalManager.selectedItem, editing ? 'edit' : 'view', true);
  }, [modalManager.isOpen, modalManager.isEditing, modalManager.selectedItem, modalManager.setIsEditing, openRow, selection.id]);
  return { manager, openRow, setEditing, contextualGuard };
}
