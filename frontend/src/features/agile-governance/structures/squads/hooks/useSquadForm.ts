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
import { createSquad, updateSquad } from '../api/squadsRepository';
import { squadFormAdapter } from '../domain/squad.mappers';
import type { SquadDetail, SquadFormValues } from '../domain/squad.types';

export function useSquadCreate(onCreated?: (item: SquadDetail) => void) {
  const createdItem = useRef<SquadDetail | null>(null);
  const permissions = useCatalogPermissions('AgileSquad');
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: (values: SquadFormValues) => createSquad(
      squadFormAdapter.toCreateRequest(values),
    ),
  });
  const onSubmit = useCallback(async (values: SquadFormValues) => {
    const created = await runTrackedOperation(mutation.mutateAsync(values), {
      kind: 'squad',
      action: 'create',
      itemLabel: values.name.trim(),
      errorTitle: 'Error al crear la Squad',
    });
    if (created === false) throw new Error('No se pudo crear la Squad.');
    await queryClient.invalidateQueries({
      queryKey: DOMAIN_QUERIES.agileStructures.keys.domain,
    });
    await invalidateOrganizationCatalogs(queryClient, ['agile', 'technicalRoles', 'technicalPermissions']);
    createdItem.current = created;
  }, [mutation, queryClient, runTrackedOperation]);
  const form = useEditableForm<SquadFormValues>({
    initialValues: squadFormAdapter.emptyValues,
    onSubmit,
    schema: squadFormAdapter.schema,
    defaultIsEditing: true,
    mode: 'create',
  });
  const reasonPolicies = useModelReasonPolicies('AgileSquad');
  const handleSave = useAgileReasonedSave({
    form,
    schema: squadFormAdapter.schema,
    mode: 'create',
    entityLabel: 'Squad',
    policyFor: () => reasonPolicies(['Create']),
    onSaved: () => { if (createdItem.current) onCreated?.(createdItem.current); },
  });
  const savePermissionDenied = !permissions.create
    || (!permissions.updateValidity && Boolean(form.formData.validity.validFrom || form.formData.validity.validTo));
  return { ...form, handleSave, savePermissionDenied };
}

export function useSquadUpdate(
  item: SquadDetail | null | undefined,
  options: { isEditing?: boolean; onIsEditingChange?: (value: boolean) => void } = {},
) {
  const permissions = useCatalogPermissions('AgileSquad');
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const { baseline, acceptSaved, prepareEditing, ...editing } = useEditBaseline(item, options);
  const onSubmit = useCallback(async (values: SquadFormValues) => {
    if (!baseline) throw new Error('No se pudo identificar la Squad a editar.');
    const request = squadFormAdapter.toUpdateRequest(baseline, values);
    if (!request) return;
    const updated = await runTrackedOperation(updateSquad(baseline, request), {
      kind: 'squad',
      action: 'update',
      entityId: String(baseline.id),
      itemLabel: values.name.trim() || baseline.name,
      errorTitle: 'Error al actualizar la Squad',
    });
    if (updated === false) throw new Error('No se pudo actualizar la Squad.');
    acceptSaved(updated);
    queryClient.setQueryData(DOMAIN_QUERIES.agileSquads.keys.item(baseline.id), updated);
    await queryClient.invalidateQueries({
      queryKey: DOMAIN_QUERIES.agileStructures.keys.domain,
    });
    await invalidateOrganizationCatalogs(queryClient, ['agile', 'technicalRoles', 'technicalPermissions']);
  }, [acceptSaved, baseline, queryClient, runTrackedOperation]);
  const form = useEditableForm<SquadFormValues>({
    initialValues: baseline
      ? squadFormAdapter.fromDetail(baseline)
      : squadFormAdapter.emptyValues,
    onSubmit,
    schema: squadFormAdapter.schema,
    ...editing,
    mode: 'edit',
  });
  const reasonPolicies = useModelReasonPolicies('AgileSquad');
  const handleSave = useAgileReasonedSave({
    form,
    schema: squadFormAdapter.schema,
    mode: 'edit',
    entityLabel: 'Squad',
    policyFor: values => baseline
      ? reasonPolicies(agileModelSaveOperations(baseline.status, values.status,
          Object.keys(squadFormAdapter.toUpdateRequest(baseline, values)?.changes ?? {})))
      : null,
  });
  const changes = baseline && squadFormAdapter.schema.safeParse(form.formData).success
    ? squadFormAdapter.toUpdateRequest(baseline, form.formData)?.changes : undefined;
  const savePermissionDenied = Object.keys(changes ?? {}).some(property => {
    if (isAgileStructureValidityField(property)) return !permissions.updateValidity;
    if (property === 'status') return form.formData.status === 'Activo' ? !permissions.activate : !permissions.deactivate;
    return !permissions.update;
  });
  return { ...form, handleSave, prepareEditing, savePermissionDenied };
}
