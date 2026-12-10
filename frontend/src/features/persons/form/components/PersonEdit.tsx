import { useResourcePermission } from '@/features/auth/AuthContext';
import { useRef } from 'react';
import type { EntityId } from '@/shared/entityId';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { usePersonQuery } from '../hooks/usePersonQuery';
import { usePersonUpdateForm } from '../hooks/usePersonUpdateForm';
import { PersonForm } from './PersonForm';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import type { Person } from '../../domain/types/personTypes';
import type { PersonTabId } from '../domain/personFormTypes';
import { usePersonPermissions } from '../../domain/usePersonPermissions';

export interface PersonEditProps {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  onSaved?: () => void | Promise<void>;
  onDelete?: () => void;
  preserveEditingModeOnClose?: boolean;
  initialTab?: PersonTabId;
}

export function PersonEdit(props: PersonEditProps) {
  const query = usePersonQuery(props.id);
  return <PersonEditDetail {...props} query={query} />;
}

/** La ficha y su coordinador comparten la lectura de esta apertura. */
export function PersonEditDetail({
  id,
  isEditing,
  onIsEditingChange,
  onSaved,
  onDelete,
  preserveEditingModeOnClose = false,
  initialTab,
  query,
}: PersonEditProps & { query: ReturnType<typeof usePersonQuery> }) {
  const permissions = usePersonPermissions();
  const canChangeCostCenter = useResourcePermission('CostCenter.UpdateMembership');
  const canSave = permissions.update || permissions.activate || permissions.deactivate;
  const fresh = useFreshDetailForEdit(id, query);
  const closesAfterSaveRef = useRef(false);
  const form = usePersonUpdateForm(fresh.item, {
    isEditing,
    onIsEditingChange: next => {
      // El guardado exitoso cierra la ficha. Evitar escribir antes el modo
      // `view` en la navegación impide que esa selección vuelva a abrirla.
      if (!next && closesAfterSaveRef.current) return;
      onIsEditingChange?.(next);
    },
    preserveEditingModeOnClose,
  });

  const item = form.item;
  const savePermissionDenied = Boolean(item && !canChangeCostCenter
    && form.formData.costCenterId !== String(item.costCenterId ?? ''));
  const isDeletionPending = fresh.item?.deletionPending ?? false;
  const governedOperations = fresh.item?.governedOperations ?? [];
  const pendingOperations = fresh.item?.pendingOperations;
  const blocked = (current: Person) => Boolean(current.deletionPending)
    || (current.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  useFreshExternalEdit(fresh.beginEdit, form.prepareEditing, blocked);
  const editState = useGovernedEditState({
    operations: governedOperations,
    isEditing: form.isEditing,
    onEditingChange: form.setIsEditing,
    additionallyBlocked: isDeletionPending,
  });
  const handleSave = async () => {
    if (savePermissionDenied) return false;
    closesAfterSaveRef.current = true;
    try {
      const saved = await editState.guard(form.handleSave);
      if (saved) await onSaved?.();
      return saved;
    } finally {
      closesAfterSaveRef.current = false;
    }
  };
  return (
    <EditableDetailPanel
      item={item}
      isLoading={fresh.isLoading}
      isError={fresh.isError}
      errorMessage="No se pudo cargar la identidad. Es posible que haya sido eliminada."
      isEditing={editState.isEditing}
      canEdit={permissions.edit}
      editDisabled={editState.isBlocked}
      savePermissionDenied={savePermissionDenied}
      canSave={canSave && !editState.isBlocked}
      editTooltip={
        editState.isBlocked
          ? 'Edición bloqueada por una operación gobernada pendiente en el Worker'
          : undefined
      }
      onIsEditingChange={next => next
        ? void fresh.beginEdit(form.prepareEditing, form.setIsEditing, blocked)
        : editState.setEditing(false)}
      isSaving={form.isSaving}
      onSave={handleSave}
      onCancel={form.handleCancel}
      onDelete={onDelete}
      canDelete={!editState.isBlocked}
      deleteTooltip={
        editState.isBlocked
          ? 'Eliminación bloqueada por una operación gobernada pendiente en el Worker'
          : 'Eliminar identidad'
      }
      showFooter
    >
      {({ isEditing: activeEditing }) => (
        <PersonForm
          personId={id}
          initialTab={initialTab}
          isCreate={false}
          isEditing={activeEditing && !editState.isBlocked}
          canCancelAssignmentPlans={permissions.cancelSchedule && activeEditing && !isDeletionPending && !form.isSaving}
          formData={form.formData}
          setFormData={form.setFormData}
          errors={form.fieldErrors}
          isDirty={form.isDirty}
          onSave={handleSave}
          onCancel={activeEditing ? form.handleCancel : undefined}
          isSaving={form.isSaving}
          saveLabel="Guardar cambios"
          cancelLabel={activeEditing ? 'Cancelar' : 'Cerrar'}
          showFooter={false}
          governedOperations={governedOperations}
          pendingOperations={pendingOperations}
          canApplyAccessModel={!editState.isBlocked}
        />
      )}
    </EditableDetailPanel>
  );
}

export default PersonEdit;
