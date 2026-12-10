import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useCallback, useRef } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useAgileReasonedSave } from '../../../shared/hooks/useAgileReasonedSave';
import { useModelReasonPolicies } from '@/shared/governed-operations/useModelReasonPolicies';
import { agileModelSaveOperations } from '../../../shared/domain/agileReasonOperations';
import { createGuild, updateGuild } from '../api/guildsRepository';
import { guildFormAdapter } from '../domain/guild.mappers';
import type { GuildDetail, GuildFormValues } from '../domain/guild.types';

export function useGuildCreate(onCreated?: (item: GuildDetail) => void) {
  const createdItem = useRef<GuildDetail | null>(null);
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: (values: GuildFormValues) =>
      createGuild(guildFormAdapter.toCreateRequest(values)),
  });

  const onSubmit = useCallback(
    async (values: GuildFormValues) => {
      const created = await runTrackedOperation(mutation.mutateAsync(values), {
        kind: 'guild',
        action: 'create',
        itemLabel: values.name.trim(),
        errorTitle: 'Error al crear la Guild',
      });

      if (created === false) throw new Error('No se pudo crear la Guild.');

      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.agileStructures.keys.domain,
      });

      await invalidateOrganizationCatalogs(queryClient, ['agile', 'technicalRoles', 'technicalPermissions']);
      createdItem.current = created;
    },
    [mutation, queryClient, runTrackedOperation],
  );

  const form = useEditableForm<GuildFormValues>({
    initialValues: guildFormAdapter.emptyValues,
    onSubmit,
    schema: guildFormAdapter.schema,
    defaultIsEditing: true,
    mode: 'create',
  });
  const reasonPolicies = useModelReasonPolicies('AgileGuild');
  const handleSave = useAgileReasonedSave({
    form,
    schema: guildFormAdapter.schema,
    mode: 'create',
    entityLabel: 'Guild',
    policyFor: () => reasonPolicies(['Create']),
    onSaved: () => { if (createdItem.current) onCreated?.(createdItem.current); },
  });

  return { ...form, handleSave };
}

interface UseGuildUpdateOptions {
  isEditing?: boolean;
  onIsEditingChange?: (value: boolean) => void;
}

export function useGuildUpdate(
  item: GuildDetail | null | undefined,
  options: UseGuildUpdateOptions = {},
) {
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const { baseline, acceptSaved, prepareEditing, ...editing } = useEditBaseline(item, options);

  const onSubmit = useCallback(
    async (values: GuildFormValues) => {
      if (!baseline) {
        throw new Error('No se pudo identificar la Guild a editar.');
      }

      const request = guildFormAdapter.toUpdateRequest(baseline, values);
      if (!request) return;

      const updated = await runTrackedOperation(updateGuild(baseline, request), {
        kind: 'guild',
        action: 'update',
        entityId: String(baseline.id),
        itemLabel: values.name.trim() || baseline.name,
        errorTitle: 'Error al actualizar la Guild',
      });

      if (updated === false) {
        throw new Error('No se pudo actualizar la Guild.');
      }

      acceptSaved(updated);
      queryClient.setQueryData(
        DOMAIN_QUERIES.agileGuilds.keys.item(baseline.id),
        updated,
      );
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.agileStructures.keys.domain,
      });
      await invalidateOrganizationCatalogs(queryClient, ['agile', 'technicalRoles', 'technicalPermissions']);
    },
    [acceptSaved, baseline, queryClient, runTrackedOperation],
  );

  const form = useEditableForm<GuildFormValues>({
    initialValues: baseline
      ? guildFormAdapter.fromDetail(baseline)
      : guildFormAdapter.emptyValues,
    onSubmit,
    schema: guildFormAdapter.schema,
    ...editing,
    mode: 'edit',
  });
  const reasonPolicies = useModelReasonPolicies('AgileGuild');
  const handleSave = useAgileReasonedSave({
    form,
    schema: guildFormAdapter.schema,
    mode: 'edit',
    entityLabel: 'Guild',
    policyFor: values => baseline
      ? reasonPolicies(agileModelSaveOperations(baseline.status, values.status,
          Object.keys(guildFormAdapter.toUpdateRequest(baseline, values)?.changes ?? {})))
      : null,
  });

  return { ...form, handleSave, prepareEditing };
}
