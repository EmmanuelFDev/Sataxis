import { AlertTriangle } from 'lucide-react';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { OperationalAlerts, type OperationalAlertItem } from '@/shared/ui/OperationalAlerts';

export interface OrganizationUnitOperationalAlertsProps {
  deletionPending?: boolean;
  deletionTaskId?: string | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  pendingPositionUnassignmentsCount?: number;
  pendingAdditionalRoleRemovalsCount?: number;
}

export function OrganizationUnitOperationalAlerts({
  deletionPending = false,
  deletionTaskId,
  governedOperations = [],
  pendingOperations,
  pendingPositionUnassignmentsCount = 0,
  pendingAdditionalRoleRemovalsCount = 0,
}: OrganizationUnitOperationalAlertsProps) {
  const icon = <AlertTriangle className="w-3.5 h-3.5" />;
  const items: OperationalAlertItem[] = [];

  if (deletionPending) {
    items.push({
      id: 'deletion-pending',
      taskId: deletionTaskId,
      iconOrAbbreviation: icon,
      title: 'Eliminación pendiente',
      subtitle: deletionTaskId ? `Tarea de eliminación ${deletionTaskId}` : undefined,
      variant: 'rose',
    });
  }
  if (pendingPositionUnassignmentsCount > 0) {
    items.push({
      id: 'pending-position-unassignments',
      iconOrAbbreviation: icon,
      title: pendingPositionUnassignmentsCount === 1
        ? '1 desasignación de posición pendiente'
        : `${pendingPositionUnassignmentsCount} desasignaciones de posiciones pendientes`,
      variant: 'amber',
    });
  }
  if (pendingAdditionalRoleRemovalsCount > 0) {
    items.push({
      id: 'pending-additional-role-removals',
      iconOrAbbreviation: icon,
      title: pendingAdditionalRoleRemovalsCount === 1
        ? '1 desasignación de rol adicional pendiente'
        : `${pendingAdditionalRoleRemovalsCount} desasignaciones de roles adicionales pendientes`,
      variant: 'amber',
    });
  }
  return (
    <OperationalAlerts
      items={items}
      governedOperations={governedOperations}
      pendingOperations={pendingOperations}
    />
  );
}
