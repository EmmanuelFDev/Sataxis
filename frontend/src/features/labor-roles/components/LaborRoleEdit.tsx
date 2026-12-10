import { useCallback, useEffect } from 'react';
import type { EntityId } from '@/shared/entityId';
import { useGovernedEditState } from '@/shared/governed-operations/useGovernedEditState';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useFreshDetailForEdit, useFreshExternalEdit } from '@/shared/hooks/useFreshDetailForEdit';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { hasAttributesChanged, hasTechnicalCompositionChanged, laborRoleModelOperations } from '../domain/laborRoleComposition';
import { useLaborRoleExecutionPolicy } from '../hooks/useLaborRoleExecutionPolicy';
import { useLaborRoleQuery } from '../hooks/useLaborRoleQuery';
import { useLaborRoleTechnicalComposition } from '../hooks/useLaborRoleTechnicalComposition';
import { useLaborRoleUpdateForm } from '../hooks/useLaborRoleUpdateForm';
import { LaborRoleForm } from './LaborRoleForm';
import { useResourcePermission } from '@/features/auth/AuthContext';

export interface LaborRoleEditProps {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  onDelete?: () => void;
}

export function LaborRoleEdit({
  id,
  isEditing,
  onIsEditingChange,
  onDelete,
}: LaborRoleEditProps) {
  const canEdit = useResourcePermission('LaborRole.UpdateAttributes');
  const canEditComposition = useResourcePermission('LaborRole.ChangeTechnicalComposition');
  const itemQuery = useLaborRoleQuery(id);
  const fresh = useFreshDetailForEdit(id, itemQuery);
  const form = useLaborRoleUpdateForm(fresh.item, {
    isEditing,
    onIsEditingChange,
  });
  useFreshExternalEdit(fresh.beginEdit, form.prepareEditing, current => Boolean(current.deletionPending || current.modelChangePending)
    || (current.governedOperations ?? []).some(hasActiveGovernedOperationWork));

  const handleCompositionChange = useCallback(
    (roleIds: string[], permissionIds: string[]) => {
      form.setFormData((prev) => ({
        ...prev,
        technicalRoleIds: roleIds,
        technicalPermissionIds: permissionIds,
      }));
    },
    [form],
  );

  const composition = useLaborRoleTechnicalComposition({
    initialRoles: form.baseline?.technicalRoles ?? [],
    initialPermissions: form.baseline?.technicalPermissions ?? [],
    onCompositionChange: handleCompositionChange,
  });

  useEffect(() => {
    if (form.baseline) {
      composition.resetComposition(
        form.baseline.technicalRoles,
        form.baseline.technicalPermissions,
      );
    }
  }, [form.baseline]);

  const item = fresh.item;
  const isDeletionPending = item?.deletionPending ?? false;
  const isModelChangePending = item?.modelChangePending ?? false;
  const governedOperations = item?.governedOperations ?? [];
  const editState = useGovernedEditState({
    operations: governedOperations,
    isEditing: form.isEditing,
    onEditingChange: form.setIsEditing,
    additionallyBlocked: isDeletionPending || isModelChangePending,
  });
  const compositionChanged = item
    ? hasTechnicalCompositionChanged(form.baseline ?? item, form.formData)
    : false;
  const modelChanged = item
    ? compositionChanged || hasAttributesChanged(form.baseline ?? item, form.formData)
    : false;
  const operationType = item
    ? laborRoleModelOperations(form.baseline ?? item, form.formData)
    : 'UpdateAttributes';
  const executionPolicy = useLaborRoleExecutionPolicy(operationType);

  const handleSave = useCallback(async () => {
    if (!modelChanged) {
      return form.handleSave();
    }
    if (!executionPolicy.isReady) return false;

    const requiredApprovalCount = executionPolicy.requiredApprovalCount ?? 0;
    const approvalLabel = requiredApprovalCount === 1
      ? '1 aprobación'
      : `${requiredApprovalCount} aprobaciones`;
    return form.handleSave({
      message: executionPolicy.requiresApproval
        ? `Los cambios requieren ${approvalLabel}. Se enviarán como una solicitud gobernada y el Worker los aplicará una vez aprobados.`
        : 'Los cambios no requieren aprobación. Se enviarán al Worker y se aplicarán cuando finalice el procesamiento.',
      title: 'Confirmar cambio del modelo de acceso',
      confirmLabel: 'Guardar',
    });
  }, [modelChanged, executionPolicy.isReady, executionPolicy.requiredApprovalCount, executionPolicy.requiresApproval, form]);

  return (
    <EditableDetailPanel
      item={item}
      isLoading={fresh.isLoading}
      isError={fresh.isError}
      errorMessage="No se pudo cargar el rol laboral. Es posible que haya sido eliminado."
      isEditing={editState.isEditing}
      canEdit={canEdit || canEditComposition}
      editDisabled={editState.isBlocked}
      canSave={(canEdit || canEditComposition) && !editState.isBlocked}
      savePermissionDenied={form.savePermissionDenied}
      editTooltip={isDeletionPending
        ? 'Edición bloqueada por una eliminación pendiente en el Worker'
        : isModelChangePending
          ? 'Edición bloqueada por un cambio de modelo pendiente en el Worker'
          : editState.isBlocked
            ? 'Edición bloqueada por una operación gobernada pendiente'
            : undefined}
      onIsEditingChange={next => next ? fresh.beginEdit(form.prepareEditing, form.setIsEditing,
        current => Boolean(current.deletionPending || current.modelChangePending)
          || (current.governedOperations ?? []).some(hasActiveGovernedOperationWork)) : editState.setEditing(false)}
      isSaving={form.isSaving || executionPolicy.isLoading}
      fillAvailableHeight
      onSave={() => editState.guard(handleSave)}
      onCancel={async () => {
        if (!(await form.handleCancel())) return false;
        if (form.baseline) {
          composition.resetComposition(form.baseline.technicalRoles, form.baseline.technicalPermissions);
        }
        return true;
      }}
      onDelete={onDelete}
      canDelete={!editState.isBlocked}
      deleteTooltip={isDeletionPending
        ? 'Eliminación bloqueada por una eliminación pendiente en el Worker'
        : isModelChangePending
          ? 'Eliminación bloqueada por un cambio de modelo pendiente en el Worker'
          : editState.isBlocked
            ? 'Eliminación bloqueada por una operación gobernada pendiente'
            : 'Eliminar rol laboral'}
    >
      {({ isEditing: activeEditing }) => (
        <LaborRoleForm
          isCreate={false}
          isEditing={activeEditing && !editState.isBlocked}
          formData={form.formData}
          setFormData={form.setFormData}
          errors={form.fieldErrors}
          detail={item}
          governedOperations={governedOperations}
          pendingOperations={item?.pendingOperations}
          technicalRoles={composition.technicalRoles}
          technicalPermissions={composition.technicalPermissions}
          onRolesChange={composition.replaceTechnicalRoles}
          onPermissionsChange={composition.replaceTechnicalPermissions}
        />
      )}
    </EditableDetailPanel>
  );
}
