import { useMemo } from 'react';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import type { ResponsibleRow } from '../domain/types/responsibleTypes';
import { useAssignResponsibleMutation } from './useResponsibleQuery';
import type { EntityId } from '@/shared/entityId';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';

export interface ResponsibleFormState {
  personId: string;
  reason: string;
}

export function useResponsibleEditForm(
  row: ResponsibleRow,
  options?: { defaultIsEditing?: boolean; isEditing?: boolean; onIsEditingChange?: (value: boolean) => void; onSuccess?: () => void }
) {
  const assignMutation = useAssignResponsibleMutation(options?.onSuccess);
  const { baseline, isEditing, onIsEditingChange } = useEditBaseline(row, options);
  const isPosition = row.scope === 'Posición laboral';
  const policy = useActionExecutionPolicy({ entityType: 'Position', operationType: 'UpdateAttributes', enabled: isPosition && isEditing });

  const initialValues = useMemo<ResponsibleFormState>(
    () => ({
      personId: baseline?.personId ?? '',
      reason: '',
    }),
    [baseline?.personId]
  );

  return useEditableForm<ResponsibleFormState>({
    initialValues,
    isEditing,
    onIsEditingChange,
    mode: 'edit',
    confirmSubmission: isPosition ? operationReasonConfirmation<ResponsibleFormState>(
      () => policy.isReady && policy.operationReasonMode
        ? { mode: policy.operationReasonMode, requiredByApproval: policy.operationReasonRequiredByApproval === true } : null,
      data => data.reason, (data, reason) => ({ ...data, reason }),
    ) : undefined,
    onSubmit: async (formValues) => {
      await assignMutation.mutateAsync({
        row: baseline!,
        personId: formValues.personId ? (formValues.personId as EntityId) : null,
        reason: formValues.reason,
      });
    },
  });
}
