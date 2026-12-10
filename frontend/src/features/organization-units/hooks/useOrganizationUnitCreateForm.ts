import { useCallback, useMemo } from 'react';
import { z } from 'zod';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import {
  extractGovernedResultMetadata,
  useGovernedOperationToast,
} from '@/shared/governed-operations/GovernedOperationToastProvider';
import {
  PersonFunctionPolicyConflictError,
  validatePersonFunctionDraft,
} from '@/shared/hooks/usePersonFunctionPolicy';
import { FormSubmissionError } from '@/shared/forms/FormSubmissionError';
import type { FormSubmissionConfirmation } from '@/shared/forms/confirmFormSubmission';
import { organizationUnitFormSchema, type OrganizationUnitFormState } from '../domain/organizationUnitFormSchema';
import { EMPTY_ORGANIZATION_UNIT_FORM, organizationUnitPayload } from '../domain/organizationUnitModel';
import { useOrganizationUnitPositionsEditor } from './useOrganizationUnitPositionsEditor';
import { useOrganizationUnitUnsavedChangesGuard } from './useOrganizationUnitUnsavedChangesGuard';
import { useOrganizationUnitReasonPolicy } from './useOrganizationUnitReasonPolicy';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import { approvalPreviewConfirmation } from '@/shared/governed-operations/approvalPreview';
import {
  previewOrganizationUnitCreate,
  saveOrganizationUnitCreate,
} from '../services/saveOrganizationUnitWithPositions';

export function useOrganizationUnitCreateForm(onCreated?: () => void) {
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();
  const resolveReasonPolicy = useOrganizationUnitReasonPolicy();
  const schema = useMemo(() => organizationUnitFormSchema.superRefine((draft, context) => {
    const policy = resolveReasonPolicy(draft);
    if (!policy) context.addIssue({ code: z.ZodIssueCode.custom, path: ['operationReason'], message: 'No se pudo consultar la regla de Motivo.' });
  }), [resolveReasonPolicy]);

  const positionsEditor = useOrganizationUnitPositionsEditor({
    enabled: false,
  });

  const onSubmit = useCallback(
    async (formData: OrganizationUnitFormState) => {
      const payload = organizationUnitPayload(formData);
      try {
        await validatePersonFunctionDraft({
          entityType: 'OrganizationUnit',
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

      const result = await saveOrganizationUnitCreate({
        form: formData,
        selectedPositionIds: positionsEditor.selectedPositionIds,
        additionalRoleIdsByPositionId: positionsEditor.additionalRoleIdsByPositionId,
      });

      await invalidateDomain(['organizationUnits', 'organizationUnitPositions']);
      if (result.snapshot) positionsEditor.acceptSnapshot(result.snapshot);
      else positionsEditor.restore();
      return result;

    },
    [invalidateDomain, positionsEditor],
  );

  const editableForm = useEditableForm<OrganizationUnitFormState>({
    initialValues: EMPTY_ORGANIZATION_UNIT_FORM,
    onSubmit: async (data) => {
      const saved = await runTrackedOperation(onSubmit(data), {
        kind: 'organizationUnit',
        action: 'create',
        itemLabel: data.name.trim(),
        errorTitle: 'Error al crear la unidad organizativa',
        resolveResult: (result) => {
          const meta = extractGovernedResultMetadata(result);
          return {
            ...meta,
            entityId: result.unitId || meta.entityId,
            taskId: result.reconciliationTaskId || meta.taskId,
          };
        },
      });
      if (saved === false) throw new Error('No se pudo completar el alta de la Unidad Organizativa.');
    },
    confirmSubmission: operationReasonConfirmation(resolveReasonPolicy, data => data.operationReason ?? '',
      (data, operationReason) => ({ ...data, operationReason }), async data => resolveReasonPolicy(data)?.requiredByApproval
        ? approvalPreviewConfirmation(await previewOrganizationUnitCreate({
          form: data, selectedPositionIds: positionsEditor.selectedPositionIds,
          additionalRoleIdsByPositionId: positionsEditor.additionalRoleIdsByPositionId,
        }), '¿Querés crear la Unidad Organizativa?') : undefined),
    schema,
    defaultIsEditing: true,
    mode: 'create',
    registerBeforeClose: false,
  });

  const hasUnsavedChanges = editableForm.hasUnsavedChanges || positionsEditor.isDirty;

  const guard = useOrganizationUnitUnsavedChangesGuard({
    hasUnsavedChanges,
    isSaving: editableForm.isSaving,
    onDiscard: () => {
      editableForm.setFormData(EMPTY_ORGANIZATION_UNIT_FORM);
      editableForm.clearErrors();
      positionsEditor.restore();
    },
  });

  const handleSave = useCallback(async (confirmation?: FormSubmissionConfirmation, dataOverride?: OrganizationUnitFormState) => {
    const saved = await editableForm.handleSave(confirmation, dataOverride);
    if (saved) {
      guard.authorizeSuccessfulSaveClose();
      onCreated?.();
    }
    return saved;
  }, [editableForm.handleSave, guard.authorizeSuccessfulSaveClose, onCreated]);

  return {
    ...editableForm,
    reasonPolicy: resolveReasonPolicy(editableForm.formData),
    handleSave,
    handleCancel: guard.handleCancel,
    selectedPositionIds: positionsEditor.selectedPositionIds,
    additionalRoleIdsByPositionId: positionsEditor.additionalRoleIdsByPositionId,
    initialDiscoveredPositions: positionsEditor.discoveredPositionItems,
    onPositionDiscovered: positionsEditor.registerPositionItem,
    positionsDirty: positionsEditor.isDirty,
    hasUnsavedChanges,
    onSelectedPositionIdsChange: positionsEditor.setSelectedPositionIds,
    onAdditionalRolesChange: positionsEditor.setAdditionalRoles,
  };
}
