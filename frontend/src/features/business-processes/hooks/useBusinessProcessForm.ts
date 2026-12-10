import { useCallback } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { z } from 'zod';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { updateBusinessProcess } from '../api/businessProcessesRepository';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useEditableForm, type UseEditableFormReturn } from '@/shared/hooks/useEditableForm';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import type { EntityId } from '@/shared/entityId';
import type { BusinessProcessFormState, BusinessProcessItem } from '../types/businessProcess.types';
import { useModelReasonPolicies, type ModelReasonOperation } from '@/shared/governed-operations/useModelReasonPolicies';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';

const schema: z.ZodType<BusinessProcessFormState> = z.object({
  companyId: z.custom<EntityId>(
    value => typeof value === 'string' && z.string().uuid().safeParse(value).success,
    'La empresa seleccionada no tiene un identificador válido.',
  ).nullable(),
  code: z.string().trim().min(1, 'El código es obligatorio.').max(64, 'El código no puede superar los 64 caracteres.'),
  name: z.string().trim().min(1, 'El nombre es obligatorio.').max(160, 'El nombre no puede superar los 160 caracteres.'),
  description: z.string().max(1000, 'La descripción no puede superar los 1000 caracteres.'),
  status: z.enum(['Active', 'Inactive']),
  operationReason: z.string().max(4000),
});

const emptyForm: BusinessProcessFormState = {
  companyId: null,
  code: '',
  name: '',
  description: '',
  status: 'Active',
  operationReason: '',
};

function payload(data: BusinessProcessFormState) {
  return {
    ...data,
    companyId: data.companyId,
    code: data.code.trim(),
    name: data.name.trim(),
    description: data.description.trim(),
  };
}

export function useBusinessProcessCreateForm(
  onCreated: (item: BusinessProcessItem) => void,
): UseEditableFormReturn<BusinessProcessFormState> {
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();
  const resolvePolicies = useModelReasonPolicies('BusinessProcess');
  const onSubmit = useCallback(async (data: BusinessProcessFormState) => {
    const created = await runTrackedOperation(
      api.create<BusinessProcessItem>('businessprocesses', payload(data)),
      {
        kind: 'businessProcess',
        action: 'create',
        itemLabel: data.name.trim(),
        errorTitle: 'Error al crear el proceso de negocio',
      },
    );
    if (created === false) throw new Error('No se pudo crear el Proceso de Negocio.');
    await invalidateDomain('businessProcesses');
    onCreated(created);
  }, [invalidateDomain, onCreated, runTrackedOperation]);

  return useEditableForm({ initialValues: emptyForm, onSubmit, schema, defaultIsEditing: true, mode: 'create',
    confirmSubmission: operationReasonConfirmation(() => resolvePolicies(['Create']), data => data.operationReason,
      (data, operationReason) => ({ ...data, operationReason })) });
}

export function useBusinessProcessUpdateForm(
  item: BusinessProcessItem | null | undefined,
  options: { isEditing?: boolean; onIsEditingChange?: (value: boolean) => void } = {},
): UseEditableFormReturn<BusinessProcessFormState> & { prepareEditing: (item: BusinessProcessItem) => void } {
  const invalidateDomain = useInvalidateDomain();
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const resolvePolicies = useModelReasonPolicies('BusinessProcess');
  const { baseline, acceptSaved, prepareEditing, ...editing } = useEditBaseline(item, options);
  const onSubmit = useCallback(async (data: BusinessProcessFormState) => {
    if (!baseline?.id) throw new Error('No se pudo identificar el Proceso de Negocio a editar.');
    const updated = await runTrackedOperation(
      updateBusinessProcess(baseline, payload(data)),
      {
        kind: 'businessProcess',
        action: 'update',
        entityId: String(baseline.id),
        itemLabel: data.name.trim() || baseline.name,
        errorTitle: 'Error al guardar el proceso de negocio',
      },
    );
    if (updated === false) throw new Error('No se pudo guardar el Proceso de Negocio.');
    acceptSaved(updated);
    queryClient.setQueryData(
      DOMAIN_QUERIES.businessProcesses.keys.item(baseline.id),
      updated,
    );
    await invalidateDomain('businessProcesses');
  }, [acceptSaved, invalidateDomain, baseline, queryClient, runTrackedOperation]);

  const form = useEditableForm({
    initialValues: baseline ? {
      companyId: baseline.companyId ?? null,
      code: baseline.code,
      name: baseline.name,
      description: baseline.description,
      status: baseline.status,
      operationReason: '',
    } : emptyForm,
    onSubmit,
    confirmSubmission: operationReasonConfirmation(data => {
      if (!baseline) return null;
      if (baseline.creationPending) return resolvePolicies(['Create']);
      const operations: ModelReasonOperation[] = [];
      if (data.code.trim() !== baseline.code || data.name.trim() !== baseline.name
        || data.description.trim() !== baseline.description || data.companyId !== (baseline.companyId ?? null))
        operations.push('UpdateAttributes');
      if (data.status !== baseline.status) operations.push(data.status === 'Active' ? 'Activate' : 'Deactivate');
      return resolvePolicies(operations);
    }, data => data.operationReason, (data, operationReason) => ({ ...data, operationReason })),
    hasSubmissionChanges: (data, initial) => !isDeepEqual({ ...data, operationReason: '' }, { ...initial, operationReason: '' }),
    schema,
    ...editing,
    defaultIsEditing: false,
    mode: 'edit',
  });
  return { ...form, prepareEditing };
}
