import { useCallback, useMemo } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useEditBaseline } from '@/shared/hooks/useEditBaseline';
import { useEditableForm, type UseEditableFormReturn } from '@/shared/hooks/useEditableForm';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { operationReasonConfirmation } from '@/shared/governed-operations/confirmOperationReason';
import { useModelReasonPolicies, type ModelReasonOperation } from '@/shared/governed-operations/useModelReasonPolicies';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';
import {
  createSysRole,
  type SysRoleFormState,
  updateSysRoleDefinition,
} from '../api/sysRolesRepository';
import { sysRoleFormSchema } from '../sysRoleValidation';
import {
  normalizeSysMenuPermissions,
  serializeSysMenuPermissions,
  SYS_MENU_OPTIONS,
  type SysRoleRow,
} from '../sysRolesModel';

interface UseSysRoleFormOptions {
  mode: 'create' | 'edit';
  item?: SysRoleRow | null;
  isEditing?: boolean;
  canEdit?: boolean;
  onIsEditingChange?: (value: boolean) => void;
  onSaved: (item: SysRoleRow) => void | Promise<void>;
}

export type SysRoleEditableForm = UseEditableFormReturn<SysRoleFormState> & {
  assignmentSnapshot: SysRoleRow | null | undefined;
  prepareEditing: (item: SysRoleRow) => void;
};

function permissionsForComparison(permissions: SysRoleFormState['permissions']) {
  return [...permissions].sort((left, right) => left.menuKey.localeCompare(right.menuKey));
}

function editableRoleValues(data: SysRoleFormState) {
  return {
    ...data,
    permissions: permissionsForComparison(data.permissions),
    resourcePermissionKeys: [...data.resourcePermissionKeys].sort(),
    sysUserIds: [...data.sysUserIds].sort(),
    sysGroupIds: [...data.sysGroupIds].sort(),
  };
}

export function createSysRoleFormState(item?: SysRoleRow | null): SysRoleFormState {
  return {
    code: item?.code ?? '',
    name: item?.name ?? '',
    description: item?.description ?? '',
    isActive: item?.isActive ?? true,
    operationReason: '',
    resourcePermissionKeys: [...(item?.resourcePermissionKeys ?? [])].sort(),
    sysUserIds: [...(item?.sysUserIds ?? [])].sort(),
    sysGroupIds: [...(item?.sysGroupIds ?? [])].sort(),
    permissions: item
      ? normalizeSysMenuPermissions(item)
      : SYS_MENU_OPTIONS.map(option => ({
        menuKey: option.key,
        view: false,
        create: false,
        edit: false,
        delete: false,
      })),
  };
}

