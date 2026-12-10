import { useState } from 'react';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { useOrganizationUnitTypeQuery } from '../hooks/useOrganizationUnitTypeQuery';
import { useOrganizationUnitTypeUpdateForm } from '../hooks/useOrganizationUnitTypeUpdateForm';
import type { OrganizationUnitTypeEditProps } from '../types/organizationUnitType.types';
import { OrganizationUnitTypeForm } from './form/OrganizationUnitTypeForm';
import { useOrganizationUnitTypePermissions } from '../types/organizationUnitTypePermissions';

export function OrganizationUnitTypeEdit({
  id,
  isEditing,
  onIsEditingChange,
  onDelete,
  isDeleting = false,
}: OrganizationUnitTypeEditProps) {
  const query = useOrganizationUnitTypeQuery(id);
  const fresh = useFreshDetailForEdit(id, query);
  const item = fresh.item;
  const permissions = useOrganizationUnitTypePermissions();
  const canEdit = item?.creationPending ? permissions.create : permissions.update;
  const canChangeStatus = item?.creationPending ? permissions.create
    : item?.status === 'Active' ? permissions.deactivate : permissions.activate;
  const [activeTab, setActiveTab] = useState<string>('general');

  const form = useOrganizationUnitTypeUpdateForm(item, {
    isEditing,
    onIsEditingChange,
  });
  useFreshExternalEdit(fresh.beginEdit, form.prepareEditing,
    current => !(current.creationPending ? permissions.create : permissions.update)
      || Boolean(current.deletionPending) || (current.governedOperations ?? []).some(hasActiveGovernedOperationWork));
  const governedOperations = item?.governedOperations ?? [];
  const editState = useGovernedEditState({
    operations: governedOperations,
    isEditing: form.isEditing,
    onEditingChange: form.setIsEditing,
    additionallyBlocked: Boolean(item?.deletionPending),
  });
  return (
    <EditableDetailPanel
      item={item}
      isLoading={fresh.isLoading}
      isError={fresh.isError}
      errorMessage="No se pudo cargar la información del tipo de unidad. Es posible que haya sido eliminado."
      isEditing={editState.isEditing}
      canEdit={canEdit}
      editDisabled={editState.isBlocked}
      canSave={canEdit && !editState.isBlocked && (canChangeStatus || item?.status === form.formData.status)}
      editTooltip={editState.isBlocked ? 'Edición bloqueada por una operación pendiente' : undefined}
      onIsEditingChange={next => next ? fresh.beginEdit(form.prepareEditing, form.setIsEditing,
        current => !(current.creationPending ? permissions.create : permissions.update)
          || Boolean(current.deletionPending) || (current.governedOperations ?? []).some(hasActiveGovernedOperationWork)) : editState.setEditing(false)}
      isSaving={form.isSaving}
      onSave={() => editState.guard(form.handleSave)}
      onCancel={form.handleCancel}
      onDelete={onDelete}
      canDelete={!editState.isBlocked && !isDeleting}
      deleteTooltip={isDeleting ? 'Eliminación en curso' : editState.isBlocked ? 'Eliminación bloqueada por una operación pendiente' : undefined}
    >
      {({ isEditing: activeEditing }) => (
        <OrganizationUnitTypeForm
          formData={form.formData}
          setFormData={form.setFormData}
          isEditing={activeEditing && canEdit && !editState.isBlocked}
          canChangeStatus={canChangeStatus}
          itemId={item?.id}
          activeTab={activeTab}
          onActiveTabChange={setActiveTab}
          governedOperations={governedOperations}
          pendingOperations={item?.pendingOperations}
          errors={form.fieldErrors}
          reasonPolicy={form.reasonPolicy}
        />
      )}
    </EditableDetailPanel>
  );
}
