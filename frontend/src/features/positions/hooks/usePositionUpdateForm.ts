import { useCallback } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useRefreshResourcePermissionsWhileEditing } from '@/features/auth/AuthContext';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { previewPositionApprovals, updatePositionLaborRoleModel } from '../api/positionsRepository';
import { approvalPreviewConfirmation } from '@/shared/governed-operations/approvalPreview';
import { hasPositionModelChanged } from '../domain/positionAccessModel';
import { positionFormSchema } from '../domain/positionFormSchema';
import {
  EMPTY_POSITION_FORM,
  mapFormToSaveRequest,
  mapPositionToForm,
} from '../domain/positionMapper';
import type { PositionDetail, PositionFormValues } from '../domain/types/positionTypes';
import type { FormSubmissionConfirmation } from '@/shared/forms/confirmFormSubmission';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { canCreatePositionDraft, type usePositionPermissions } from '../domain/positionPermissions';

export interface UsePositionUpdateFormOptions {
  permissions: ReturnType<typeof usePositionPermissions>;
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  onUpdated?: (item: PositionDetail) => void;
}

export function usePositionUpdateForm(
  currentItem: PositionDetail | null | undefined,
  options: UsePositionUpdateFormOptions,
) {
  const { read, create, updateAttributes, activate, deactivate, addLaborRole, removeLaborRole } = options.permissions;
  const editSession = useEditBaseline(currentItem, options);
  useRefreshResourcePermissionsWhileEditing(editSession.isEditing);
  const item = editSession.baseline;
  const invalidateDomain = useInvalidateDomain();
  const queryClient = useQueryClient();
  const { notifyWarning } = useToastNotification();
  const { runTrackedOperation } = useGovernedOperationToast();
  const updatePolicy = useActionExecutionPolicy({
    entityType: 'Position',
    operationType: 'UpdateAttributes',
  });
  const activationPolicy = useActionExecutionPolicy({ entityType: 'Position', operationType: 'Activate' });
  const deactivationPolicy = useActionExecutionPolicy({ entityType: 'Position', operationType: 'Deactivate' });
  const createPolicy = useActionExecutionPolicy({ entityType: 'Position', operationType: 'Create' });
  const addRolePolicy = useActionExecutionPolicy({ entityType: 'Position', operationType: 'AddLaborRole' });
  const removeRolePolicy = useActionExecutionPolicy({ entityType: 'Position', operationType: 'RemoveLaborRole' });
  const policyFor = useCallback((data: PositionFormValues) => {
    const wasActive = ['active', 'activo'].includes(item?.status.trim().toLowerCase() ?? '');
    const willBeActive = ['active', 'activo'].includes(data.status.trim().toLowerCase());
    const policies: (typeof updatePolicy)[] = [];
    let isAuthorized = read;
    const require = (policy: typeof updatePolicy, permitted: boolean) => {
      policies.push(policy);
      isAuthorized = isAuthorized && permitted;
    };
    if (!item || item.status === 'Pending') require(createPolicy, canCreatePositionDraft({ read, create, addLaborRole }, data.laborRoleIds));
    else {
      if (item.code.trim() !== data.code.trim() || item.name.trim() !== data.name.trim()
        || item.description.trim() !== data.description.trim() || item.criticality !== data.criticality
        || (item.responsiblePersonId ?? null) !== (data.responsiblePersonId ?? null)) require(updatePolicy, updateAttributes);
      if (wasActive !== willBeActive) require(willBeActive ? activationPolicy : deactivationPolicy, willBeActive ? activate : deactivate);
      const before = new Set(item.laborRoles.map(role => role.id));
      const after = new Set([...data.laborRoleIds, ...item.laborRoles.filter(role => role.deletionPending).map(role => role.id)]);
      if ([...after].some(id => !before.has(id))) require(addRolePolicy, addLaborRole);
      if ([...before].some(id => !after.has(id))) require(removeRolePolicy, removeLaborRole);
    }
    const reasonMode = policies.some(policy => policy.operationReasonMode === 'Required') ? 'Required' as const
      : policies.some(policy => policy.operationReasonMode === 'Optional') ? 'Optional' as const : 'Hidden' as const;
    return {
      isAuthorized,
      isReady: policies.every(policy => policy.isReady && Boolean(policy.operationReasonMode)),
      isLoading: policies.some(policy => policy.isLoading),
      mode: policies.some(policy => policy.mode === 'Governed') ? 'Governed' : 'Immediate',
      requiredApprovalCount: policies.reduce((total, policy) => total + (policy.requiredApprovalCount ?? 0), 0),
      reasonMode,
      requiredByApproval: policies.some(policy => policy.operationReasonRequiredByApproval === true),
    };
  }, [activate, activationPolicy, addLaborRole, addRolePolicy, create, createPolicy, deactivate, deactivationPolicy,
    item, read, removeLaborRole, removeRolePolicy, updateAttributes, updatePolicy]);
  const mutation = useMutation({
    mutationFn: ({ current, form }: { current: PositionDetail; form: PositionFormValues }) =>
      updatePositionLaborRoleModel(
        current.id,
        mapFormToSaveRequest(form, current.rowVersion),
        mapFormToSaveRequest(mapPositionToForm(current), current.rowVersion),
      ),
  });

  const onSubmit = useCallback(
    async (data: PositionFormValues) => {
      if (!item) {
        throw new Error('No se pudo identificar la posición laboral a editar.');
      }
      if (item.deletionPending) {
        throw new Error('La posición tiene una eliminación pendiente y no puede modificarse.');
      }
      if (item.modelChangePending || item.pendingChanges > 0) {
        throw new Error('La posición tiene un cambio de modelo pendiente y no puede modificarse hasta que lo procese el Worker.');
      }
      if (!hasPositionModelChanged(item, data)) return;

      // Proteger asignaciones cuya desasignación está pendiente: no se pueden quitar nuevamente.
      const pendingRoles = item.laborRoles.filter((role) => role.deletionPending);
      const missingPendingRole = pendingRoles.some(
        (pending) => !data.laborRoleIds.includes(pending.id),
      );

      const effectiveLaborRoleIds = [...data.laborRoleIds];
      if (missingPendingRole) {
        for (const pending of pendingRoles) {
          if (!effectiveLaborRoleIds.includes(pending.id)) {
            effectiveLaborRoleIds.push(pending.id);
          }
        }
        notifyWarning(
          'La asignación del Rol Laboral continúa vigente hasta que el Worker procese la desasignación.',
        );
      }

      const effectiveFormData: PositionFormValues = {
        ...data,
        laborRoleIds: effectiveLaborRoleIds,
      };

      const updated = await runTrackedOperation(
        mutation.mutateAsync({ current: item, form: effectiveFormData }),
        {
          kind: 'position',
          action: 'update',
          entityId: String(item.id),
          itemLabel: effectiveFormData.name.trim() || item.name,
          errorTitle: 'Error al guardar la posición laboral',
        },
      );

      if (updated === false) throw new Error('No se pudieron guardar los cambios.');
      editSession.acceptSaved(updated);
      queryClient.setQueryData(
        DOMAIN_QUERIES.positions.keys.item(item.id),
        updated,
      );
      await invalidateDomain('positions');
      options.onUpdated?.(updated);
    },
    [editSession.acceptSaved, invalidateDomain, item, mutation, notifyWarning, options, queryClient, runTrackedOperation],
  );

  const initialValues = item ? mapPositionToForm(item) : EMPTY_POSITION_FORM;
  const schema = positionFormSchema;

  const editableForm = useEditableForm<PositionFormValues>({
    initialValues,
    onSubmit,
    canSubmit: data => policyFor(data).isAuthorized,
    confirmSubmission: operationReasonConfirmation(data => {
      const policy = policyFor(data);
      return policy.isReady && policy.reasonMode
        ? { mode: policy.reasonMode, requiredByApproval: policy.requiredByApproval } : null;
    }, data => data.reason, (data, reason) => ({ ...data, reason }), async data => {
      if (!item || policyFor(data).requiredApprovalCount === 0) return undefined;
      const retainedRoles = item.laborRoles.filter(role => role.deletionPending).map(role => role.id);
      const proposal = mapFormToSaveRequest({ ...data, laborRoleIds: [...new Set([...data.laborRoleIds, ...retainedRoles])] }, item.rowVersion);
      const preview = await previewPositionApprovals(proposal, item.id);
      return approvalPreviewConfirmation(preview, '¿Quiere guardar los cambios realizados?');
    }),
    hasSubmissionChanges: data => Boolean(item && hasPositionModelChanged(item, data)),
    schema,
    isEditing: editSession.isEditing,
    onIsEditingChange: editSession.onIsEditingChange,
    mode: 'edit',
  });

  const handleSave = useCallback(async (
    confirmation?: FormSubmissionConfirmation,
    dataOverride?: PositionFormValues,
  ): Promise<boolean> => {
    if (editableForm.isSaving) return false;
    const data = dataOverride ?? editableForm.formData;
    if (!editableForm.isDirty || !item || item.deletionPending) {
      return editableForm.handleSave(confirmation, data);
    }
    const modelChanged = hasPositionModelChanged(item, data);
    if (!modelChanged) return editableForm.handleSave(confirmation, data);
    const policy = policyFor(data);
    if (!policy.isReady) return false;
    return editableForm.handleSave(confirmation, data);
  }, [editableForm, item, policyFor]);

  return {
    ...editableForm,
    prepareEditing: editSession.prepareEditing,
    handleSave,
    savePermissionDenied: Boolean(item && hasPositionModelChanged(item, editableForm.formData) && !policyFor(editableForm.formData).isAuthorized),
    reasonPolicy: policyFor(editableForm.formData).isReady
      ? { mode: policyFor(editableForm.formData).reasonMode, requiredByApproval: policyFor(editableForm.formData).requiredByApproval } : null,
    baseline: item,
    isExecutionPolicyLoading: Boolean(
      item
      && hasPositionModelChanged(item, editableForm.formData)
      && policyFor(editableForm.formData).isLoading,
    ),
  };
}
