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
import { createChapter, updateChapter } from '../api/chaptersRepository';
import { chapterFormAdapter } from '../domain/chapter.mappers';
import type { ChapterDetail, ChapterFormValues } from '../domain/chapter.types';

export function useChapterCreate(onCreated?: (item: ChapterDetail) => void) {
  const createdItem = useRef<ChapterDetail | null>(null);
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: (values: ChapterFormValues) => createChapter(
      chapterFormAdapter.toCreateRequest(values),
    ),
  });
  const onSubmit = useCallback(async (values: ChapterFormValues) => {
    const created = await runTrackedOperation(mutation.mutateAsync(values), {
      kind: 'chapter',
      action: 'create',
      itemLabel: values.name.trim(),
      errorTitle: 'Error al crear el Chapter',
    });
    if (created === false) throw new Error('No se pudo crear el Chapter.');
    await queryClient.invalidateQueries({
      queryKey: DOMAIN_QUERIES.agileStructures.keys.domain,
    });
    await invalidateOrganizationCatalogs(queryClient, ['agile', 'technicalRoles', 'technicalPermissions']);
    createdItem.current = created;
  }, [mutation, queryClient, runTrackedOperation]);
  const form = useEditableForm<ChapterFormValues>({
    initialValues: chapterFormAdapter.emptyValues,
    onSubmit,
    schema: chapterFormAdapter.schema,
    defaultIsEditing: true,
    mode: 'create',
  });
  const reasonPolicies = useModelReasonPolicies('AgileChapter');
  const handleSave = useAgileReasonedSave({
    form,
    schema: chapterFormAdapter.schema,
    mode: 'create',
    entityLabel: 'Chapter',
    policyFor: () => reasonPolicies(['Create']),
    onSaved: () => { if (createdItem.current) onCreated?.(createdItem.current); },
  });
  return { ...form, handleSave };
}

export function useChapterUpdate(
  item: ChapterDetail | null | undefined,
  options: { isEditing?: boolean; onIsEditingChange?: (value: boolean) => void } = {},
) {
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const { baseline, acceptSaved, prepareEditing, ...editing } = useEditBaseline(item, options);
  const onSubmit = useCallback(async (values: ChapterFormValues) => {
    if (!baseline) throw new Error('No se pudo identificar el Chapter a editar.');
    const request = chapterFormAdapter.toUpdateRequest(baseline, values);
    if (!request) return;
    const updated = await runTrackedOperation(updateChapter(baseline, request), {
      kind: 'chapter',
      action: 'update',
      entityId: String(baseline.id),
      itemLabel: values.name.trim() || baseline.name,
      errorTitle: 'Error al actualizar el Chapter',
    });
    if (updated === false) throw new Error('No se pudo actualizar el Chapter.');
    acceptSaved(updated);
    queryClient.setQueryData(DOMAIN_QUERIES.agileChapters.keys.item(baseline.id), updated);
    await queryClient.invalidateQueries({
      queryKey: DOMAIN_QUERIES.agileStructures.keys.domain,
    });
    await invalidateOrganizationCatalogs(queryClient, ['agile', 'technicalRoles', 'technicalPermissions']);
  }, [acceptSaved, baseline, queryClient, runTrackedOperation]);
  const form = useEditableForm<ChapterFormValues>({
    initialValues: baseline
      ? chapterFormAdapter.fromDetail(baseline)
      : chapterFormAdapter.emptyValues,
    onSubmit,
    schema: chapterFormAdapter.schema,
    ...editing,
    mode: 'edit',
  });
  const reasonPolicies = useModelReasonPolicies('AgileChapter');
  const handleSave = useAgileReasonedSave({
    form,
    schema: chapterFormAdapter.schema,
    mode: 'edit',
    entityLabel: 'Chapter',
    policyFor: values => baseline
      ? reasonPolicies(agileModelSaveOperations(baseline.status, values.status,
          Object.keys(chapterFormAdapter.toUpdateRequest(baseline, values)?.changes ?? {})))
      : null,
  });
  return { ...form, handleSave, prepareEditing };
}
