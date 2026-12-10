import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useCallback, useRef } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useGrantedResourcePermissions, useRefreshResourcePermissionsWhileEditing } from '@/features/auth/AuthContext';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useAgileReasonedSave } from '../../shared/hooks/useAgileReasonedSave';
import { useModelReasonPolicies } from '@/shared/governed-operations/useModelReasonPolicies';
import { agileModelSaveOperations } from '../../shared/domain/agileReasonOperations';
import { createAgileRole, updateAgileRole } from '../api/agileRolesRepository';
import { agileRoleFormSchema } from '../domain/agileRole.schema';
import {
  agileRoleCreateRequest,
  agileRoleFormFromDetail,
  agileRoleUpdateRequest,
  EMPTY_AGILE_ROLE_FORM,
} from '../domain/agileRole.mappers';
import type { AgileRoleDetail, AgileRoleFormValues } from '../domain/agileRole.types';

export function useAgileRoleCreateForm(onCreated?: (item: AgileRoleDetail) => void) {
  const grants = useGrantedResourcePermissions();
  const canCreate = grants?.includes('AgileRole.Read') === true && grants.includes('AgileRole.Create');
  const createdItem = useRef<AgileRoleDetail | null>(null);
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({ mutationFn: createAgileRole });
  const onSubmit = useCallback(async (values: AgileRoleFormValues) => {
    const created = await runTrackedOperation(mutation.mutateAsync(agileRoleCreateRequest(values)), {
      kind: 'agileRole',
      action: 'create',
      itemLabel: values.name.trim(),
      errorTitle: 'Error al crear el Rol Agile',
    });
    if (created === false) throw new Error('No se pudo crear el Rol Agile.');
    await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileRoles.keys.domain });
    await invalidateOrganizationCatalogs(queryClient, ['agile', 'technicalRoles', 'technicalPermissions']);
    createdItem.current = created;
  }, [mutation, queryClient, runTrackedOperation]);
  const form = useEditableForm({
    initialValues: EMPTY_AGILE_ROLE_FORM,
    onSubmit,
    canSubmit: () => canCreate,
    schema: agileRoleFormSchema,
    defaultIsEditing: true,
    mode: 'create',
  });
  useRefreshResourcePermissionsWhileEditing(form.isEditing);
  const reasonPolicies = useModelReasonPolicies('AgileRole');
  const handleSave = useAgileReasonedSave({
    form,
    schema: agileRoleFormSchema,
    mode: 'create',
    entityLabel: 'Rol Agile',
    policyFor: () => canCreate ? reasonPolicies(['Create']) : null,
    onSaved: () => { if (createdItem.current) onCreated?.(createdItem.current); },
  });
  return { ...form, handleSave, savePermissionDenied: !canCreate };
}

export function useAgileRoleUpdateForm(
  item: AgileRoleDetail | null | undefined,
  options: { isEditing?: boolean; onIsEditingChange?: (value: boolean) => void } = {},
) {
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const { baseline, acceptSaved, prepareEditing, ...editing } = useEditBaseline(item, options);
  const grants = useGrantedResourcePermissions();
  const operationsFor = (before: AgileRoleDetail, values: AgileRoleFormValues) => agileModelSaveOperations(
    before.status, values.status, Object.keys(agileRoleUpdateRequest(before, values)?.changes ?? {}));
  const canSubmit = (values: AgileRoleFormValues) => Boolean(baseline && grants?.includes('AgileRole.Read')
    && operationsFor(baseline, values).every(operation => grants.includes(`AgileRole.${operation}`)));
  const onSubmit = useCallback(async (values: AgileRoleFormValues) => {
    if (!baseline) throw new Error('No se pudo identificar el Rol Agile a editar.');
    const request = agileRoleUpdateRequest(baseline, values);
    if (!request) return;
    const updated = await runTrackedOperation(updateAgileRole(baseline.id, request), {
      kind: 'agileRole',
      action: 'update',
      entityId: String(baseline.id),
      itemLabel: values.name.trim() || baseline.name,
      errorTitle: 'Error al actualizar el Rol Agile',
    });
    if (updated === false) throw new Error('No se pudo actualizar el Rol Agile.');
    acceptSaved(updated);
    queryClient.setQueryData(DOMAIN_QUERIES.agileRoles.keys.item(baseline.id), updated);
    await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileRoles.keys.domain });
    await invalidateOrganizationCatalogs(queryClient, ['agile', 'technicalRoles', 'technicalPermissions']);
  }, [acceptSaved, baseline, queryClient, runTrackedOperation]);
  const form = useEditableForm({
    initialValues: baseline ? agileRoleFormFromDetail(baseline) : EMPTY_AGILE_ROLE_FORM,
    onSubmit,
    canSubmit,
    schema: agileRoleFormSchema,
    ...editing,
    mode: 'edit',
  });
  useRefreshResourcePermissionsWhileEditing(form.isEditing);
  const reasonPolicies = useModelReasonPolicies('AgileRole');
  const handleSave = useAgileReasonedSave({
    form,
    schema: agileRoleFormSchema,
    mode: 'edit',
    entityLabel: 'Rol Agile',
    policyFor: values => baseline && canSubmit(values) ? reasonPolicies(operationsFor(baseline, values)) : null,
  });
  return { ...form, handleSave, prepareEditing, baselineStatus: baseline?.status,
    savePermissionDenied: Boolean(baseline && !canSubmit(form.formData)) };
}
