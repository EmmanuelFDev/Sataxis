import { useEffect, useState } from 'react';
import type { EntityId } from '@/shared/entityId';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import type { PositionLaborRoleLookupItem } from '../domain/types/positionTypes';
import { usePositionQuery } from '../hooks/usePositionQuery';
import { usePositionUpdateForm } from '../hooks/usePositionUpdateForm';
import { PositionForm } from './PositionForm';
import { usePositionPermissions } from '../domain/positionPermissions';

export interface PositionEditProps {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  onDelete?: () => void;
}

export function PositionEdit({
  id,
  isEditing,
  onIsEditingChange,
  onDelete,
}: PositionEditProps) {
  const permissions = usePositionPermissions();
  const canEdit = permissions.edit;
  const itemQuery = usePositionQuery(id);
  const fresh = useFreshDetailForEdit(id, itemQuery);
  const form = usePositionUpdateForm(fresh.item, {
    permissions,
    isEditing,
    onIsEditingChange,
  });
  const blocked = (current: NonNullable<typeof itemQuery.data>) => !canEdit || Boolean(current.deletionPending)
    || (current.modelChangePending ?? (current.pendingChanges ?? 0) > 0)
    || [...(current.governedOperations ?? []), ...(current.relationshipGovernedOperations ?? [])]
      .some(hasActiveGovernedOperationWork);
  useFreshExternalEdit(fresh.beginEdit, form.prepareEditing, blocked);

  const [laborRoles, setLaborRoles] = useState<PositionLaborRoleLookupItem[]>([]);

  useEffect(() => {
    if (form.baseline?.laborRoles) {
      setLaborRoles(form.baseline.laborRoles);
    }
  }, [form.baseline]);

  const handleLaborRolesChange = (roles: PositionLaborRoleLookupItem[]) => {
    setLaborRoles(roles);
    form.setFormData((prev) => ({
      ...prev,
      laborRoleIds: roles.map((r) => r.id),
    }));
  };

  const item = fresh.item;
  const isDeletionPending = item?.deletionPending ?? false;
  const impactedPeople = item?.impactedPeople ?? 0;
  const pendingChanges = item?.pendingChanges ?? 0;
  const isModelChangePending = item?.modelChangePending ?? pendingChanges > 0;
  const governedOperations = [
    ...(item?.governedOperations ?? []),
    ...(item?.relationshipGovernedOperations ?? []),
  ];
  const editState = useGovernedEditState({
    operations: governedOperations,
    isEditing: form.isEditing,
    onEditingChange: form.setIsEditing,
    additionallyBlocked: isDeletionPending || isModelChangePending,
  });
  return (
    <EditableDetailPanel
      item={item}
      isLoading={fresh.isLoading}
      isError={fresh.isError}
      errorMessage="No se pudo cargar la posición laboral. Es posible que haya sido eliminada."
      isEditing={editState.isEditing}
      canEdit={canEdit}
      editDisabled={editState.isBlocked}
      canSave={canEdit && !editState.isBlocked}
      savePermissionDenied={form.savePermissionDenied}
      editTooltip={editState.isBlocked
        ? 'Edición bloqueada por una tarea pendiente en el Worker'
        : undefined}
      onIsEditingChange={next => next ? fresh.beginEdit(form.prepareEditing, form.setIsEditing, blocked) : editState.setEditing(false)}
      isSaving={form.isSaving || form.isExecutionPolicyLoading}
      onSave={() => { if (canEdit) return editState.guard(form.handleSave); }}
      onCancel={form.handleCancel}
      onDelete={onDelete}
      canDelete={!editState.isBlocked}
      deleteTooltip={editState.isBlocked
        ? 'Eliminación bloqueada por una tarea pendiente en el Worker'
        : 'Eliminar posición'}
    >
      {({ isEditing: activeEditing }) => (
        <PositionForm
          itemId={id}
          isCreate={false}
          isEditing={activeEditing && !editState.isBlocked}
          canEditAttributes={permissions.updateAttributes}
          canActivate={permissions.activate}
          canDeactivate={permissions.deactivate}
          canAddLaborRole={permissions.addLaborRole}
          canRemoveLaborRole={permissions.removeLaborRole}
          baselineRoleIds={form.baseline?.laborRoles.map(role => String(role.id))}
          baselineStatus={form.baseline?.status}
          formData={form.formData}
          setFormData={form.setFormData}
          errors={form.fieldErrors}
          reasonPolicy={form.reasonPolicy}
          laborRoles={laborRoles}
          onLaborRolesChange={handleLaborRolesChange}
          impactedPeople={impactedPeople}
          pendingChanges={pendingChanges}
          deletionPending={isDeletionPending}
          deletionTaskId={item?.deletionTaskId}
          isDirty={form.isDirty}
          governedOperations={item?.governedOperations ?? []}
          pendingOperations={item?.pendingOperations}
        />
      )}
    </EditableDetailPanel>
  );
}
