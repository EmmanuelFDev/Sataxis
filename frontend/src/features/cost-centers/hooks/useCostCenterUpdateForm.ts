import { useCallback, useMemo } from 'react';
import { z } from 'zod';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { updateCostCenter } from '../api/costCentersRepository';
import {
  costCenterFormSchema,
  type CostCenterFormState,
} from '../domain/costCenterFormSchema';
import {
  EMPTY_COST_CENTER_FORM,
  mapCostCenterFormToPayload,
  mapCostCenterToForm,
} from '../domain/costCenterMapper';
import type { CostCenter } from '../domain/costCenterTypes';
import { mapCostCenterSubmissionError } from './costCenterSubmissionError';
import { useCostCenterReasonPolicy } from './useCostCenterReasonPolicy';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';

export interface UseCostCenterUpdateFormOptions {
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
}

export function useCostCenterUpdateForm(
  item: CostCenter | null | undefined,
  options: UseCostCenterUpdateFormOptions = {},
) {
  const invalidateDomain = useInvalidateDomain();
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const { baseline, acceptSaved, prepareEditing, ...editing } = useEditBaseline(item, options);
  const resolveReasonPolicy = useCostCenterReasonPolicy();
  const schema = useMemo(() => costCenterFormSchema.superRefine((draft, context) => {
    const policy = resolveReasonPolicy(draft, baseline);
    if (!policy) context.addIssue({ code: z.ZodIssueCode.custom, path: ['operationReason'], message: 'No se pudo consultar la regla de Motivo.' });
  }), [baseline, resolveReasonPolicy]);
  const mutation = useMutation({
    mutationFn: ({ current, form }: { current: CostCenter; form: CostCenterFormState }) =>
      updateCostCenter(current.id, current, mapCostCenterFormToPayload(form)),
  });

  const onSubmit = useCallback(async (data: CostCenterFormState) => {
    if (!baseline) {
      throw new Error('No se pudo identificar el centro de costo a editar.');
    }

    let updated;
    try {
      updated = await runTrackedOperation(
        mutation.mutateAsync({ current: baseline, form: data }),
        {
          kind: 'costCenter',
          action: 'update',
          entityId: String(baseline.id),
          itemLabel: data.name.trim() || baseline.name,
          errorTitle: 'Error al guardar el centro de costo',
        },
      );
    } catch (error) {
      throw mapCostCenterSubmissionError(error, data.selectedPersonIds);
    }

    if (updated === false) {
      throw new Error('No se pudo guardar el Centro de Costo.');
    }
    acceptSaved(updated);
    queryClient.setQueryData(
      DOMAIN_QUERIES.costCenters.keys.item(baseline.id),
      updated,
    );
    await Promise.all([
      invalidateDomain('costCenters'),
      invalidateDomain('persons', { refreshPrimary: false }),
    ]);
  }, [acceptSaved, invalidateDomain, baseline, mutation, queryClient, runTrackedOperation]);

  const form = useEditableForm<CostCenterFormState>({
    initialValues: baseline ? mapCostCenterToForm(baseline) : EMPTY_COST_CENTER_FORM,
    onSubmit,
    confirmSubmission: operationReasonConfirmation(data => resolveReasonPolicy(data, baseline), data => data.operationReason ?? '',
      (data, operationReason) => ({ ...data, operationReason })),
    hasSubmissionChanges: (data, initial) => !isDeepEqual({ ...data, operationReason: '' }, { ...initial, operationReason: '' }),
    schema,
    ...editing,
    mode: 'edit',
  });
  return { ...form, prepareEditing, reasonPolicy: resolveReasonPolicy(form.formData, baseline) };
}
