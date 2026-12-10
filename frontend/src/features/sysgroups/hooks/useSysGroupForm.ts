import { useCallback, useMemo, useRef } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useEditableForm, type UseEditableFormReturn } from '@/shared/hooks/useEditableForm';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import { useModelReasonPolicies, type ModelReasonOperation } from '@/shared/governed-operations/useModelReasonPolicies';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';
import { createSysGroupSaveSession, saveSysGroupAggregate } from '../api/saveSysGroupAggregate';
import { sysGroupFormSchema } from '../sysGroupValidation';
import type { SysGroup, SysGroupFormDependencies, SysGroupFormState } from '../sysGroupTypes';

interface UseSysGroupFormOptions {
  mode: 'create' | 'edit';
  item?: SysGroup | null;
  dependencies: SysGroupFormDependencies;
  isEditing?: boolean;
  canEdit?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onSaved: (item: SysGroup) => void | Promise<void>;
}

export type SysGroupEditableForm = UseEditableFormReturn<SysGroupFormState> & {
  assignmentSnapshot: SysGroup | null | undefined;
  roleSnapshot: SysGroupFormDependencies;
  prepareEditing: (item: SysGroup) => void;
};

function sortedIds(values: Iterable<string>) {
  return Array.from(values).sort((left, right) => left.localeCompare(right));
}

export function createSysGroupFormState(
  item: SysGroup | null | undefined,
  dependencies: SysGroupFormDependencies,
): SysGroupFormState {
  return {
    code: item?.code ?? '',
    name: item?.name ?? '',
    description: item?.description ?? '',
    groupSource: item?.groupSource ?? 'Internal',
    externalAccountName: item?.externalAccountName ?? '',
    isActive: item?.isActive ?? true,
    operationReason: '',
    sysRoleIds: sortedIds(dependencies.roles.filter(role => role.assigned).map(role => String(role.id))),
    sysUserIds: sortedIds(item?.sysUserIds ?? []),
  };
}

export function useSysGroupForm({
  mode,
  item,
  dependencies,
  isEditing,
  canEdit = true,
  onIsEditingChange,
  onSaved,
}: UseSysGroupFormOptions): SysGroupEditableForm {
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const resolveModelReasons = useModelReasonPolicies('SysGroup');
  const rolesReason = useActionExecutionPolicy({ entityType: 'SysGroup', operationType: 'UpdateSystemRoles' });
  const assignmentsReason = useActionExecutionPolicy({ entityType: 'SysGroup', operationType: 'UpdateSystemAssignments' });
  const edit = useEditBaseline(item, { isEditing, defaultIsEditing: mode === 'create', onIsEditingChange });
  const originalDependencies = useRef(dependencies);
  if (!edit.isEditing) originalDependencies.current = dependencies;
  const baseline = edit.baseline;
  const dependencyBaseline = originalDependencies.current;
  const initialValues = useMemo(() => createSysGroupFormState(baseline, dependencyBaseline), [baseline, dependencyBaseline]);
  const saveSession = useMemo(() => createSysGroupSaveSession(baseline, dependencyBaseline), [baseline, dependencyBaseline]);

  const persist = useCallback(async (data: SysGroupFormState) => {
    const saved = await saveSysGroupAggregate(data, saveSession);
    edit.acceptSaved(saved);
    queryClient.setQueryData(DOMAIN_QUERIES.sysGroups.keys.item(saved.id), saved);
    const primaryRefetch = 'active' as const;
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysGroups.keys.domain, refetchType: primaryRefetch }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysUsers.keys.domain, refetchType: 'none' }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysRoles.keys.domain, refetchType: 'none' }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain, refetchType: 'none' }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain, refetchType: 'none' }),
    ]);
    await onSaved(saved);
    return saved;
  }, [edit.acceptSaved, onSaved, queryClient, saveSession]);

  const onSubmit = useCallback(async (data: SysGroupFormState) => {
    const result = await runTrackedOperation(persist(data), {
      kind: 'sysGroup',
      action: mode === 'create' ? 'create' : 'update',
      entityId: baseline ? String(baseline.id) : null,
      itemLabel: (data.name || data.code).trim(),
      errorTitle: mode === 'create'
        ? 'No se pudo crear el grupo de acceso'
        : 'No se pudo guardar el grupo de acceso',
    });
    if (result === false) throw new Error('No se pudo guardar el grupo de acceso. Revisá el detalle informado.');
  }, [baseline, mode, persist, runTrackedOperation]);

  const form = useEditableForm({
    initialValues,
    onSubmit,
    canSubmit: () => canEdit,
    confirmSubmission: operationReasonConfirmation(data => {
      if (!baseline || baseline.creationPending) return resolveModelReasons(['Create']);
      const operations: ModelReasonOperation[] = [];
      if (data.code !== baseline.code || data.name !== baseline.name || data.description !== baseline.description
        || data.groupSource !== baseline.groupSource || data.externalAccountName !== baseline.externalAccountName)
        operations.push('UpdateAttributes');
      if (data.isActive !== baseline.isActive) operations.push(data.isActive ? 'Activate' : 'Deactivate');
      const model = resolveModelReasons(operations);
      const extra = [
        !isDeepEqual(data.sysRoleIds, initialValues.sysRoleIds) ? rolesReason : null,
        !isDeepEqual(data.sysUserIds, initialValues.sysUserIds) ? assignmentsReason : null,
      ].filter(policy => policy !== null);
      if (!model || extra.some(policy => !policy.isReady || !policy.operationReasonMode)) return null;
      return {
        mode: model.mode === 'Required' || extra.some(policy => policy.operationReasonMode === 'Required') ? 'Required'
          : model.mode === 'Optional' || extra.some(policy => policy.operationReasonMode === 'Optional') ? 'Optional' : 'Hidden',
        requiredByApproval: model.requiredByApproval || extra.some(policy => policy.operationReasonRequiredByApproval === true),
      };
    }, data => data.operationReason, (data, operationReason) => ({ ...data, operationReason })),
    hasSubmissionChanges: (data, initial) => !isDeepEqual({ ...data, operationReason: '' }, { ...initial, operationReason: '' }),
    schema: sysGroupFormSchema,
    defaultIsEditing: mode === 'create',
    isEditing: edit.isEditing,
    onIsEditingChange: edit.onIsEditingChange,
    mode,
  });
  const prepareEditing = (fresh: SysGroup) => {
    const freshDependencies = { roles: fresh.assignedRoles, rolesVersion: fresh.sysRoleCollectionVersion };
    originalDependencies.current = freshDependencies;
    edit.prepareEditing(fresh);
    form.setFormData(createSysGroupFormState(fresh, freshDependencies));
  };
  return { ...form, assignmentSnapshot: baseline, roleSnapshot: dependencyBaseline, prepareEditing };
}
