import { useCallback, useMemo } from 'react';
import { z } from 'zod';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { updateOrganizationUnitType } from '../api/organizationUnitTypeUpdate';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useEditableForm, type UseEditableFormReturn } from '@/shared/hooks/useEditableForm';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import type {
  OrganizationUnitTypeItem,
  OrganizationUnitTypeFormState,
} from '../types/organizationUnitType.types';
import { useOrganizationUnitTypeValidation } from './useOrganizationUnitTypeValidation';
import { useOrganizationUnitTypeReasonPolicy } from './useOrganizationUnitTypeReasonPolicy';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';

function itemToFormState(item?: OrganizationUnitTypeItem | null): OrganizationUnitTypeFormState {
  return {
    code: item?.code ?? '',
    name: item?.name ?? '',
    description: item?.description ?? '',
    companyId: item?.companyId ?? null,
    status: item?.status ?? 'Active',
    operationReason: '',
  };
}

export function useOrganizationUnitTypeUpdateForm(
  item?: OrganizationUnitTypeItem | null,
  options: {
    defaultIsEditing?: boolean;
    isEditing?: boolean;
    onIsEditingChange?: (val: boolean) => void;
  } = {}
): UseEditableFormReturn<OrganizationUnitTypeFormState> & { prepareEditing: (item: OrganizationUnitTypeItem) => void; reasonPolicy: ReturnType<ReturnType<typeof useOrganizationUnitTypeReasonPolicy>> } {
  const invalidateDomain = useInvalidateDomain();
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const { schema } = useOrganizationUnitTypeValidation();
  const { baseline, acceptSaved, prepareEditing, ...editing } = useEditBaseline(item, options);
  const resolveReasonPolicy = useOrganizationUnitTypeReasonPolicy();
  const guardedSchema = useMemo(() => schema.superRefine((draft, context) => {
    const policy = resolveReasonPolicy(draft, baseline);
    if (!policy) context.addIssue({ code: z.ZodIssueCode.custom, path: ['operationReason'], message: 'No se pudo consultar la regla de Motivo.' });
  }), [baseline, schema, resolveReasonPolicy]);

  const onSubmit = useCallback(
    async (data: OrganizationUnitTypeFormState) => {
      if (!baseline?.id) throw new Error('No se pudo identificar el Tipo de Unidad a editar.');
      const payload = {
        code: data.code.trim(),
        name: data.name.trim(),
        description: data.description.trim(),
        companyId: data.companyId,
        status: data.status,
        operationReason: data.operationReason,
      };

      const updated = await runTrackedOperation(
        updateOrganizationUnitType(baseline, payload),
        {
          kind: 'organizationUnitType',
          action: 'update',
          entityId: String(baseline.id),
          itemLabel: payload.name || baseline.name,
          errorTitle: 'Error al guardar los cambios',
        },
      );

      if (updated === false) throw new Error('No se pudo guardar el Tipo de Unidad.');
      acceptSaved(updated);
      queryClient.setQueryData(
        DOMAIN_QUERIES.organizationUnitTypes.keys.item(baseline.id),
        updated,
      );
      await invalidateDomain('organizationUnitTypes');
    },
    [acceptSaved, invalidateDomain, baseline, queryClient, runTrackedOperation]
  );

  const form = useEditableForm<OrganizationUnitTypeFormState>({
    initialValues: itemToFormState(baseline),
    onSubmit,
    confirmSubmission: operationReasonConfirmation(data => resolveReasonPolicy(data, baseline), data => data.operationReason ?? '',
      (data, operationReason) => ({ ...data, operationReason })),
    hasSubmissionChanges: (data, initial) => !isDeepEqual({ ...data, operationReason: '' }, { ...initial, operationReason: '' }),
    schema: guardedSchema,
    defaultIsEditing: options.defaultIsEditing ?? false,
    ...editing,
    mode: 'edit',
  });
  return { ...form, prepareEditing, reasonPolicy: resolveReasonPolicy(form.formData, baseline) };
}
