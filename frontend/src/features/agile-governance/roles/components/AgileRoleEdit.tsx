import type { EntityId } from '@/shared/entityId';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useDetailTitle } from '@/shared/ui/SplitLayout/useDetailTitle';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { useAgileRoleQuery } from '../hooks/useAgileRoleQuery';
import { useAgileRoleUpdateForm } from '../hooks/useAgileRoleForm';
import type { AgileRoleDetail } from '../domain/agileRole.types';
import { AgileRoleForm } from './AgileRoleForm';
import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';

export function AgileRoleEdit({ id, isEditing, onIsEditingChange, onDelete }: {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onDelete?: (item: AgileRoleDetail) => void;
}) {
  const permissions = useCatalogPermissions('AgileRole');
  const query = useAgileRoleQuery(id);
  const fresh = useFreshDetailForEdit(id, query);
  useDetailTitle(fresh.item?.id, fresh.item?.name);
  const form = useAgileRoleUpdateForm(fresh.item, { isEditing, onIsEditingChange });
  useFreshExternalEdit(fresh.beginEdit, form.prepareEditing,
    item => (item.governedOperations ?? []).some(hasActiveGovernedOperationWork));
  const governedOperations = fresh.item?.governedOperations ?? [];
  const editState = useGovernedEditState({
    operations: governedOperations,
    isEditing: form.isEditing,
    onEditingChange: form.setIsEditing,
  });
  return (
    <EditableDetailPanel
      item={fresh.item}
      isLoading={fresh.isLoading}
      isError={fresh.isError}
      errorMessage="No se pudo cargar el Rol Agile. Es posible que haya sido eliminado."
      isEditing={editState.isEditing}
      canEdit={permissions.update}
      editDisabled={editState.isBlocked}
      canSave={permissions.update && !editState.isBlocked}
      savePermissionDenied={form.savePermissionDenied}
      editTooltip={editState.isBlocked ? 'Edición bloqueada por una operación gobernada pendiente' : undefined}
      onIsEditingChange={next => next ? fresh.beginEdit(form.prepareEditing, form.setIsEditing,
        item => (item.governedOperations ?? []).some(hasActiveGovernedOperationWork)) : editState.setEditing(false)}
      isSaving={form.isSaving}
      onSave={() => editState.guard(form.handleSave)}
      onCancel={form.handleCancel}
      onDelete={permissions.delete ? onDelete : undefined}
      canDelete={!editState.isBlocked}
      deleteTooltip={editState.isBlocked ? 'Eliminación bloqueada por una operación gobernada pendiente' : undefined}
      scrollable
    >
      {({ isEditing: activeEditing }) => (
        <AgileRoleForm
          values={form.formData}
          setValues={form.setFormData}
          isEditing={activeEditing && permissions.update && !editState.isBlocked}
          canSelectStatus={status => status === form.baselineStatus || (status === 'Activo' ? permissions.activate : permissions.deactivate)}
          isCreate={false}
          role={query.data ? {
            id: query.data.id,
            code: query.data.code,
            name: query.data.name,
          } : undefined}
          canManageConfigurations={activeEditing && !editState.isBlocked}
          governedOperations={governedOperations}
          pendingOperations={query.data?.pendingOperations}
          errors={form.fieldErrors}
        />
      )}
    </EditableDetailPanel>
  );
}
