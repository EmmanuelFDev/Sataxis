import { AlertTriangle } from 'lucide-react';
import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { OperationalAlerts, type OperationalAlertItem } from '@/shared/ui/OperationalAlerts';

export interface CostCenterOperationalAlertsProps {
  deletionPending?: boolean;
  deletionTaskId?: EntityId | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}

export function CostCenterOperationalAlerts({
  deletionPending = false,
  deletionTaskId,
  governedOperations = [],
  pendingOperations,
}: CostCenterOperationalAlertsProps) {
  const icon = <AlertTriangle className="w-3.5 h-3.5" />;
  const items: OperationalAlertItem[] = deletionPending ? [{
    id: 'deletion-pending',
    taskId: deletionTaskId,
    iconOrAbbreviation: icon,
    title: 'Eliminación pendiente',
    subtitle: deletionTaskId ? `Tarea de eliminación ${deletionTaskId}` : undefined,
    variant: 'rose',
  }] : [];

  return (
    <OperationalAlerts
      items={items}
      governedOperations={governedOperations}
      pendingOperations={pendingOperations}
    />
  );
}
