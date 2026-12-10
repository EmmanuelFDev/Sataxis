import { useCallback, useMemo } from 'react';
import { z } from 'zod';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { createCostCenter } from '../api/costCentersRepository';
import {
  costCenterFormSchema,
  type CostCenterFormState,
} from '../domain/costCenterFormSchema';
import {
  EMPTY_COST_CENTER_FORM,
  mapCostCenterFormToPayload,
} from '../domain/costCenterMapper';
import type { CostCenter } from '../domain/costCenterTypes';
import { mapCostCenterSubmissionError } from './costCenterSubmissionError';
import { useCostCenterReasonPolicy } from './useCostCenterReasonPolicy';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';

export function useCostCenterCreateForm(onCreated?: (item: CostCenter) => void) {
  const queryClient = useQueryClient();
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({ mutationFn: createCostCenter });
  const resolveReasonPolicy = useCostCenterReasonPolicy();
  const schema = useMemo(() => costCenterFormSchema.superRefine((draft, context) => {
    const policy = resolveReasonPolicy(draft);
    if (!policy) context.addIssue({ code: z.ZodIssueCode.custom, path: ['operationReason'], message: 'No se pudo consultar la regla de Motivo.' });
  }), [resolveReasonPolicy]);

  const onSubmit = useCallback(async (data: CostCenterFormState) => {
    const payload = mapCostCenterFormToPayload(data);
    let created;
    try {
      created = await runTrackedOperation(mutation.mutateAsync(payload), {
        kind: 'costCenter',
        action: 'create',
        itemLabel: payload.name.trim(),
        errorTitle: 'Error al crear el centro de costo',
      });
    } catch (error) {
      throw mapCostCenterSubmissionError(error, data.selectedPersonIds);
    }

    if (created === false) throw new Error('No se pudo crear el Centro de Costo.');
    if (created && typeof created === 'object' && 'id' in created) {
      queryClient.setQueryData(DOMAIN_QUERIES.costCenters.keys.item(created.id), created);
    }
    await Promise.all([
      invalidateDomain('costCenters'),
      invalidateDomain('persons', { refreshPrimary: false }),
    ]);
    onCreated?.(created);
  }, [invalidateDomain, mutation, onCreated, queryClient, runTrackedOperation]);

  const form = useEditableForm<CostCenterFormState>({
    initialValues: EMPTY_COST_CENTER_FORM,
    onSubmit,
    confirmSubmission: operationReasonConfirmation(resolveReasonPolicy, data => data.operationReason ?? '',
      (data, operationReason) => ({ ...data, operationReason })),
    schema,
    defaultIsEditing: true,
    mode: 'create',
  });
  return { ...form, reasonPolicy: resolveReasonPolicy(form.formData) };
}
