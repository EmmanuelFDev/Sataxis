import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useCallback, useRef } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useAgileReasonedSave } from '../../../shared/hooks/useAgileReasonedSave';
import { useModelReasonPolicies } from '@/shared/governed-operations/useModelReasonPolicies';
import { agileModelSaveOperations, isAgileStructureValidityField } from '../../../shared/domain/agileReasonOperations';
import { createTribe, updateTribe } from '../api/tribesRepository';
import { tribeFormAdapter } from '../domain/tribe.mappers';
import type { TribeDetail, TribeFormValues } from '../domain/tribe.types';

export function useTribeCreate(onCreated?: (item: TribeDetail) => void) {
  const createdItem = useRef<TribeDetail | null>(null);
  const permissions = useCatalogPermissions('AgileTribe');
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: (values: TribeFormValues) => createTribe(tribeFormAdapter.toCreateRequest(values)),
  });
  const onSubmit = useCallback(async (values: TribeFormValues) => {
    const created = await runTrackedOperation(mutation.mutateAsync(values), {
      kind: 'tribe',
      action: 'create',
      itemLabel: values.name.trim(),
      errorTitle: 'Error al crear la Tribe',
    });
    if (created === false) throw new Error('No se pudo crear la Tribe.');
    await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileStructures.keys.domain });
    await invalidateOrganizationCatalogs(queryClient, ['agile', 'technicalRoles', 'technicalPermissions']);
    createdItem.current = created;
  }, [mutation, queryClient, runTrackedOperation]);

  const form = useEditableForm<TribeFormValues>({
    initialValues: tribeFormAdapter.emptyValues,
    onSubmit,
    schema: tribeFormAdapter.schema,
    defaultIsEditing: true,
    mode: 'create',
  });
  const reasonPolicies = useModelReasonPolicies('AgileTribe');
  const handleSave = useAgileReasonedSave({
    form,
    schema: tribeFormAdapter.schema,
    mode: 'create',
    entityLabel: 'Tribe',
    policyFor: () => reasonPolicies(['Create']),
    onSaved: () => { if (createdItem.current) onCreated?.(createdItem.current); },
  });
  const savePermissionDenied = !permissions.create
    || (!permissions.updateValidity && Boolean(form.formData.validity.validFrom || form.formData.validity.validTo));
  return { ...form, handleSave, savePermissionDenied };
}

export function useTribeUpdate(
  item: TribeDetail | null | undefined,
  options: { isEditing?: boolean; onIsEditingChange?: (value: boolean) => void } = {},
) {
  const permissions = useCatalogPermissions('AgileTribe');
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const { baseline, acceptSaved, prepareEditing, ...editing } = useEditBaseline(item, options);
  const onSubmit = useCallback(async (values: TribeFormValues) => {
    if (!baseline) throw new Error('No se pudo identificar la Tribe a editar.');
    const request = tribeFormAdapter.toUpdateRequest(baseline, values);
    if (!request) return;
    const updated = await runTrackedOperation(updateTribe(baseline, request), {
      kind: 'tribe',
      action: 'update',
      entityId: String(baseline.id),
      itemLabel: values.name.trim() || baseline.name,
      errorTitle: 'Error al actualizar la Tribe',
    });
    if (updated === false) throw new Error('No se pudo actualizar la Tribe.');
    acceptSaved(updated);
    queryClient.setQueryData(DOMAIN_QUERIES.agileTribes.keys.item(baseline.id), updated);
    await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileStructures.keys.domain });
    await invalidateOrganizationCatalogs(queryClient, ['agile', 'technicalRoles', 'technicalPermissions']);
  }, [acceptSaved, baseline, queryClient, runTrackedOperation]);

  const form = useEditableForm<TribeFormValues>({
    initialValues: baseline ? tribeFormAdapter.fromDetail(baseline) : tribeFormAdapter.emptyValues,
    onSubmit,
    schema: tribeFormAdapter.schema,
    ...editing,
    mode: 'edit',
  });
  const reasonPolicies = useModelReasonPolicies('AgileTribe');
  const handleSave = useAgileReasonedSave({
    form,
    schema: tribeFormAdapter.schema,
    mode: 'edit',
    entityLabel: 'Tribe',
    policyFor: values => baseline
      ? reasonPolicies(agileModelSaveOperations(baseline.status, values.status,
          Object.keys(tribeFormAdapter.toUpdateRequest(baseline, values)?.changes ?? {})))
      : null,
  });
  const changes = baseline && tribeFormAdapter.schema.safeParse(form.formData).success
    ? tribeFormAdapter.toUpdateRequest(baseline, form.formData)?.changes : undefined;
  const savePermissionDenied = Object.keys(changes ?? {}).some(property => {
    if (isAgileStructureValidityField(property)) return !permissions.updateValidity;
    if (property === 'status') return form.formData.status === 'Activo' ? !permissions.activate : !permissions.deactivate;
    return !permissions.update;
  });
  return { ...form, handleSave, prepareEditing, savePermissionDenied };
}
