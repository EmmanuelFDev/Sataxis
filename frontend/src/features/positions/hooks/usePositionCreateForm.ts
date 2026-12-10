import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useRefreshResourcePermissionsWhileEditing } from '@/features/auth/AuthContext';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { createPositionLaborRoleModel, previewPositionApprovals } from '../api/positionsRepository';
import { approvalPreviewConfirmation } from '@/shared/governed-operations/approvalPreview';
import { positionFormSchema } from '../domain/positionFormSchema';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import {
  EMPTY_POSITION_FORM,
  mapFormToSaveRequest,
} from '../domain/positionMapper';
import type { PositionDetail, PositionFormValues } from '../domain/types/positionTypes';
import { canCreatePositionDraft, usePositionPermissions } from '../domain/positionPermissions';

export function usePositionCreateForm(onCreated?: (item: PositionDetail) => void) {
  const permissions = usePositionPermissions();
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({ mutationFn: createPositionLaborRoleModel });
  const policy = useActionExecutionPolicy({ entityType: 'Position', operationType: 'Create' });
  const schema = positionFormSchema.superRefine((_data, context) => {
    if (!policy.isReady || !policy.operationReasonMode)
      context.addIssue({ code: 'custom', path: ['reason'], message: 'No se pudo consultar la regla de Motivo.' });
  });

  const onSubmit = useCallback(
    async (data: PositionFormValues) => {
      const payload = mapFormToSaveRequest(data, null);
      const created = await runTrackedOperation(mutation.mutateAsync(payload), {
        kind: 'position',
        action: 'create',
        itemLabel: data.name.trim(),
        errorTitle: 'Error al crear la posición',
      });

      if (created === false) throw new Error('No se pudo crear la posición.');
      await invalidateDomain('positions');
      onCreated?.(created);
    },
    [invalidateDomain, mutation, onCreated, runTrackedOperation],
  );

  const form = useEditableForm<PositionFormValues>({
    initialValues: EMPTY_POSITION_FORM,
    onSubmit,
    canSubmit: data => canCreatePositionDraft(permissions, data.laborRoleIds),
    confirmSubmission: operationReasonConfirmation(() => policy.isReady && policy.operationReasonMode
      ? { mode: policy.operationReasonMode, requiredByApproval: policy.operationReasonRequiredByApproval === true } : null,
    data => data.reason, (data, reason) => ({ ...data, reason }),
    async data => (policy.requiredApprovalCount ?? 0) > 0
      ? approvalPreviewConfirmation(await previewPositionApprovals(mapFormToSaveRequest(data, null)),
          '¿Quiere crear la Posición con la información ingresada?')
      : undefined),
    schema,
    defaultIsEditing: true,
    mode: 'create',
  });
  useRefreshResourcePermissionsWhileEditing(form.isEditing);
  return { ...form, savePermissionDenied: !canCreatePositionDraft(permissions, form.formData.laborRoleIds),
    reasonPolicy: policy.isReady && policy.operationReasonMode
    ? { mode: policy.operationReasonMode, requiredByApproval: policy.operationReasonRequiredByApproval === true } : null };
}