export function useSysRoleForm({
  mode,
  item,
  isEditing,
  canEdit = true,
  onIsEditingChange,
  onSaved,
}: UseSysRoleFormOptions): SysRoleEditableForm {
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const resolveModelReasons = useModelReasonPolicies('SysRole');
  const permissionsReason = useActionExecutionPolicy({ entityType: 'SysRole', operationType: 'UpdateSystemPermissions' });
  const assignmentsReason = useActionExecutionPolicy({ entityType: 'SysRole', operationType: 'UpdateSystemAssignments' });
  const groupsReason = useActionExecutionPolicy({ entityType: 'SysRole', operationType: 'UpdateSystemGroups' });
  const edit = useEditBaseline(item, { isEditing, defaultIsEditing: mode === 'create', onIsEditingChange });
  const baseline = edit.baseline;
  const initialValues = useMemo(() => createSysRoleFormState(baseline), [baseline]);

  const persist = useCallback(async (data: SysRoleFormState) => {
    const unchangedPermissions = baseline
      && isDeepEqual(permissionsForComparison(data.permissions), permissionsForComparison(normalizeSysMenuPermissions(baseline)));
    const payload = {
      code: data.code.trim(),
      name: data.name.trim(),
      description: data.description,
      isActive: data.isActive,
      sysUserIds: [...data.sysUserIds].sort(),
      sysGroupIds: [...data.sysGroupIds].sort(),
      operationReason: data.operationReason.trim() || null,
      resourcePermissionKeys: [...data.resourcePermissionKeys].sort(),
      sysMenuPermissionsJson: unchangedPermissions
        ? baseline.sysMenuPermissionsJson
        : serializeSysMenuPermissions(data.permissions),
    };
    const saved = baseline ? await updateSysRoleDefinition(baseline, payload) : await createSysRole(payload);
    edit.acceptSaved(saved);
    queryClient.setQueryData(DOMAIN_QUERIES.sysRoles.keys.item(saved.id), saved);
    const primaryRefetch = 'active' as const;
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysRoles.keys.domain, refetchType: primaryRefetch }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysGroups.keys.domain, refetchType: 'none' }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysUsers.keys.domain, refetchType: 'none' }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain, refetchType: 'none' }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain, refetchType: 'none' }),
    ]);
    await onSaved(saved);
    return saved;
  }, [baseline, edit.acceptSaved, onSaved, queryClient]);

  const onSubmit = useCallback(async (data: SysRoleFormState) => {
    const result = await runTrackedOperation(persist(data), {
      kind: 'sysRole',
      action: mode === 'create' ? 'create' : 'update',
      entityId: baseline ? String(baseline.id) : null,
      itemLabel: (data.name || data.code).trim(),
      errorTitle: mode === 'create'
        ? 'No se pudo crear el rol de acceso'
        : 'No se pudo guardar el rol de acceso',
    });
    if (result === false) throw new Error('No se pudo guardar el rol de acceso. Revisá el detalle informado.');
  }, [baseline, mode, persist, runTrackedOperation]);

  const form = useEditableForm({
    initialValues,
    onSubmit,
    canSubmit: () => canEdit,
    confirmSubmission: operationReasonConfirmation(data => {
      if (!baseline || baseline.creationPending) return resolveModelReasons(['Create']);
      const operations: ModelReasonOperation[] = [];
      if (data.code !== baseline.code || data.name !== baseline.name || data.description !== baseline.description)
        operations.push('UpdateAttributes');
      if (data.isActive !== baseline.isActive) operations.push(data.isActive ? 'Activate' : 'Deactivate');
      const model = resolveModelReasons(operations);
      const extra = [
        !isDeepEqual(permissionsForComparison(data.permissions), permissionsForComparison(initialValues.permissions))
          || !isDeepEqual([...data.resourcePermissionKeys].sort(), initialValues.resourcePermissionKeys) ? permissionsReason : null,
        !isDeepEqual([...data.sysUserIds].sort(), initialValues.sysUserIds) ? assignmentsReason : null,
        !isDeepEqual([...data.sysGroupIds].sort(), initialValues.sysGroupIds) ? groupsReason : null,
      ].filter(policy => policy !== null);
      if (!model || extra.some(policy => !policy.isReady || !policy.operationReasonMode)) return null;
      return {
        mode: model.mode === 'Required' || extra.some(policy => policy.operationReasonMode === 'Required') ? 'Required'
          : model.mode === 'Optional' || extra.some(policy => policy.operationReasonMode === 'Optional') ? 'Optional' : 'Hidden',
        requiredByApproval: model.requiredByApproval || extra.some(policy => policy.operationReasonRequiredByApproval === true),
      };
    }, data => data.operationReason, (data, operationReason) => ({ ...data, operationReason })),
    hasSubmissionChanges: (data, initial) => !isDeepEqual(editableRoleValues({ ...data, operationReason: '' }),
      editableRoleValues({ ...initial, operationReason: '' })),
    schema: sysRoleFormSchema,
    defaultIsEditing: mode === 'create',
    isEditing: edit.isEditing,
    onIsEditingChange: edit.onIsEditingChange,
    mode,
  });
  const prepareEditing = (fresh: SysRoleRow) => {
    edit.prepareEditing(fresh);
    form.setFormData(createSysRoleFormState(fresh));
  };
  return { ...form, assignmentSnapshot: baseline, prepareEditing };
}
