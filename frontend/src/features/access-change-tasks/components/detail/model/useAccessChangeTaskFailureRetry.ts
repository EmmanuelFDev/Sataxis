import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import type { EntityId } from '@/shared/entityId';
import { workerOperationsApi } from '@/features/worker-operations/api/workerOperationsApi';
import type {
  ExecutionQueueRetryPlan,
  ExecutionQueueRetryResult,
} from '@/features/worker-operations/api/workerOperations.dto';

export function useAccessChangeTaskFailureRetry(taskId: EntityId) {
  const [retryPlan, setRetryPlan] = useState<ExecutionQueueRetryPlan | null>(null);
  const [preparingTarget, setPreparingTarget] = useState<string | null>(null);
  const queryClient = useQueryClient();
  const { notifyError, notifySuccess, notifyWarning } = useToastNotification();

  const prepare = async (failureId?: EntityId) => {
    if (preparingTarget) return;
    const targetKey = failureId ? String(failureId) : 'all';
    setPreparingTarget(targetKey);
    try {
      const plan = await workerOperationsApi.getRetryPlan(taskId);
      if (failureId) {
        const selectedTarget = plan.targets.find((target) => target.id === String(failureId));
        if (!selectedTarget) {
          notifyWarning('El trabajo cambió o ya no admite reintento. Actualice el resumen e inténtelo nuevamente.');
          return;
        }
        setRetryPlan({
          ...plan,
          failedCount: 1,
          blockedCount: 0,
          targets: [selectedTarget],
          blockReasons: [],
        });
        return;
      }
      if (plan.targets.length === 0) {
        notifyWarning(plan.blockReasons[0] ?? 'No hay trabajos fallidos que admitan reintento.');
        return;
      }
      setRetryPlan(plan);
    } catch (failure) {
      notifyError(failure instanceof Error ? failure.message : 'No se pudo preparar el reintento.');
    } finally {
      setPreparingTarget(null);
    }
  };

  const complete = async (result: ExecutionQueueRetryResult) => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.failures(taskId) }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.trace(taskId) }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.retryPlan(taskId) }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.item(taskId) }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.table }),
    ]);
    if (result.accepted > 0) {
      notifySuccess(`${result.accepted} ${result.accepted === 1 ? 'trabajo fue reintentado' : 'trabajos fueron reintentados'}.`);
    }
    if (result.skipped > 0 || result.messages.length > 0) {
      notifyWarning(result.messages[0]
        ?? `${result.skipped} ${result.skipped === 1 ? 'trabajo cambió' : 'trabajos cambiaron'} antes de confirmar el reintento.`);
    }
  };

  return {
    retryPlan,
    preparingTarget,
    prepare,
    complete,
    closeDialog: () => setRetryPlan(null),
  };
}
