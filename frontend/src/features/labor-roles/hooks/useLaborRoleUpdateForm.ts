import { useCallback, useMemo } from 'react';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useGrantedResourcePermissions, useRefreshResourcePermissionsWhileEditing } from '@/features/auth/AuthContext';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { updateLaborRoleModel } from '../api/laborRolesRepository';
import { canSaveLaborRoleDraft, laborRoleModelOperations } from '../domain/laborRoleComposition';
import { useLaborRoleExecutionPolicies } from './useLaborRoleExecutionPolicy';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';
import { laborRoleFormSchema } from '../domain/laborRoleFormSchema';
import {
  mapFormValuesToSaveRequest,
  mapLaborRoleToFormValues,
} from '../domain/laborRoleMapper';
import {
  emptyLaborRoleFormValues,
  type LaborRoleDetail,
  type LaborRoleFormValues,
} from '../domain/laborRoleTypes';

export interface UseLaborRoleUpdateFormOptions {
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  onUpdated?: (item: LaborRoleDetail) => void;
}

export function useLaborRoleUpdateForm(
  currentItem: LaborRoleDetail | null | undefined,
  options: UseLaborRoleUpdateFormOptions = {},
) {
  const editSession = useEditBaseline(currentItem, options);
  const grants = useGrantedResourcePermissions();
  useRefreshResourcePermissionsWhileEditing(editSession.isEditing);
  const item = editSession.baseline;
  const invalidateDomain = useInvalidateDomain();
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const resolvePolicies = useLaborRoleExecutionPolicies();

  const mutation = useMutation({
    mutationFn: ({ current, form }: { current: LaborRoleDetail; form: LaborRoleFormValues }) =>
      updateLaborRoleModel(
        current.id,
        mapFormValuesToSaveRequest(form, current.rowVersion),
        mapFormValuesToSaveRequest(mapLaborRoleToFormValues(current), current.rowVersion),
      ),
  });

  const onSubmit = useCallback(
    async (data: LaborRoleFormValues) => {
      if (!item) {
        throw new Error('No se pudo identificar el rol laboral a editar.');
      }
      if (item.deletionPending) {
        throw new Error('El rol laboral tiene una eliminación pendiente y no puede modificarse.');
      }

      if (item.modelChangePending) {
        throw new Error(
          'No se puede modificar el Rol Laboral porque ya existe un cambio de modelo pendiente.',
        );
      }

      const updated = await runTrackedOperation(
        mutation.mutateAsync({ current: item, form: data }),
        {
          kind: 'laborRole',
          action: 'update',
          entityId: String(item.id),
          itemLabel: data.name.trim() || item.name,
          errorTitle: 'Error al guardar el rol laboral',
        },
      );

      if (updated === false) {
        throw new Error('No se pudieron guardar los cambios.');
      }

      editSession.acceptSaved(updated);
      queryClient.setQueryData(
        DOMAIN_QUERIES.laborRoles.keys.item(item.id),
        updated,
      );
      await invalidateDomain('laborRoles');
      options.onUpdated?.(updated);
    },
    [editSession.acceptSaved, invalidateDomain, item, mutation, options, queryClient, runTrackedOperation],
  );

  const initialValues = useMemo(
    () => (item ? mapLaborRoleToFormValues(item) : emptyLaborRoleFormValues()),
    [item],
  );

  const form = useEditableForm<LaborRoleFormValues>({
    initialValues,
    onSubmit,
    canSubmit: data => Boolean(item && canSaveLaborRoleDraft(grants, item, data)),
    confirmSubmission: operationReasonConfirmation(data => {
      if (!item) return null;
      const policy = resolvePolicies(laborRoleModelOperations(item, data));
      return policy.isReady && policy.operationReasonMode
        ? { mode: policy.operationReasonMode, requiredByApproval: policy.operationReasonRequiredByApproval } : null;
    }, data => data.reason, (data, reason) => ({ ...data, reason })),
    hasSubmissionChanges: (data, initial) => !isDeepEqual({ ...data, reason: '' }, { ...initial, reason: '' }),
    schema: laborRoleFormSchema,
    isEditing: editSession.isEditing,
    onIsEditingChange: editSession.onIsEditingChange,
    mode: 'edit',
  });
  return { ...form, baseline: item, prepareEditing: editSession.prepareEditing,
    savePermissionDenied: Boolean(item && !canSaveLaborRoleDraft(grants, item, form.formData)) };
}
