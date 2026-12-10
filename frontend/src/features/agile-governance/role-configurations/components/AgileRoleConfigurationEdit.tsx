import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useDetailTitle } from '@/shared/ui/SplitLayout/useDetailTitle';
import type { EntityId } from '@/shared/entityId';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import type { AgileRoleConfigurationSummary } from '../domain/agileRoleConfiguration.types';
import { useAgileRoleConfigurationDetail } from '../hooks/useAgileRoleConfigurationDetail';
import { useAgileRoleConfigurationUpdateForm } from '../hooks/useAgileRoleConfigurationForm';
import { AgileRoleConfigurationForm } from './AgileRoleConfigurationForm';
import { useAgileConfigurationPermissions } from '../../shared/hooks/useAgileConfigurationPermissions';

export function AgileRoleConfigurationEdit({ id, reference, isEditing, onIsEditingChange, onDelete }: {
  id: EntityId;
  reference?: AgileRoleConfigurationSummary | null;
  isEditing?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onDelete?: (item: AgileRoleConfigurationSummary) => void;
}) {
  const permissions = useAgileConfigurationPermissions();
  const detailQuery = useAgileRoleConfigurationDetail(reference, id);
  const fresh = useFreshDetailForEdit(id, detailQuery);
  useDetailTitle(fresh.item?.id, fresh.item ? `${fresh.item.agileRoleName} · ${fresh.item.structureName}` : null);
  const form = useAgileRoleConfigurationUpdateForm(fresh.item, { isEditing, onIsEditingChange });
  useFreshExternalEdit(fresh.beginEdit, form.prepareEditing,
    current => (current.governedOperations ?? []).some(hasActiveGovernedOperationWork));
  const governedOperations = fresh.item?.governedOperations ?? reference?.governedOperations ?? [];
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
      errorMessage="No se pudo cargar la composición técnica de la configuración."
      isEditing={editState.isEditing}
      canEdit={permissions.update}
      editDisabled={editState.isBlocked}
      canSave={permissions.update && !editState.isBlocked}
      savePermissionDenied={form.savePermissionDenied}
      editTooltip={editState.isBlocked ? 'Edición bloqueada por una operación gobernada pendiente' : undefined}
      onIsEditingChange={next => next ? fresh.beginEdit(form.prepareEditing, form.setIsEditing,
        current => (current.governedOperations ?? []).some(hasActiveGovernedOperationWork)) : editState.setEditing(false)}
      isSaving={form.isSaving}
      onSave={() => editState.guard(form.handleSave)}
      onCancel={form.handleCancel}
      onDelete={permissions.delete ? onDelete : undefined}
      canDelete={!editState.isBlocked}
      deleteTooltip={editState.isBlocked ? 'Retiro bloqueado por una operación gobernada pendiente' : undefined}
      scrollable
    >
      {({ isEditing: activeEditing }) => (
        <AgileRoleConfigurationForm
          values={form.formData}
          setValues={form.setFormData}
          isEditing={activeEditing && !editState.isBlocked}
          isCreate={false}
          baselineStatus={form.baselineStatus}
          governedOperations={governedOperations}
          pendingOperations={fresh.item?.pendingOperations}
          errors={form.fieldErrors}
        />
      )}
    </EditableDetailPanel>
  );
}
