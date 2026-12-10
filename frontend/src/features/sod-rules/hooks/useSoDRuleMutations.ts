import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  extractGovernedResultMetadata,
  useGovernedOperationToast,
} from '@/shared/governed-operations/GovernedOperationToastProvider';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import type { SoDRule } from '../api/sodRuleContracts';
import { createSoDRule, deleteSoDRule, updateSoDRule } from '../api/sodRulesRepository';
import { sodRulePayload, type SoDRuleDraft } from '../domain/sodRuleModel';
import { validateSoDRuleDraft } from './useSoDRuleValidation';

function ensureValidDraft(draft: SoDRuleDraft) {
  const firstError = Object.values(validateSoDRuleDraft(draft))[0];
  if (firstError) throw new Error(firstError);
}

export function useSoDRuleMutations() {
  const queryClient = useQueryClient();
  const { data: timeZone } = useSystemTimeZone();
  const { notifyError } = useToastNotification();
  const { trackOperation } = useGovernedOperationToast();
  const activation = useActionExecutionPolicy({ entityType: 'SoDRule', operationType: 'Activate' });
  const deactivation = useActionExecutionPolicy({ entityType: 'SoDRule', operationType: 'Deactivate' });
  const deletion = useActionExecutionPolicy({ entityType: 'SoDRule', operationType: 'Delete' });

  const createMutation = useMutation({
    mutationFn: ({ draft, operationReason }: { draft: SoDRuleDraft; operationReason: string }) => {
      ensureValidDraft(draft);
      if (!timeZone) throw new Error('No se pudo cargar la zona horaria general. Vuelva a intentarlo.');
      const body = sodRulePayload(draft, timeZone.ianaId);
      return createSoDRule({ ...body, operationReason });
    },
    onSuccess: async (saved, { draft }) => {
      const meta = extractGovernedResultMetadata(saved);
      trackOperation({
        kind: 'sodRule',
        action: 'create',
        entityId: String(saved.id ?? meta.entityId ?? ''),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: (saved.name || draft.name).trim(),
      });
      await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sodRules.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }),
    ]);
    },
    onError: failure => {
      notifyError(failure instanceof Error ? failure.message : 'No se pudo crear la regla SoD.');
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ draft, current, operationReason }: { draft: SoDRuleDraft; current: SoDRule; operationReason: string }) => {
      ensureValidDraft(draft);
      if (
        (current.governedOperations ?? []).some(hasActiveGovernedOperationWork) ||
        current.deletionPending
      ) {
        throw new Error('La regla tiene una operación gobernada pendiente y no puede modificarse.');
      }
      if (!timeZone) throw new Error('No se pudo cargar la zona horaria general. Vuelva a intentarlo.');
      const body = sodRulePayload(draft, timeZone.ianaId, current);
      const { suggestedBySecurityMatrixVersionId: _evidence, ...changes } = body;
      return updateSoDRule(current, changes, operationReason);
    },
    onSuccess: async (saved, { draft, current }) => {
      const meta = extractGovernedResultMetadata(saved, String(current.id));
      trackOperation({
        kind: 'sodRule',
        action: 'update',
        entityId: String(current.id),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: (draft.name || saved.name || current.name).trim(),
      });
      await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sodRules.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }),
    ]);
    },
    onError: failure => {
      notifyError(failure instanceof Error ? failure.message : 'No se pudo actualizar la regla SoD.');
    },
  });

  const toggleStatusMutation = useMutation({
    mutationFn: ({ row, operationReason }: { row: SoDRule; operationReason: string }) => {
      if (
        (row.governedOperations ?? []).some(hasActiveGovernedOperationWork) ||
        row.deletionPending
      ) {
        throw new Error('La regla tiene una operación gobernada pendiente y no puede cambiar de estado.');
      }
      return updateSoDRule(row, {
        status: row.status === 'Active' ? 'Inactive' : 'Active',
      }, operationReason);
    },
    onSuccess: async (saved, { row }) => {
      const activating = row.status !== 'Active';
      const meta = extractGovernedResultMetadata(saved, String(row.id));
      trackOperation({
        kind: 'sodRule',
        action: activating ? 'activate' : 'deactivate',
        entityId: String(row.id),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: (row.name || saved.name).trim(),
      });
      await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sodRules.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }),
    ]);
    },
    onError: failure => {
      notifyError(failure instanceof Error ? failure.message : 'No se pudo cambiar el estado.');
    },
  });

  const deleteMutation = useMutation({
    mutationFn: ({ row, operationReason }: { row: SoDRule; operationReason: string }) =>
      deleteSoDRule(row.id, operationReason.trim() || null),
    onSuccess: async (response, { row }) => {
      const meta = extractGovernedResultMetadata(response, String(row.id));
      trackOperation({
        kind: 'sodRule',
        action: 'delete',
        entityId: String(row.id),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: row.name,
      });
      await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sodRules.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }),
    ]);
    },
    onError: failure => {
      notifyError(failure instanceof Error ? failure.message : 'No se pudo eliminar la regla.');
    },
  });

  const requestDelete = async (row: SoDRule): Promise<boolean> => {
    if (
      (row.governedOperations ?? []).some(hasActiveGovernedOperationWork) ||
      row.deletionPending
    ) {
      notifyError('La regla ya tiene una operación gobernada pendiente.');
      return false;
    }
    if (!deletion.isReady || !deletion.operationReasonMode) return false;
    const operationReason = await confirmOperationReason('edit', {
      mode: deletion.operationReasonMode,
      requiredByApproval: deletion.operationReasonRequiredByApproval === true,
    }, '', () => {}, {
      message: `¿Eliminar la regla ${row.name}? Las violaciones históricas conservarán la referencia.`,
      title: 'Eliminar regla SoD', confirmLabel: 'Eliminar', cancelLabel: 'Cancelar',
    });
    if (operationReason === null) return false;
    await deleteMutation.mutateAsync({ row, operationReason });
    return true;
  };

  const toggleStatus = async (row: SoDRule) => {
    const activating = row.status !== 'Active';
    const policy = activating ? activation : deactivation;
    if (!policy.isReady || !policy.operationReasonMode) return false;
    const operationReason = await confirmOperationReason('edit', {
      mode: policy.operationReasonMode,
      requiredByApproval: policy.operationReasonRequiredByApproval === true,
    }, '', () => {}, {
      title: activating ? 'Activar regla SoD' : 'Desactivar regla SoD',
      message: `¿${activating ? 'Activar' : 'Desactivar'} la regla ${row.code}?`,
      confirmLabel: activating ? 'Activar' : 'Desactivar',
    });
    return operationReason === null ? false : toggleStatusMutation.mutateAsync({ row, operationReason });
  };

  return {
    createRule: createMutation.mutateAsync,
    isCreating: createMutation.isPending,
    updateRule: updateMutation.mutateAsync,
    isUpdating: updateMutation.isPending,
    toggleStatus,
    isTogglingStatus: toggleStatusMutation.isPending,
    deleteRule: requestDelete,
    isDeleting: deleteMutation.isPending,
  };
}
