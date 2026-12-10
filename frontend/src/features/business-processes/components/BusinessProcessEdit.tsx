import { useState } from 'react';
import type { EntityId } from '@/shared/entityId';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { canChangeCatalogStatus, canEditCatalogItem, useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useBusinessProcessUpdateForm } from '../hooks/useBusinessProcessForm';
import { useBusinessProcessQuery } from '../hooks/useBusinessProcessQuery';
import { BusinessProcessForm } from './BusinessProcessForm';
import type { BusinessProcessItem } from '../types/businessProcess.types';

export function BusinessProcessEdit({ id, isEditing, onIsEditingChange, onDelete, isDeleting = false }: {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onDelete?: (item: BusinessProcessItem) => void;
  isDeleting?: boolean;
}) {
  const [activeTab, setActiveTab] = useState('general');
  const query = useBusinessProcessQuery(id);
  const fresh = useFreshDetailForEdit(id, query);
  const permissions = useCatalogPermissions('BusinessProcess');
  const canEdit = fresh.item ? canEditCatalogItem(fresh.item, permissions) : false;
  const canChangeStatus = fresh.item ? canChangeCatalogStatus(fresh.item, permissions) : false;
  const blocked = (item: NonNullable<typeof fresh.item>) => !canEditCatalogItem(item, permissions)
    || Boolean(item.deletionPending) || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  const form = useBusinessProcessUpdateForm(fresh.item, { isEditing, onIsEditingChange });
  useFreshExternalEdit(fresh.beginEdit, form.prepareEditing, blocked);
  const governedOperations = fresh.item?.governedOperations ?? [];
  const editState = useGovernedEditState({
    operations: governedOperations,
    isEditing: form.isEditing,
    onEditingChange: form.setIsEditing,
    additionallyBlocked: Boolean(fresh.item?.deletionPending),
  });
  return (
    <EditableDetailPanel
      item={fresh.item}
      isLoading={fresh.isLoading}
      isError={fresh.isError}
      errorMessage="No se pudo cargar el proceso de negocio. Es posible que haya sido eliminado."
      isEditing={editState.isEditing}
      canEdit={canEdit}
      editDisabled={editState.isBlocked}
      canSave={canEdit && !editState.isBlocked && (canChangeStatus || fresh.item?.status === form.formData.status)}
      editTooltip={editState.isBlocked ? 'Edición bloqueada por una operación pendiente' : undefined}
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
        <BusinessProcessForm
          formData={form.formData}
          setFormData={form.setFormData}
          isEditing={activeEditing && canEdit && !editState.isBlocked}
          canChangeStatus={canChangeStatus}
          activeTab={activeTab}
          onActiveTabChange={setActiveTab}
          governedOperations={governedOperations}
          pendingOperations={query.data?.pendingOperations}
          errors={form.fieldErrors}
          itemId={id}
        />
      )}
    </EditableDetailPanel>
  );
}
