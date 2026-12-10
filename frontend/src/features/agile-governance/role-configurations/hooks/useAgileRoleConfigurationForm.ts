import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useCallback } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useGrantedResourcePermissions, useRefreshResourcePermissionsWhileEditing } from '@/features/auth/AuthContext';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useAgileReasonedSave } from '../../shared/hooks/useAgileReasonedSave';
import { useAgileRoleConfigurationReasonPolicy } from './useAgileRoleConfigurationReasonPolicy';
import {
  createAgileRoleConfiguration,
  patchAgileRoleConfiguration,
} from '../api/agileRoleConfigurationsRepository';
import { agileRoleConfigurationFormSchema } from '../domain/agileRoleConfiguration.schema';
import {
  agileRoleConfigurationFormFromDetail,
  agileRoleConfigurationOperations,
  agileRoleConfigurationCreateRequest,
  agileRoleConfigurationPatch,
  EMPTY_AGILE_ROLE_CONFIGURATION_FORM,
  enrichAgileRoleConfiguration,
} from '../domain/agileRoleConfiguration.mappers';
import type {
  AgileRoleConfigurationDetail,
  AgileRoleConfigurationFormValues,
} from '../domain/agileRoleConfiguration.types';

async function invalidateConfigurationDomains(queryClient: ReturnType<typeof useQueryClient>) {
  await Promise.all([
    queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileRoleConfigurations.keys.domain }),
    queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileRoles.keys.domain }),
    queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileStructures.keys.domain }),
  ]);
  await invalidateOrganizationCatalogs(queryClient, ['persons', 'agile', 'technicalRoles', 'technicalPermissions']);
}

function canSubmitConfiguration(grants: readonly string[] | undefined, baseline: AgileRoleConfigurationDetail | null,
  values: AgileRoleConfigurationFormValues) {
  return grants?.includes('AgileRole.Read') === true
    && agileRoleConfigurationOperations(baseline, values).every(operation => grants.includes(`AgileRole.${operation}`));
}

export function useAgileRoleConfigurationCreateForm(
  onCreated?: () => void,
  initialValues: AgileRoleConfigurationFormValues = EMPTY_AGILE_ROLE_CONFIGURATION_FORM,
  options: { blockStateChanges?: boolean } = {},
) {
  const grants = useGrantedResourcePermissions();
  const canSubmit = (values: AgileRoleConfigurationFormValues) => canSubmitConfiguration(grants, null, values);
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({ mutationFn: createAgileRoleConfiguration });
  const onSubmit = useCallback(async (values: AgileRoleConfigurationFormValues) => {
    const label = values.agileRole?.name || values.structure?.name || undefined;
    const created = await runTrackedOperation(
      mutation.mutateAsync(agileRoleConfigurationCreateRequest(values)),
      {
        kind: 'roleConfiguration',
        action: 'create',
        itemLabel: label,
        errorTitle: 'Error al crear la configuración del Rol Agile',
      },
    );
    if (created === false) throw new Error('No se pudo crear la configuración de Rol Agile.');
    await invalidateConfigurationDomains(queryClient);
  }, [mutation, queryClient, runTrackedOperation]);
  const form = useEditableForm({
    initialValues,
    onSubmit,
    canSubmit,
    schema: agileRoleConfigurationFormSchema,
    defaultIsEditing: true,
    mode: 'create',
    blockStateChanges: options.blockStateChanges,
  });
  useRefreshResourcePermissionsWhileEditing(form.isEditing);
  const reasonPolicy = useAgileRoleConfigurationReasonPolicy();
  const handleSave = useAgileReasonedSave({
    form,
    schema: agileRoleConfigurationFormSchema,
    mode: 'create',
    entityLabel: 'configuración de Rol Agile',
    policyFor: values => canSubmit(values) ? reasonPolicy(null, values) : null,
    onSaved: onCreated,
  });
  return { ...form, handleSave, savePermissionDenied: !canSubmit(form.formData) };
}

export function useAgileRoleConfigurationUpdateForm(
  item: AgileRoleConfigurationDetail | null | undefined,
  options: { isEditing?: boolean; onIsEditingChange?: (value: boolean) => void; blockStateChanges?: boolean } = {},
) {
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const { baseline, acceptSaved, prepareEditing, ...editing } = useEditBaseline(item, options);
  const grants = useGrantedResourcePermissions();
  const canSubmit = (values: AgileRoleConfigurationFormValues) => Boolean(baseline && canSubmitConfiguration(grants, baseline, values));
  const schema = agileRoleConfigurationFormSchema;
  const onSubmit = useCallback(async (values: AgileRoleConfigurationFormValues) => {
    if (!baseline) throw new Error('No se pudo identificar la configuración a editar.');
    const patch = agileRoleConfigurationPatch(baseline, values);
    if (!patch) return;
    const saved = await runTrackedOperation(
      patchAgileRoleConfiguration(baseline.id, patch),
      {
        kind: 'roleConfiguration',
        action: 'update',
        entityId: String(baseline.id),
        itemLabel: `${baseline.agileRoleName} · ${baseline.structureName}`,
        errorTitle: 'Error al actualizar la configuración del Rol Agile',
      },
    );
    if (saved === false) throw new Error('No se pudo actualizar la configuración.');
    const updated = enrichAgileRoleConfiguration(
      saved,
      values.technicalRoles,
      values.technicalPermissions,
    );
    acceptSaved(updated);
    queryClient.setQueryData(DOMAIN_QUERIES.agileRoleConfigurations.keys.item(saved.id), updated);
    await invalidateConfigurationDomains(queryClient);
  }, [acceptSaved, baseline, queryClient, runTrackedOperation]);
  const form = useEditableForm({
    initialValues: baseline
      ? agileRoleConfigurationFormFromDetail(baseline)
      : EMPTY_AGILE_ROLE_CONFIGURATION_FORM,
    onSubmit,
    canSubmit,
    schema,
    ...editing,
    mode: 'edit',
    blockStateChanges: options.blockStateChanges,
  });
  useRefreshResourcePermissionsWhileEditing(form.isEditing);
  const reasonPolicy = useAgileRoleConfigurationReasonPolicy();
  const handleSave = useAgileReasonedSave({
    form,
    schema,
    mode: 'edit',
    entityLabel: 'configuración de Rol Agile',
    policyFor: values => baseline && canSubmit(values) ? reasonPolicy(baseline, values) : null,
  });
  return { ...form, handleSave, prepareEditing, baselineStatus: baseline?.status,
    savePermissionDenied: Boolean(baseline && !canSubmit(form.formData)) };
}
