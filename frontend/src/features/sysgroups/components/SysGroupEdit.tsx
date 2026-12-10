import { useResourcePermission } from '@/features/auth/AuthContext';
import type { EntityId } from '@/shared/entityId';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { useSysGroupForm } from '../hooks/useSysGroupForm';
import { useSysGroupFormDependencies } from '../hooks/useSysGroupFormDependencies';
import { useSysGroupQuery } from '../hooks/useSysGroupQuery';
import type { SysGroup, SysGroupFormDependencies } from '../sysGroupTypes';
import { SysGroupForm } from './SysGroupForm';

export function SysGroupEdit({
  id,
  isEditing,
  onIsEditingChange,
  onSaved,
  onDelete,
  isDeleting = false,
}: {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onSaved: (item: SysGroup) => void | Promise<void>;
  onDelete?: (item: SysGroup) => void | Promise<void>;
  isDeleting?: boolean;
}) {
  const query = useSysGroupQuery(id);
  const fresh = useFreshDetailForEdit(String(id), query);
  const dependencies = useSysGroupFormDependencies(fresh.item);
  if (fresh.isLoading || (!fresh.item && !fresh.isError) || dependencies.isLoading) {
    return <EditableDetailPanel item={null} isLoading>{() => null}</EditableDetailPanel>;
  }
  if (!fresh.item || fresh.isError || !dependencies.data) {
    return (
      <EditableDetailPanel item={null} isError errorMessage="No se pudo cargar el grupo y sus roles. Es posible que haya sido eliminado.">
        {() => null}
      </EditableDetailPanel>
    );
  }
  return (
    <LoadedSysGroupEdit
      item={fresh.item}
      beginEdit={fresh.beginEdit}
      dependencies={dependencies.data}
      isEditing={isEditing}
      onIsEditingChange={onIsEditingChange}
      onSaved={onSaved}
      onDelete={onDelete}
      isDeleting={isDeleting}
    />
  );
}

function LoadedSysGroupEdit({ item, beginEdit, dependencies, isEditing, onIsEditingChange, onSaved, onDelete, isDeleting }: {
  item: SysGroup;
  beginEdit: (prepare: (item: SysGroup) => void, setEditing: (value: boolean) => void, blocked: (item: SysGroup) => boolean) => Promise<boolean>;
  dependencies: SysGroupFormDependencies;
  isEditing?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onSaved: (item: SysGroup) => void | Promise<void>;
  onDelete?: (item: SysGroup) => void | Promise<void>;
  isDeleting: boolean;
}) {
  const canAttributes = useResourcePermission('SysGroup.UpdateAttributes');
  const canGroupRoles = useResourcePermission('SysGroup.UpdateSystemRoles');
  const canAssignments = useResourcePermission('SysUser.UpdateSystemAssignments');
  const canEdit = canAttributes || canGroupRoles || canAssignments;
  const form = useSysGroupForm({ mode: 'edit', item, dependencies, isEditing, canEdit, onIsEditingChange, onSaved });
  const blocked = (current: SysGroup) => current.deletionPending || (current.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  useFreshExternalEdit(beginEdit, form.prepareEditing, blocked);
  const governedPending = item.deletionPending
    || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  const editState = useGovernedEditState({
    operations: item.governedOperations ?? [],
    isEditing: form.isEditing,
    onEditingChange: form.setIsEditing,
    additionallyBlocked: item.deletionPending,
  });
  const deleteBlocked = item.isSystemGroup || governedPending || isDeleting;

  return (
    <EditableDetailPanel
      item={item}
      isEditing={editState.isEditing}
      canEdit={canEdit}
      editDisabled={editState.isBlocked}
      canSave={!editState.isBlocked}
      editTooltip={editState.isBlocked ? 'Edición bloqueada por una operación pendiente' : undefined}
      onIsEditingChange={value => {
        if (value && !editState.isEditing) void beginEdit(form.prepareEditing, editState.setEditing, blocked);
        else editState.setEditing(value);
      }}
      isSaving={form.isSaving}
      onSave={() => editState.guard(form.handleSave)}
      onCancel={form.handleCancel}
      onDelete={onDelete}
      canDelete={!deleteBlocked}
      deleteTooltip={item.isSystemGroup
        ? 'Los grupos del sistema no se pueden eliminar'
        : isDeleting
          ? 'Eliminación en curso'
          : governedPending
            ? 'Eliminación bloqueada por una operación pendiente'
            : undefined}
      fillAvailableHeight
    >
      {({ isEditing: activeEditing }) => (
        <SysGroupForm
          form={form}
          dependencies={dependencies}
          item={item}
          disabled={!activeEditing || !canEdit || editState.isBlocked}
        />
      )}
    </EditableDetailPanel>
  );
}
