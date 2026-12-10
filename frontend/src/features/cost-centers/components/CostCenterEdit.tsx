import { canChangeCatalogStatus, canEditCatalogItem, useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import type { CostCenterEditProps } from '../domain/costCenterTypes';
import { useCostCenterQuery } from '../hooks/useCostCenterQuery';
import { useCostCenterUpdateForm } from '../hooks/useCostCenterUpdateForm';
import { CostCenterForm } from './CostCenterForm';

export function CostCenterEdit({
  id,
  isEditing,
  onIsEditingChange,
  onDelete,
  isDeleting = false,
}: CostCenterEditProps) {
  const itemQuery = useCostCenterQuery(id);
  const fresh = useFreshDetailForEdit(id, itemQuery);
  const permissions = useCatalogPermissions('CostCenter');
  const canEdit = fresh.item ? canEditCatalogItem(fresh.item, permissions) : false;
  const canChangeStatus = fresh.item ? canChangeCatalogStatus(fresh.item, permissions) : false;
  const blocked = (current: NonNullable<typeof fresh.item>) => !canEditCatalogItem(current, permissions)
    || Boolean(current.deletionPending) || (current.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  const form = useCostCenterUpdateForm(fresh.item, {
    isEditing,
    onIsEditingChange,
  });
  useFreshExternalEdit(fresh.beginEdit, form.prepareEditing, blocked);
  const isDeletionPending = itemQuery.data?.deletionPending ?? false;
  const governedOperations = itemQuery.data?.governedOperations ?? [];
  const editState = useGovernedEditState({
    operations: governedOperations,
    isEditing: form.isEditing,
    onEditingChange: form.setIsEditing,
    additionallyBlocked: isDeletionPending,
  });
  return (
    <EditableDetailPanel
      item={fresh.item}
      isLoading={fresh.isLoading}
      isError={fresh.isError}
      errorMessage="No se pudo cargar el centro de costo. Es posible que haya sido eliminado."
      isEditing={editState.isEditing}
      canEdit={canEdit}
      editDisabled={editState.isBlocked}
      canSave={canEdit && !editState.isBlocked && (canChangeStatus || fresh.item?.status === form.formData.status)}
      editTooltip={editState.isBlocked
        ? 'Edición bloqueada por una operación pendiente'
        : undefined}
      onIsEditingChange={next => next ? fresh.beginEdit(form.prepareEditing, form.setIsEditing,
        blocked) : editState.setEditing(false)}
      isSaving={form.isSaving}
      onSave={() => editState.guard(form.handleSave)}
      onCancel={form.handleCancel}
      onDelete={onDelete}
      canDelete={!editState.isBlocked && !isDeleting}
      deleteTooltip={isDeleting ? 'Eliminación en curso' : editState.isBlocked ? 'Eliminación bloqueada por una operación pendiente' : undefined}
    >
      {({ isEditing: activeEditing }) => (
        <CostCenterForm
          formData={form.formData}
          setFormData={form.setFormData}
          isEditing={activeEditing && canEdit && !editState.isBlocked}
          canChangeStatus={canChangeStatus}
          isSaving={form.isSaving}
          deletionPending={isDeletionPending}
          deletionTaskId={itemQuery.data?.deletionTaskId}
          governedOperations={governedOperations}
          pendingOperations={itemQuery.data?.pendingOperations}
          errors={form.fieldErrors}
          reasonPolicy={form.reasonPolicy}
          itemId={id}
        />
      )}
    </EditableDetailPanel>
  );
}
