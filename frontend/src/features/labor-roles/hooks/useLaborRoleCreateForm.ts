import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { createLaborRoleModel } from '../api/laborRolesRepository';
import { laborRoleFormSchema } from '../domain/laborRoleFormSchema';
import { mapFormValuesToSaveRequest } from '../domain/laborRoleMapper';
import {
  emptyLaborRoleFormValues,
  type LaborRoleDetail,
  type LaborRoleFormValues,
} from '../domain/laborRoleTypes';
import { useLaborRoleExecutionPolicy } from './useLaborRoleExecutionPolicy';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import { useGrantedResourcePermissions, useRefreshResourcePermissionsWhileEditing } from '@/features/auth/AuthContext';
import { canSaveLaborRoleDraft } from '../domain/laborRoleComposition';

export function useLaborRoleCreateForm(onCreated?: (item: LaborRoleDetail) => void) {
  const invalidateDomain = useInvalidateDomain();
  const grants = useGrantedResourcePermissions();
  const { runTrackedOperation } = useGovernedOperationToast();
  const executionPolicy = useLaborRoleExecutionPolicy('Create');
  const mutation = useMutation({ mutationFn: createLaborRoleModel });

  const onSubmit = useCallback(
    async (data: LaborRoleFormValues) => {
      if (!executionPolicy.isReady) {
        throw new Error('No se pudo determinar la política para crear el Rol Laboral.');
      }

      const payload = mapFormValuesToSaveRequest(data, null);
      const created = await runTrackedOperation(mutation.mutateAsync(payload), {
        kind: 'laborRole',
        action: 'create',
        itemLabel: data.name.trim(),
        errorTitle: 'Error al crear el rol laboral',
      });

      if (created === false) {
        throw new Error('No se pudo crear el rol laboral.');
      }

      await invalidateDomain('laborRoles');
      onCreated?.(created);
    },
    [executionPolicy.isReady, invalidateDomain, mutation, onCreated, runTrackedOperation],
  );

  const form = useEditableForm<LaborRoleFormValues>({
    initialValues: emptyLaborRoleFormValues(),
    onSubmit,
    canSubmit: data => canSaveLaborRoleDraft(grants, null, data),
    confirmSubmission: operationReasonConfirmation(
      () => executionPolicy.isReady && executionPolicy.operationReasonMode
        ? { mode: executionPolicy.operationReasonMode, requiredByApproval: executionPolicy.operationReasonRequiredByApproval } : null,
      data => data.reason, (data, reason) => ({ ...data, reason })),
    schema: laborRoleFormSchema,
    defaultIsEditing: true,
    mode: 'create',
  });
  useRefreshResourcePermissionsWhileEditing(form.isEditing);
  return { ...form, savePermissionDenied: !canSaveLaborRoleDraft(grants, null, form.formData) };
}
