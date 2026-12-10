import { useCallback, useEffect, useRef } from 'react';
import { useMutation } from '@tanstack/react-query';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { ApiError } from '@/services/api';
import { FormSubmissionError } from '@/shared/forms/FormSubmissionError';
import { createIntegralPerson, previewIntegralPersonAccounts } from '../../api/personAbmRepository';
import { personFormSchema } from '../domain/personFormSchema';
import {
  EMPTY_PERSON_FORM,
  mapFormValuesToCreateRequest,
} from '../domain/personFormMappers';
import { logicalAccountResolutionSummary, type LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import type { LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';
import type { ReviewFormalLogicalAccounts } from '../../organization/hooks/useFormalLogicalAccountReview';
import type { CreateIntegralPersonRequest, PersonFormValues } from '../domain/personFormTypes';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';

export function usePersonCreateForm(reviewAccounts: ReviewFormalLogicalAccounts, onCreated?: () => void, hasAccountChanges = false) {
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();

  const mutation = useMutation({ mutationFn: createIntegralPerson });
  const policy = useActionExecutionPolicy({ entityType: 'Person', operationType: 'Create' });
  const confirmedRequest = useRef<CreateIntegralPersonRequest | null>(null);
  const mounted = useRef(false);
  useEffect(() => {
    mounted.current = true;
    return () => { mounted.current = false; };
  }, []);
  const confirmReason = operationReasonConfirmation<PersonFormValues>(() => policy.isReady && policy.operationReasonMode
    ? { mode: policy.operationReasonMode, requiredByApproval: policy.operationReasonRequiredByApproval === true } : null,
  data => data.operationReason, (data, operationReason) => ({ ...data, operationReason }));
  const confirmSubmission: typeof confirmReason = async (data, mode, confirmation, updateDraft) => {
    confirmedRequest.current = null;
    if (!policy.isReady || !policy.operationReasonMode) return null;
    const payload = mapFormValuesToCreateRequest(data);
    let decisions: LogicalAccountRequirementDecision[] | undefined;
    let accountRequirements: LogicalAccountRequirementPreview[] = [];
    if (payload.organizationalAssignments.length || payload.laborRoleIds.length || payload.agileRoleAssignments.length) {
      const rows = await previewIntegralPersonAccounts(payload);
      accountRequirements = rows;
      if (!mounted.current) return null;
      const reviewed = await reviewAccounts(rows);
      if (reviewed === null || !mounted.current) return null;
      decisions = reviewed;
    }
    const confirmed = await confirmReason(data, mode, { ...confirmation,
      message: [confirmation?.message ?? '¿Crear esta Identidad?', logicalAccountResolutionSummary(accountRequirements, decisions)].filter(Boolean).join('\n\n') }, updateDraft);
    if (!confirmed || !mounted.current) return null;
    confirmedRequest.current = { ...payload, operationReason: confirmed.operationReason.trim() || null,
      logicalAccountDecisions: decisions };
    return confirmed;
  };
  confirmSubmission.validateConfirmedData = confirmReason.validateConfirmedData;

  const onSubmit = useCallback(
    async (data: PersonFormValues) => {
      const payload = confirmedRequest.current ?? mapFormValuesToCreateRequest(data);
      confirmedRequest.current = null;

      const fullName = [data.firstName, data.lastName].map((part) => part?.trim()).filter(Boolean).join(' ');
      const itemLabel = fullName || 'Nueva identidad';

      let created;
      try {
        created = await runTrackedOperation(mutation.mutateAsync(payload), {
          kind: 'person',
          action: 'create',
          itemLabel,
          errorTitle: 'Error al crear la identidad',
        });
      } catch (error) {
        if (error instanceof ApiError && error.status === 409 && error.payload?.field === 'employeeNumber') {
          const message = error.payload.message || 'Ya existe una Identidad con el legajo indicado.';
          throw new FormSubmissionError(message, { employeeNumber: message });
        }
        throw error;
      }

      if (created === false) throw new Error('No se completó el alta de la Identidad.');
      await invalidateDomain('persons');
      onCreated?.();
    },
    [invalidateDomain, mutation, onCreated, runTrackedOperation],
  );

  return useEditableForm<PersonFormValues>({
    initialValues: EMPTY_PERSON_FORM,
    onSubmit,
    confirmSubmission,
    schema: personFormSchema,
    defaultIsEditing: true,
    mode: 'create',
    hasAdditionalChanges: hasAccountChanges,
  });
}
