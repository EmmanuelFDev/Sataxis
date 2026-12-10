import { useMemo } from 'react';
import { Calendar, Play, RotateCcw } from 'lucide-react';
import type { BulkActionDefinition } from '@/shared/ui/SelectionActions';
import type { EntityId } from '@/shared/entityId';
import type { AccessChangeTask } from '../domain/accessChangeTask.types';
import { canRetryLocalBatch, evaluateModelTaskCapabilities } from '../domain/accessChangeTask.capabilities';

export interface UseModelChangeBulkActionsOptions {
  currentSysUserCanApprove: boolean;
  onSchedule: (ids: EntityId[]) => void;
  onRetryBatch: (tasks: AccessChangeTask[]) => void;
  onApplyBatch: (ids: EntityId[]) => Promise<void>;
}
/**
 * Adaptador de dominio que declara las definiciones de acciones masivas
 * para Tareas de Cambio de Modelo con tipado fuerte estricto.
 */
export function useModelChangeBulkActions({
  currentSysUserCanApprove,
  onSchedule,
  onApplyBatch,
  onRetryBatch,
}: UseModelChangeBulkActionsOptions): BulkActionDefinition<AccessChangeTask, EntityId>[] {
  return useMemo<BulkActionDefinition<AccessChangeTask, EntityId>[]>(
    () => [
      {
        id: 'bulk-schedule',
        label: 'Programar',
        icon: <Calendar className="size-4" />,
        variant: 'default',
        isEligible: (task: AccessChangeTask): boolean =>
          evaluateModelTaskCapabilities(task, currentSysUserCanApprove).canSchedule.allowed,
        getIneligibleReason: (task: AccessChangeTask): string | undefined =>
          evaluateModelTaskCapabilities(task, currentSysUserCanApprove).canSchedule.blockReason,
        onExecute: (_items: AccessChangeTask[], ids: EntityId[]): void => {
          onSchedule(ids);
        },
      },
      {
        id: 'bulk-apply',
        label: 'Aplicar ahora',
        icon: <Play className="size-4" />,
        variant: 'primary',
        isEligible: (task: AccessChangeTask): boolean =>
          evaluateModelTaskCapabilities(task, currentSysUserCanApprove).canApply.allowed,
        getIneligibleReason: (task: AccessChangeTask): string | undefined =>
          evaluateModelTaskCapabilities(task, currentSysUserCanApprove).canApply.blockReason,
        onExecute: async (_items: AccessChangeTask[], ids: EntityId[]): Promise<void> => {
          await onApplyBatch(ids);
        },
      },
      {
        id: 'bulk-retry-local',
        label: 'Reintentar aplicación',
        icon: <RotateCcw className="size-4" />,
        variant: 'primary',
        isEligible: canRetryLocalBatch,
        onExecute: (tasks, ids) => {
          if (tasks.length === ids.length && tasks.every((task, i) => String(task.id) === String(ids[i]))) {
            onRetryBatch([...tasks]);
          }
        },
      },
    ],
    [currentSysUserCanApprove, onSchedule, onApplyBatch, onRetryBatch]
  );
}
