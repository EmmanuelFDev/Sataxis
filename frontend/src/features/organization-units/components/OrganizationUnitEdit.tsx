import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { sataxisAlert } from '@/features/dialogs/SataxisDialogs';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { hasPendingOrganizationUnitOperation } from '../domain/organizationUnitGovernance';
import type { OrganizationUnitEditProps } from '../domain/organizationUnitTypes';
import { useOrganizationUnitQuery } from '../hooks/useOrganizationUnitQuery';
import { useOrganizationUnitUpdateForm } from '../hooks/useOrganizationUnitUpdateForm';
import { OrganizationUnitForm } from './OrganizationUnitForm';
import { useResourcePermission } from '@/features/auth/AuthContext';

export function OrganizationUnitEdit({ id, isEditing, onIsEditingChange, onDelete, isDeleting = false }: OrganizationUnitEditProps) {
  const canUpdate = useResourcePermission('OrganizationUnit.UpdateAttributes');
  const canMove = useResourcePermission('OrganizationUnit.Move');
  const canAddPosition = useResourcePermission('OrganizationUnit.AddPosition');
  const canRemovePosition = useResourcePermission('OrganizationUnit.RemovePosition');
  const canAddRole = useResourcePermission('OrganizationUnit.AddContextualLaborRole');
  const canRemoveRole = useResourcePermission('OrganizationUnit.RemoveContextualLaborRole');
  const canEdit = canUpdate || canMove || canAddPosition || canRemovePosition || canAddRole || canRemoveRole;
  const itemQuery = useOrganizationUnitQuery(id);
  const fresh = useFreshDetailForEdit(id, itemQuery);
  const form = useOrganizationUnitUpdateForm(fresh.item, {
    isEditing,
    onIsEditingChange,
  });
  useFreshExternalEdit(fresh.beginEdit, form.prepareEditing, hasPendingOrganizationUnitOperation);
  const governedOperations = fresh.item?.governedOperations ?? [];
  const editState = useGovernedEditState({
    operations: governedOperations,
    isEditing: form.isEditing,
    onEditingChange: form.setIsEditing,
    additionallyBlocked: Boolean(fresh.item?.deletionPending),
  });
  const handleEditingChange = (next: boolean) => {
    if (next && editState.isBlocked) {
      void sataxisAlert(
        'La unidad organizativa tiene un cambio pendiente y no puede modificarse.',
        { title: 'Cambio pendiente', tone: 'danger' },
      );
      return;
    }
    if (next) void fresh.beginEdit(form.prepareEditing, form.setIsEditing, hasPendingOrganizationUnitOperation);
    else editState.setEditing(false);
  };

  return (
    <EditableDetailPanel
      item={fresh.item}
      isLoading={fresh.isLoading}
      isError={fresh.isError}
      errorMessage="No se pudo cargar la unidad organizativa. Es posible que haya sido eliminada."
      isEditing={editState.isEditing}
      canEdit={canEdit}
      editDisabled={editState.isBlocked}
      canSave={canEdit && !editState.isBlocked}
      editTooltip={editState.isBlocked
        ? 'Edición bloqueada por un cambio pendiente'
        : undefined}
      onIsEditingChange={handleEditingChange}
      isSaving={form.isSaving}
      onSave={() => editState.guard(form.handleSave)}
      onCancel={form.handleCancel}
      onDelete={onDelete}
      canDelete={!editState.isBlocked && !isDeleting}
      deleteTooltip={isDeleting ? 'Eliminación en curso' : editState.isBlocked ? 'Eliminación bloqueada por un cambio pendiente' : undefined}
    >
      {({ isEditing: activeEditing, item }) => (
        <>
          <OrganizationUnitForm
            formData={form.formData}
            setFormData={form.setFormData}
            isEditing={activeEditing && !editState.isBlocked}
            isSaving={form.isSaving}
            deletionPending={item.deletionPending}
            deletionTaskId={item.deletionTaskId}
            governedOperations={governedOperations}
            pendingOperations={itemQuery.data?.pendingOperations}
            itemId={item.id}
            errors={form.fieldErrors}
            reasonPolicy={form.reasonPolicy}
            selectedPositionIds={form.selectedPositionIds}
            additionalRoleIdsByPositionId={form.additionalRoleIdsByPositionId}
            persistedRelationsByPositionId={form.persistedRelationsByPositionId}
            initialDiscoveredPositions={form.initialDiscoveredPositions}
            onPositionDiscovered={form.onPositionDiscovered}
            isPositionsLoading={form.isPositionsLoading}
            positionsError={form.positionsError}
            positionOperationErrorsByPositionId={form.positionOperationErrorsByPositionId}
            onRetryPositions={form.onRetryPositions}
            onSelectedPositionIdsChange={form.onSelectedPositionIdsChange}
            onAdditionalRolesChange={form.onAdditionalRolesChange}
            onAddAdditionalRolesToPositions={form.onAddAdditionalRolesToPositions}
          />
        </>
      )}
    </EditableDetailPanel>
  );
}
