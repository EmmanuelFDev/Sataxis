import { useMemo } from 'react';
import { Pause, Play, RotateCw, Search, XCircle } from 'lucide-react';
import type { BulkActionDefinition } from '@/shared/ui/SelectionActions';
import type { EntityId } from '@/shared/entityId';
import type { QueueAction, WorkerQueueItem } from '../domain/workerOperation.types';
import { getWorkerItemCapabilities } from '../domain/workerOperationCapabilities';

export interface UseWorkerOperationBulkActionsOptions {
  onRequestAction: (items: WorkerQueueItem[], action: QueueAction) => void;
}

/** Declara todas las acciones masivas de la cola usando las mismas capacidades que cada fila. */
export function useWorkerOperationBulkActions({
  onRequestAction,
}: UseWorkerOperationBulkActionsOptions): BulkActionDefinition<WorkerQueueItem, EntityId>[] {
  return useMemo<BulkActionDefinition<WorkerQueueItem, EntityId>[]>(() => [
    {
      id: 'bulk-pause',
      label: 'Pausar',
      icon: <Pause className="size-4" />,
      isEligible: item => getWorkerItemCapabilities(item).canPause,
      getIneligibleReason: item => getWorkerItemCapabilities(item).pauseBlockReason ?? 'No se puede pausar en este estado.',
      onExecute: items => onRequestAction(items, 'pause'),
    },
    {
      id: 'bulk-resume',
      label: 'Reanudar',
      icon: <Play className="size-4" />,
      isEligible: item => getWorkerItemCapabilities(item).canResume,
      getIneligibleReason: item => item.actionCapabilities?.canResume?.blockReason
        || 'Sólo se pueden reanudar trabajos pausados por una acción operativa.',
      onExecute: items => onRequestAction(items, 'resume'),
    },
    {
      id: 'bulk-retry',
      label: 'Reintentar',
      icon: <RotateCw className="size-4" />,
      variant: 'primary',
      isEligible: item => getWorkerItemCapabilities(item).canRetry,
      getIneligibleReason: item => getWorkerItemCapabilities(item).retryBlockReason ?? 'No se puede reintentar en este estado.',
      onExecute: items => onRequestAction(items, 'retry'),
    },
    {
      id: 'bulk-observe',
      label: 'Consultar sin modificar',
      icon: <Search className="size-4" />,
      isEligible: item => getWorkerItemCapabilities(item).canObserve,
      getIneligibleReason: item => getWorkerItemCapabilities(item).observeBlockReason
        ?? 'Sólo está disponible para remediaciones de acceso fallidas.',
      onExecute: items => onRequestAction(items, 'observe'),
    },
    {
      id: 'bulk-cancel',
      label: 'Cancelar',
      icon: <XCircle className="size-4" />,
      variant: 'danger',
      isEligible: item => getWorkerItemCapabilities(item).canCancel,
      getIneligibleReason: item => getWorkerItemCapabilities(item).cancelBlockReason ?? 'No se puede cancelar en este estado.',
      onExecute: items => onRequestAction(items, 'cancel'),
    },
  ], [onRequestAction]);
}
