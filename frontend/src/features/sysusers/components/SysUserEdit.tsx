import { useResourcePermission } from '@/features/auth/AuthContext';
import { useRef } from 'react';
import type { EntityId } from '@/shared/entityId';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useSysUserForm } from '../hooks/useSysUserForm';
import { useSysUserFormDependencies } from '../hooks/useSysUserFormDependencies';
import { useSysUserQuery } from '../hooks/useSysUserQuery';
import type { SysUser, SysUserFormDependencies } from '../domain/sysUserTypes';
import { SysUserForm } from './SysUserForm';

export function SysUserEdit({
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
  onSaved: (item: SysUser) => void | Promise<void>;
  onDelete?: (item: SysUser) => void | Promise<void>;
  isDeleting?: boolean;
}) {
  const query = useSysUserQuery(id);
  const dependencies = useSysUserFormDependencies(query.data);
  const initialRead = useRef({ id, ready: false });
  if (initialRead.current.id !== id) initialRead.current = { id, ready: false };
  // El snapshot de edición debe nacer de la lectura nueva, no de la caché al reabrir.
  // Una vez montado el formulario, los refrescos no lo desmontan ni sustituyen su borrador.
  // Las asignaciones vienen en la ficha; la Persona sólo se consulta cuando existe.
  const personReady = !query.data?.personId || (dependencies.isSuccess && !dependencies.isFetching);
  if (!initialRead.current.ready
    && query.isFetchedAfterMount && query.isSuccess && !query.isFetching
    && personReady && dependencies.data) {
    initialRead.current.ready = true;
  }
  const initialReadFailed = !initialRead.current.ready && (
    (query.isError && !query.isFetching)
    || (Boolean(query.data?.personId) && dependencies.isError && !dependencies.isFetching)
  );
  if (!initialRead.current.ready && !initialReadFailed) {
    return <EditableDetailPanel item={null} isLoading>{() => null}</EditableDetailPanel>;
  }
  if (initialReadFailed || !query.data || !dependencies.data) {
    return (
      <EditableDetailPanel
        item={null}
        isError
        errorMessage="No se pudo cargar el usuario y sus asignaciones. Es posible que haya sido eliminado."
      >{() => null}</EditableDetailPanel>
    );
  }
  return (
    <LoadedSysUserEdit
      item={query.data}
      dependencies={dependencies.data}
      isEditing={isEditing}
      onIsEditingChange={onIsEditingChange}
      onSaved={onSaved}
      onDelete={onDelete}
      isDeleting={isDeleting}
    />
  );
}

function LoadedSysUserEdit({
  item,
  dependencies,
  isEditing,
  onIsEditingChange,
  onSaved,
  onDelete,
  isDeleting,
}: {
  item: SysUser;
  dependencies: SysUserFormDependencies;
  isEditing?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onSaved: (item: SysUser) => void | Promise<void>;
  onDelete?: (item: SysUser) => void | Promise<void>;
  isDeleting: boolean;
}) {
  const canAttributes = useResourcePermission('SysUser.UpdateAttributes');
  const canAuthentication = useResourcePermission('SysUser.UpdateAuthentication');
  const canAssignments = useResourcePermission('SysUser.UpdateSystemAssignments');
  const canEdit = canAttributes || canAuthentication || canAssignments;
  const form = useSysUserForm({
    mode: 'edit',
    item,
    dependencies,
    isEditing,
    canEdit,
    onIsEditingChange,
    onSaved,
  });
  const governedPending = item.deletionPending
    || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  const editState = useGovernedEditState({
    operations: item.governedOperations ?? [],
    isEditing: form.isEditing,
    onEditingChange: form.setIsEditing,
    additionallyBlocked: item.deletionPending,
  });
  const deleteBlocked = item.isBootstrapUser || governedPending || isDeleting;

  return (
    <EditableDetailPanel
      item={item}
      isEditing={editState.isEditing}
      canEdit={canEdit}
      editDisabled={editState.isBlocked}
      canSave={!editState.isBlocked}
      editTooltip={editState.isBlocked ? 'Edición bloqueada por una operación pendiente' : undefined}
      onIsEditingChange={editState.setEditing}
      isSaving={form.isSaving}
      onSave={() => editState.guard(form.handleSave)}
      onCancel={form.handleCancel}
      onDelete={onDelete}
      canDelete={!deleteBlocked}
      deleteTooltip={item.isBootstrapUser
        ? 'El usuario bootstrap no se puede eliminar'
        : isDeleting
          ? 'Eliminación en curso'
          : governedPending
            ? 'Eliminación bloqueada por una operación pendiente'
            : undefined}
      fillAvailableHeight
    >
      {({ isEditing: activeEditing }) => (
        <SysUserForm
          form={form}
          dependencies={dependencies}
          item={item}
          disabled={!activeEditing || !canEdit || editState.isBlocked}
        />
      )}
    </EditableDetailPanel>
  );
}
