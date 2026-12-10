import { useCallback, useMemo } from 'react';
import { z } from 'zod';
import { api } from '@/services/api';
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

const INITIAL_FORM: OrganizationUnitTypeFormState = {
  code: '',
  name: '',
  description: '',
  companyId: null,
  status: 'Active',
  operationReason: '',
};

export function useOrganizationUnitTypeCreateForm(
  onCreated: (item: OrganizationUnitTypeItem) => void
): UseEditableFormReturn<OrganizationUnitTypeFormState> & { reasonPolicy: ReturnType<ReturnType<typeof useOrganizationUnitTypeReasonPolicy>> } {
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();
  const { schema } = useOrganizationUnitTypeValidation();
  const resolveReasonPolicy = useOrganizationUnitTypeReasonPolicy();
  const guardedSchema = useMemo(() => schema.superRefine((draft, context) => {
    const policy = resolveReasonPolicy(draft);
    if (!policy) context.addIssue({ code: z.ZodIssueCode.custom, path: ['operationReason'], message: 'No se pudo consultar la regla de Motivo.' });
  }), [schema, resolveReasonPolicy]);

  const onSubmit = useCallback(
    async (data: OrganizationUnitTypeFormState) => {
      const payload = {
        code: data.code.trim(),
        name: data.name.trim(),
        description: data.description.trim(),
        companyId: null,
        status: data.status,
        operationReason: data.operationReason?.trim() || null,
      };

      const created = await runTrackedOperation(
        api.create<OrganizationUnitTypeItem>(
          'organizationunittypes',
          payload
        ),
        {
          kind: 'organizationUnitType',
          action: 'create',
          itemLabel: payload.name,
          errorTitle: 'Error al crear el tipo de unidad',
        },
      );

      if (created === false) throw new Error('No se pudo crear el Tipo de Unidad.');
      await invalidateDomain('organizationUnitTypes');
      onCreated(created);
    },
    [invalidateDomain, onCreated, runTrackedOperation]
  );

  const form = useEditableForm<OrganizationUnitTypeFormState>({
    initialValues: INITIAL_FORM,
    onSubmit,
    confirmSubmission: operationReasonConfirmation(resolveReasonPolicy, data => data.operationReason ?? '',
      (data, operationReason) => ({ ...data, operationReason })),
    schema: guardedSchema,
    defaultIsEditing: true,
    mode: 'create',
  });
  return { ...form, reasonPolicy: resolveReasonPolicy(form.formData) };
}
