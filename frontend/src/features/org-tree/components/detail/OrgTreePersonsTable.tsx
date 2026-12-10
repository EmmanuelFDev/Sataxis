import { useCallback, useContext, useEffect, useMemo, useRef } from 'react';
import { usePersonsQuery } from '@/features/persons/hooks/usePersonsQuery';
import { useGovernedPersonQuery } from '@/features/persons/hooks/useGovernedPersonQuery';
import { PersonEditDetail } from '@/features/persons/form/components/PersonEdit';
import { usePersonPermissions } from '@/features/persons/domain/usePersonPermissions';
import { PersonsTable, type PersonsTableActions } from '@/features/persons/shared/PersonsTable';
import type { Person } from '@/features/persons/domain/types/personTypes';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { UnsavedChangesNavigationContext } from '@/shared/hooks/UnsavedChangesNavigationContext';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { DetailPanelError } from '@/shared/ui/SplitLayout/DetailPanelError';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import type { OrgTreeNode } from '../../domain/orgTreeTypes';
import { orgTreePersonContextChanges } from '../../domain/orgTreePersonNavigation';
import { useOrgTreePersonSelection } from '../../hooks/useOrgTreePersonSelection';

export interface OrgTreePersonsTableProps {
  node: OrgTreeNode;
  includeDescendants?: boolean;
  onTotalChange: (value: { nodeKey: string; total: number }) => void;
}

export function OrgTreePersonsTable({ node, includeDescendants = true, onTotalChange }: OrgTreePersonsTableProps) {
  const { edit: canEdit } = usePersonPermissions();
  const modalManager = useModalManager<Person>();
  const selection = useOrgTreePersonSelection(node.key);
  const currentSelection = useRef({ manager: modalManager, selection });
  currentSelection.current = { manager: modalManager, selection };
  const selectedPersonQuery = useGovernedPersonQuery(modalManager.selectedId);
  const { notifyError } = useToastNotification();
  const navigationGuard = useContext(UnsavedChangesNavigationContext);
  const contextualGuard = useMemo(() => navigationGuard && ({
    ...navigationGuard,
    shouldBlockStateChange: orgTreePersonContextChanges,
    preventExitWhileSaving: true,
  }), [navigationGuard]);
  const personsQuery = usePersonsQuery({
    organizationScope: { type: node.sourceType, id: node.id, includeDescendants },
  });
  const restoreSelection = useCallback(() => {
    if (modalManager.selectedId === null) selection.clearSelection(true);
    else selection.selectPerson(modalManager.selectedId, modalManager.isEditing ? 'edit' : 'view', true);
  }, [modalManager.selectedId, modalManager.isEditing, selection.clearSelection, selection.selectPerson]);
  useModalSelection({
    manager: modalManager,
    id: selection.id,
    mode: selection.mode === 'edit' && !canEdit && !modalManager.isEditing ? 'view' : selection.mode,
    closeWhenUnselected: true,
    onRejected: restoreSelection,
  });
  const reportedError = useRef('');
  useEffect(() => {
    const missing = selectedPersonQuery.isSuccess && !selectedPersonQuery.data;
    if (!selection.id || (!missing && !selectedPersonQuery.isError)) return;
    const errorKey = `${selection.id}:${selectedPersonQuery.dataUpdatedAt}:${selectedPersonQuery.errorUpdatedAt}`;
    if (reportedError.current !== errorKey) {
      reportedError.current = errorKey;
      notifyError(modalManager.selectedId === null
        ? 'No se pudo cargar la identidad. Es posible que haya sido eliminada.'
        : 'No se pudo cargar la identidad. Se conservó la ficha y cualquier cambio sin guardar.');
    }
    if (modalManager.selectedId !== selection.id) restoreSelection();
  }, [selection.id, modalManager.selectedId, selectedPersonQuery.data, selectedPersonQuery.isSuccess,
    selectedPersonQuery.isError, selectedPersonQuery.dataUpdatedAt, selectedPersonQuery.errorUpdatedAt,
    notifyError, restoreSelection]);
  useEffect(() => {
    if (selectedPersonQuery.data && selectedPersonQuery.data.id === modalManager.selectedId) {
      modalManager.setSelectedItem(selectedPersonQuery.data);
    }
  }, [modalManager.selectedId, modalManager.setSelectedItem, selectedPersonQuery.data]);

  const closePerson = useCallback(async (force = false) => {
    const closed = await modalManager.closeModal(force);
    if (closed) selection.clearSelection();
    return closed;
  }, [modalManager.closeModal, selection.clearSelection]);
  const openPerson = useCallback((person: Person, mode: 'view' | 'edit' = 'view') => {
    const current = currentSelection.current;
    if (!current.manager.isOpen && current.selection.id === person.id && current.selection.mode === mode) {
      void (mode === 'edit' ? current.manager.openEditById(person.id) : current.manager.openViewById(person.id));
      return;
    }
    current.selection.selectPerson(person.id, mode);
  }, []);
  const navigationManager = useMemo(() => ({
    ...modalManager,
    openView: async (person: Person) => { openPerson(person); return true; },
    openEdit: async (person: Person) => { openPerson(person, 'edit'); return true; },
    handleEdit: async (person: Person) => { openPerson(person, 'edit'); return true; },
    closeModal: closePerson,
  }), [closePerson, modalManager, openPerson]);
  const tableActions = useMemo<PersonsTableActions>(() => ({
    onView: (person) => openPerson(person),
    onEdit: canEdit ? (person) => openPerson(person, 'edit') : undefined,
  }), [canEdit, openPerson]);

  useEffect(() => {
    if (!personsQuery.loading && !personsQuery.error) {
      onTotalChange({ nodeKey: includeDescendants ? node.key : `${node.key}:direct`, total: personsQuery.total });
    }
  }, [node.key, includeDescendants, onTotalChange, personsQuery.loading, personsQuery.error, personsQuery.total]);
  useEffect(() => {
    if (personsQuery.error && modalManager.selectedId !== null) {
      notifyError('No se pudo actualizar el listado de Identidades. Se conservó la ficha y cualquier cambio sin guardar.');
    }
  }, [personsQuery.error, modalManager.selectedId, notifyError]);

  if (personsQuery.error && modalManager.selectedId === null) {
    return (
      <DetailPanelError message={
        <>
          No se pudo consultar las Identidades de la unidad organizativa.
          <RefreshButton onRefresh={personsQuery.refresh} loading={personsQuery.loading} />
        </>
      } />
    );
  }

  return (
    <UnsavedChangesNavigationContext.Provider value={contextualGuard}>
      <PersonsTable
        listQuery={personsQuery}
        actions={tableActions}
        columnLayout="embedded"
        manager={navigationManager}
        onSelect={(person) => { if (person) openPerson(person); }}
        onRowClick={(person) => {
          openPerson(person);
          return false;
        }}
        editSlot={(person) => {
          const targetId = modalManager.selectedId ?? person.id;
          return (
            <PersonEditDetail
              key={targetId}
              id={targetId}
              query={selectedPersonQuery}
              isEditing={modalManager.isEditing}
              preserveEditingModeOnClose
              onIsEditingChange={(editing) => {
                if (editing === modalManager.isEditing) return;
                modalManager.setIsEditing(editing);
                if (selection.id === targetId) {
                  selection.selectPerson(targetId, editing ? 'edit' : 'view', true);
                }
              }}
            />
          );
        }}
      />
    </UnsavedChangesNavigationContext.Provider>
  );
}
