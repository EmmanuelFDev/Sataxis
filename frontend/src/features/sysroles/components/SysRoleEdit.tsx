import { useResourcePermission } from '@/features/auth/AuthContext';
import type { EntityId } from '@/shared/entityId';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { useSysRoleForm } from '../hooks/useSysRoleForm';
import { useSysRoleQuery } from '../hooks/useSysRoleQuery';
import type { SysRoleRow } from '../sysRolesModel';
import { SysRoleForm } from './SysRoleForm';

export function SysRoleEdit({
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
  onSaved: (item: SysRoleRow) => void | Promise<void>;
  onDelete?: (item: SysRoleRow) => void | Promise<void>;
  isDeleting?: boolean;
}) {
  const query = useSysRoleQuery(id);
  const fresh = useFreshDetailForEdit(String(id), query);
  if (fresh.isLoading || (!fresh.item && !fresh.isError)) return <EditableDetailPanel item={null} isLoading>{() => null}</EditableDetailPanel>;
  if (!fresh.item || fresh.isError) {
    return <EditableDetailPanel item={null} isError errorMessage="No se pudo cargar el rol. Es posible que haya sido eliminado.">{() => null}</EditableDetailPanel>;
  }
  return <LoadedSysRoleEdit item={fresh.item} beginEdit={fresh.beginEdit} isEditing={isEditing} onIsEditingChange={onIsEditingChange} onSaved={onSaved} onDelete={onDelete} isDeleting={isDeleting} />;
}

function LoadedSysRoleEdit({ item, beginEdit, isEditing, onIsEditingChange, onSaved, onDelete, isDeleting }: {
  item: SysRoleRow;
  beginEdit: (prepare: (item: SysRoleRow) => void, setEditing: (value: boolean) => void, blocked: (item: SysRoleRow) => boolean) => Promise<boolean>;
  isEditing?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onSaved: (item: SysRoleRow) => void | Promise<void>;
  onDelete?: (item: SysRoleRow) => void | Promise<void>;
  isDeleting: boolean;
}) {
  const canAttributes = useResourcePermission('SysRole.UpdateAttributes');
  const canPermissions = useResourcePermission('SysRole.UpdateSystemPermissions');
  const canAssignments = useResourcePermission('SysUser.UpdateSystemAssignments');
  const canGroupRoles = useResourcePermission('SysGroup.UpdateSystemRoles');
  const canEdit = canAttributes || canPermissions || canAssignments || canGroupRoles;
  const form = useSysRoleForm({ mode: 'edit', item, isEditing, canEdit, onIsEditingChange, onSaved });
  const blocked = (current: SysRoleRow) => current.deletionPending || (current.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  useFreshExternalEdit(beginEdit, form.prepareEditing, blocked);
  const governedPending = item.deletionPending || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  const editState = useGovernedEditState({
    operations: item.governedOperations ?? [],
    isEditing: form.isEditing,
    onEditingChange: form.setIsEditing,
    additionallyBlocked: item.deletionPending,
  });
  const deleteBlocked = item.isSystemRole || governedPending || isDeleting;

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
      deleteTooltip={item.isSystemRole
        ? 'Los roles del sistema no se pueden eliminar'
        : isDeleting
          ? 'Eliminación en curso'
          : governedPending
            ? 'Eliminación bloqueada por una operación pendiente'
            : undefined}
      fillAvailableHeight
    >
      {({ isEditing: activeEditing }) => <SysRoleForm form={form} item={item} disabled={!activeEditing || !canEdit || editState.isBlocked} />}
    </EditableDetailPanel>
  );
}
