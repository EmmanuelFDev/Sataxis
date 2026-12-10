import { useCallback, useMemo } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useEditableForm, type UseEditableFormReturn } from '@/shared/hooks/useEditableForm';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import { sysUserApprovalWarning } from '../api/sysUsersRepository';
import { useModelReasonPolicies, type ModelReasonOperation } from '@/shared/governed-operations/useModelReasonPolicies';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import type { EntityId } from '@/shared/entityId';
import { createSysUserSaveSession, saveSysUserAggregate } from '../api/saveSysUserAggregate';
import type {
  SysUser,
  SysUserFormDependencies,
  SysUserFormState,
} from '../domain/sysUserTypes';
import { sysUserFormSchema } from '../domain/sysUserValidation';
import { resolvePersonVisibleName } from '@/features/persons/domain/personName';

type FormMode = 'create' | 'edit';

interface UseSysUserFormOptions {
  mode: FormMode;
  item?: SysUser | null;
  dependencies: SysUserFormDependencies;
  isEditing?: boolean;
  canEdit?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onSaved: (item: SysUser) => void | Promise<void>;
}

export type SysUserEditableForm = UseEditableFormReturn<SysUserFormState> & {
  passwordRequired: boolean;
  assignmentSnapshot: SysUserFormDependencies;
};

function sortedIds(values: Iterable<EntityId>) {
  return Array.from(values).sort((left, right) => String(left).localeCompare(String(right)));
}

export function createSysUserFormState(
  item: SysUser | null | undefined,
  dependencies: SysUserFormDependencies,
): SysUserFormState {
  const person = item?.personId && dependencies.selectedPerson?.id === item.personId
    ? dependencies.selectedPerson : null;
  return {
    username: item?.username ?? '',
    email: person?.email ?? item?.email ?? '',
    displayName: person ? resolvePersonVisibleName(person) : item?.displayName ?? '',
    userType: item?.userType ?? 'Internal',
    isActive: item?.isActive ?? true,
    personId: item?.personId ?? null,
    password: '',
    passwordConfirmation: '',
    resetPassword: false,
    operationReason: '',
    sysGroupIds: sortedIds(dependencies.groups.filter(group => group.assigned && group.canManage).map(group => group.id)),
    sysRoleIds: sortedIds(dependencies.roles.filter(role => role.assigned).map(role => role.id)),
  };
}

export function useSysUserForm({
  mode,
  item,
  dependencies,
  isEditing,
  canEdit = true,
  onIsEditingChange,
  onSaved,
}: UseSysUserFormOptions): SysUserEditableForm {
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const resolveModelReasons = useModelReasonPolicies('SysUser');
  const assignmentReason = useActionExecutionPolicy({ entityType: 'SysUser', operationType: 'UpdateSystemAssignments' });
  const incoming = useMemo(() => ({ id: item?.id ?? 'new-sysuser', rowVersion: item?.rowVersion,
    item, dependencies, values: createSysUserFormState(item, dependencies), saveSession: createSysUserSaveSession(item, dependencies) }), [item, dependencies]);
  const editBaseline = useEditBaseline(incoming, { isEditing, defaultIsEditing: mode === 'create', onIsEditingChange });
  const baseline = editBaseline.baseline ?? incoming;

  const persist = useCallback(async (data: SysUserFormState) => {
    const saved = await saveSysUserAggregate(data, baseline.item, baseline.saveSession);
    editBaseline.acceptSaved({ ...baseline, id: saved.id, rowVersion: saved.rowVersion, item: saved,
      values: { ...data, username: saved.username, email: saved.email, displayName: saved.displayName, personId: saved.personId } });
    queryClient.setQueryData(DOMAIN_QUERIES.sysUsers.keys.item(saved.id), saved);
    const primaryRefetch = 'active' as const;
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysUsers.keys.domain, refetchType: primaryRefetch }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysGroups.keys.domain, refetchType: 'none' }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysRoles.keys.domain, refetchType: 'none' }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain, refetchType: 'none' }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain, refetchType: 'none' }),
    ]);
    await onSaved(saved);
    return saved;
  }, [baseline, editBaseline.acceptSaved, onSaved, queryClient]);

  const onSubmit = useCallback(async (data: SysUserFormState) => {
    const result = await runTrackedOperation(persist(data), {
      kind: 'sysUser',
      action: mode === 'create' ? 'create' : 'update',
      entityId: baseline.item ? String(baseline.item.id) : null,
      itemLabel: (data.username || data.email).trim(),
      errorTitle: mode === 'create'
        ? 'No se pudo crear el usuario del sistema'
        : 'No se pudo guardar el usuario del sistema',
    });
    if (result === false) throw new Error('No se pudo guardar el usuario del sistema. Revisá el detalle informado.');
  }, [baseline.item, mode, persist, runTrackedOperation]);

  const form = useEditableForm({
    initialValues: baseline.values,
    onSubmit,
    canSubmit: () => canEdit,
    confirmSubmission: operationReasonConfirmation(data => {
      const previous = baseline.item;
      if (!previous || previous.creationPending) return resolveModelReasons(['Create']);
      const operations: ModelReasonOperation[] = [];
      if (data.username !== previous.username || data.email !== previous.email
        || data.displayName !== previous.displayName || data.personId !== previous.personId
        || data.userType !== previous.userType || data.resetPassword) operations.push('UpdateAttributes');
      if (data.isActive !== previous.isActive) operations.push(data.isActive ? 'Activate' : 'Deactivate');
      const assignmentsChanged = !isDeepEqual(sortedIds(data.sysGroupIds), sortedIds(baseline.values.sysGroupIds))
        || !isDeepEqual(sortedIds(data.sysRoleIds), sortedIds(baseline.values.sysRoleIds));
      const model = resolveModelReasons(operations);
      if (!assignmentsChanged) return model;
      if (!model || !assignmentReason.isReady || !assignmentReason.operationReasonMode) return null;
      return {
        mode: model.mode === 'Required' || assignmentReason.operationReasonMode === 'Required' ? 'Required'
          : model.mode === 'Optional' || assignmentReason.operationReasonMode === 'Optional' ? 'Optional' : 'Hidden',
        requiredByApproval: model.requiredByApproval || assignmentReason.operationReasonRequiredByApproval === true,
      };
    }, data => data.operationReason, (data, operationReason) => ({ ...data, operationReason }), async data => {
      if (!baseline.item?.isActive || data.isActive) return undefined;
      let impact: string;
      try { impact = await sysUserApprovalWarning(baseline.item.id); }
      catch { impact = 'No se pudo anticipar el impacto en las solicitudes.'; }
      return { message: ['Se desactivará el Usuario del Sistema al aplicarse el cambio.', impact].filter(Boolean).join('\n\n') };
    }),
    hasSubmissionChanges: (data, initial) => !isDeepEqual({ ...data, operationReason: '' }, { ...initial, operationReason: '' }),
    schema: sysUserFormSchema(baseline.item, baseline.dependencies.passwordPolicy),
    defaultIsEditing: mode === 'create',
    isEditing: editBaseline.isEditing,
    onIsEditingChange: editBaseline.onIsEditingChange,
    mode,
  });

  const passwordRequired = form.formData.userType === 'Internal' && (
    !baseline.item
    || baseline.item.userType !== 'Internal'
    || baseline.item.authenticationSource !== 'Internal'
  );

  return { ...form, passwordRequired, assignmentSnapshot: baseline.dependencies };
}
