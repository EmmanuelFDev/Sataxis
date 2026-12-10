import { useMemo } from 'react';
import { Play } from 'lucide-react';
import type { BulkActionDefinition } from '@/shared/ui/SelectionActions';
import type { EntityId } from '@/shared/entityId';
import type { AccessRemediationTask } from '../domain/accessRemediationTask.types';
import { evaluateRemediationCapabilities } from '../domain/accessRemediationTask.capabilities';

export interface UseRemediationBulkActionsOptions {
  onApplyBatch: (ids: EntityId[]) => Promise<void>;
}
/**
 * Adaptador de dominio que declara las definiciones de acciones masivas
 * para Tareas de Remediación / Operaciones de Acceso con tipado fuerte estricto.
 */
export function useRemediationBulkActions({
  onApplyBatch,
}: UseRemediationBulkActionsOptions): BulkActionDefinition<AccessRemediationTask, EntityId>[] {
  return useMemo<BulkActionDefinition<AccessRemediationTask, EntityId>[]>(
    () => [
      {
        id: 'bulk-apply',
        label: 'Enviar al Worker',
        icon: <Play className="size-4" />,
        variant: 'primary',
        isEligible: (task: AccessRemediationTask): boolean =>
          task.capabilities?.canBulkSelect.allowed ?? evaluateRemediationCapabilities(task).canBulkSelect.allowed,
        getIneligibleReason: (task: AccessRemediationTask): string | undefined =>
          task.capabilities?.canBulkSelect.blockReason ?? evaluateRemediationCapabilities(task).canBulkSelect.blockReason,
        onExecute: async (_items: AccessRemediationTask[], ids: EntityId[]): Promise<void> => {
          await onApplyBatch(ids);
        },
      },
    ],
    [onApplyBatch]
  );
}
