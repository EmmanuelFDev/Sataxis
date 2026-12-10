import { useCallback, useMemo, useState } from 'react';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  PersonFunctionPolicyConflictError,
  validatePersonFunctionDraft,
} from '@/shared/hooks/usePersonFunctionPolicy';
import { FormSubmissionError } from '@/shared/forms/FormSubmissionError';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';
import type { FormSubmissionConfirmation } from '@/shared/forms/confirmFormSubmission';
import { confirmOperationReason, operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import { approvalPreviewConfirmation } from '@/shared/governed-operations/approvalPreview';
import type { OrganizationUnit } from '../api/organizationUnitContracts';
import { organizationUnitFormSchema, type OrganizationUnitFormState } from '../domain/organizationUnitFormSchema';
import {
  EMPTY_ORGANIZATION_UNIT_FORM,
  organizationUnitDraftFrom,
  organizationUnitPayload,
} from '../domain/organizationUnitModel';
import { useOrganizationUnitPositionsEditor } from './useOrganizationUnitPositionsEditor';
import { useOrganizationUnitUnsavedChangesGuard } from './useOrganizationUnitUnsavedChangesGuard';
import { useOrganizationUnitReasonPolicy } from './useOrganizationUnitReasonPolicy';
import { hasPendingOrganizationUnitOperation } from '../domain/organizationUnitGovernance';
import {
  previewOrganizationUnitEdit,
  saveOrganizationUnitUpdate,
  type SaveOrganizationUnitUpdateResult,
} from '../services/saveOrganizationUnitWithPositions';

interface Options {
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
}

export function useOrganizationUnitUpdateForm(
  item: OrganizationUnit | null | undefined,
  options: Options = {},
) {
  const invalidateDomain = useInvalidateDomain();
  const queryClient = useQueryClient();
  const { notifyError } = useToastNotification();
  const { runTrackedOperation } = useGovernedOperationToast();
  const [isSavingCustom, setIsSavingCustom] = useState(false);
  const [reasonError, setReasonError] = useState('');
  const resolveReasonPolicy = useOrganizationUnitReasonPolicy();
  const editSession = useEditBaseline(item, options);
  const editing = editSession.isEditing;
  const baseline = editSession.baseline;

  const initialGeneralValues = useMemo(
    () => (baseline ? organizationUnitDraftFrom(baseline) : EMPTY_ORGANIZATION_UNIT_FORM),
    [baseline],
  );

  const positionsEditor = useOrganizationUnitPositionsEditor({
    organizationUnitId: item?.id,
    enabled: Boolean(item?.id),
    isEditing: editing,
  });
  const resolveDraftReason = (data: OrganizationUnitFormState) => resolveReasonPolicy(data, baseline, positionsEditor.initialSnapshot,
    positionsEditor.selectedPositionIds, positionsEditor.additionalRoleIdsByPositionId);
  const previewConfirmation = useCallback(async (data: OrganizationUnitFormState) => baseline
    ? approvalPreviewConfirmation(await previewOrganizationUnitEdit({
      currentUnit: baseline, form: data, initialGeneralValues, initialPositionsSnapshot: positionsEditor.initialSnapshot,
      selectedPositionIds: positionsEditor.selectedPositionIds, additionalRoleIdsByPositionId: positionsEditor.additionalRoleIdsByPositionId,
    }), '¿Querés guardar los cambios de la Unidad Organizativa?') : undefined,
  [baseline, initialGeneralValues, positionsEditor.initialSnapshot, positionsEditor.selectedPositionIds, positionsEditor.additionalRoleIdsByPositionId]);

  const onSubmit = useCallback(
    async (formData: OrganizationUnitFormState): Promise<SaveOrganizationUnitUpdateResult> => {
      if (!item) throw new Error('No se pudo identificar la unidad organizativa a editar.');
      if (hasPendingOrganizationUnitOperation(item)) {
        throw new Error('La unidad organizativa tiene un cambio pendiente y no puede modificarse.');
      }

      if (!isDeepEqual({ ...formData, operationReason: '' }, { ...initialGeneralValues, operationReason: '' })) {
        const payload = organizationUnitPayload(formData);
        try {
          await validatePersonFunctionDraft({
            entityType: 'OrganizationUnit',
            entityId: item.id,
            parentId: payload.parentOrganizationUnitId,
            functions: { Responsible: payload.responsiblePersonId },
            status: payload.status,
          });
        } catch (error) {
          if (error instanceof PersonFunctionPolicyConflictError) {
            throw new FormSubmissionError(error.message, { responsiblePersonId: error.message });
          }
          throw error;
        }
      }

      const result = await saveOrganizationUnitUpdate({
        currentUnit: baseline ?? item,
        form: formData,
        initialGeneralValues,
        initialPositionsSnapshot: positionsEditor.initialSnapshot,
        selectedPositionIds: positionsEditor.selectedPositionIds,
        additionalRoleIdsByPositionId: positionsEditor.additionalRoleIdsByPositionId,
      });

      if (result.snapshot) positionsEditor.acceptSnapshot(result.snapshot);
      else if (result.reconciliationTaskId) positionsEditor.restore();
      const hasReceipt = Boolean(result.governedTask || result.reconciliationTaskId);
      if (hasReceipt) await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.executionQueue.keys.domain,
        refetchType: 'none',
      });

      if (result.updatedGeneral || result.updatedPositions || hasReceipt) {
        await invalidateDomain(result.updatedPositions
          ? ['organizationUnits', 'organizationUnitPositions']
          : 'organizationUnits');
        // La siguiente edición debe abrir con los pares confirmados, incluso si
        // el formulario se cierra antes de que sus dependencias stale se relean.
        if (result.updatedPositions) await positionsEditor.refetch();
      }
      if (result.updatedGeneral && (!hasReceipt || result.governedTask?.applicationStatus === 'Applied')) {
        const itemKey = DOMAIN_QUERIES.organizationUnits.keys.item(item.id);
        await queryClient.refetchQueries({
          queryKey: itemKey,
          exact: true,
          type: 'active',
        });
        const refreshedItem = queryClient.getQueryData<OrganizationUnit>(itemKey);
        if (refreshedItem) editSession.acceptSaved(refreshedItem);
      }

      return result;
    },
    [baseline, editSession.acceptSaved, initialGeneralValues, invalidateDomain, item, positionsEditor, queryClient],
  );

  const editableForm = useEditableForm<OrganizationUnitFormState>({
    initialValues: initialGeneralValues,
    onSubmit: async (data) => {
      const result = await runTrackedOperation(onSubmit(data), {
        kind: 'organizationUnit',
        action: 'update',
        entityId: item ? String(item.id) : null,
        itemLabel: data.name.trim() || item?.name,
        errorTitle: 'Error al actualizar la unidad organizativa',
      });
      if (result === false) throw new Error('No se pudo guardar la Unidad Organizativa.');
    },
    confirmSubmission: operationReasonConfirmation(resolveDraftReason, data => data.operationReason ?? '',
      (data, operationReason) => ({ ...data, operationReason }), async data => resolveDraftReason(data)?.requiredByApproval
        ? previewConfirmation(data) : undefined),
    schema: organizationUnitFormSchema,
    isEditing: editing,
    onIsEditingChange: editSession.onIsEditingChange,
    mode: 'edit',
    registerBeforeClose: false,
  });

  const hasGeneralChanges = !isDeepEqual(editableForm.formData, initialGeneralValues);
  const hasUnsavedChanges = hasGeneralChanges || positionsEditor.isDirty;
  const hasBusinessChanges = !isDeepEqual({ ...editableForm.formData, operationReason: '' }, { ...initialGeneralValues, operationReason: '' }) || positionsEditor.isDirty;
  const reasonPolicy = resolveReasonPolicy(editableForm.formData, baseline, positionsEditor.initialSnapshot,
    positionsEditor.selectedPositionIds, positionsEditor.additionalRoleIdsByPositionId);
  const isSaving = editableForm.isSaving || isSavingCustom;

  const guard = useOrganizationUnitUnsavedChangesGuard({
    hasUnsavedChanges,
    isSaving,
    onDiscard: () => {
      editableForm.setFormData(initialGeneralValues);
      editableForm.clearErrors();
      positionsEditor.restore();
      editableForm.setIsEditing(false);
    },
    onClose: () => {
      options.onIsEditingChange?.(false);
    },
  });

  const handleSaveWithPositions = useCallback(
    async (confirmation?: FormSubmissionConfirmation): Promise<boolean> => {
      if (item && hasPendingOrganizationUnitOperation(item)) {
        notifyError('La unidad organizativa tiene un cambio pendiente y no puede modificarse.');
        return false;
      }
      if (!hasUnsavedChanges) {
        editableForm.setIsEditing(false);
        editableForm.clearErrors();
        return true;
      }
      setReasonError('');
      if (hasBusinessChanges && !reasonPolicy) {
        setReasonError('No se pudo consultar la regla de Motivo.');
        return false;
      }
      if (!hasBusinessChanges) {
        notifyError('No hay cambios para guardar.');
        return false;
      }

      if (hasGeneralChanges) {
        const success = await editableForm.handleSave(confirmation);
        if (success) {
          guard.authorizeSuccessfulSaveClose();
        }
        return success;
      }

      // Si solo cambiaron las posiciones: confirmar y guardar
      if (isSaving) return false;
      setIsSavingCustom(true);

      try {
        const preview = reasonPolicy?.requiredByApproval ? await previewConfirmation(editableForm.formData) : undefined;
        const reason = await confirmOperationReason('edit', reasonPolicy!, editableForm.formData.operationReason ?? '',
          operationReason => editableForm.setFormData(previous => ({ ...previous, operationReason })), { ...confirmation, ...preview });
        if (reason === null) return false;
        const saved = await runTrackedOperation(
          onSubmit({ ...editableForm.formData, operationReason: reason }),
          {
            kind: 'organizationUnit',
            action: 'update',
            entityId: item ? String(item.id) : null,
            itemLabel: editableForm.formData.name.trim() || item?.name,
            errorTitle: 'Error al guardar posiciones',
          },
        );
        if (saved === false) return false;

        guard.authorizeSuccessfulSaveClose();
        editableForm.setIsEditing(false);
        editableForm.clearErrors();
        return true;
      } catch (error) {
        if (error instanceof Error) setReasonError(error.message);
        return false;
      } finally {
        setIsSavingCustom(false);
      }
    },
    [editableForm, guard, hasBusinessChanges, hasGeneralChanges, hasUnsavedChanges, isSaving, item, notifyError, onSubmit, previewConfirmation, reasonPolicy, runTrackedOperation],
  );

  return {
    ...editableForm,
    prepareEditing: editSession.prepareEditing,
    fieldErrors: { ...editableForm.fieldErrors, ...(reasonError ? { operationReason: reasonError } : {}) },
    reasonPolicy,
    handleSave: handleSaveWithPositions,
    handleCancel: guard.handleCancel,
    isSaving,
    selectedPositionIds: positionsEditor.selectedPositionIds,
    additionalRoleIdsByPositionId: positionsEditor.additionalRoleIdsByPositionId,
    persistedRelationsByPositionId: positionsEditor.relationsByPositionId,
    initialDiscoveredPositions: positionsEditor.discoveredPositionItems,
    onPositionDiscovered: positionsEditor.registerPositionItem,
    isPositionsLoading: positionsEditor.isLoading,
    positionsError: positionsEditor.error,
    positionOperationErrorsByPositionId: positionsEditor.operationErrorsByPositionId,
    onRetryPositions: () => { void positionsEditor.refetch(); },
    positionsDirty: positionsEditor.isDirty,
    hasUnsavedChanges,
    onSelectedPositionIdsChange: positionsEditor.setSelectedPositionIds,
    onAdditionalRolesChange: positionsEditor.setAdditionalRoles,
    onAddAdditionalRolesToPositions: positionsEditor.addAdditionalRolesToPositions,
  };
}
