import {
  OperationalAlerts,
  type OperationalAlertItem,
} from '@/shared/ui/OperationalAlerts';
import { AlertTriangle } from 'lucide-react';
import type { LaborRoleDetail } from '../domain/laborRoleTypes';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export interface LaborRoleMetricsProps {
  detail?: LaborRoleDetail | null;
  maxVisibleItems?: number;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}

export function LaborRoleMetrics({
  detail,
  maxVisibleItems = 4,
  governedOperations,
  pendingOperations,
}: LaborRoleMetricsProps) {
  if (!detail) return null;

  const items: OperationalAlertItem[] = [];

  if (detail.deletionPending) {
    items.push({
      id: 'deletion-pending',
      taskId: detail.deletionTaskId,
      iconOrAbbreviation: <AlertTriangle className="w-3.5 h-3.5" />,
      title: 'Eliminación pendiente',
      subtitle: detail.deletionTaskId ? `Tarea gobernada ${detail.deletionTaskId}` : undefined,
      variant: 'rose',
    });
  }

  if (detail.modelChangePending) {
    items.push({
      id: 'model-change-pending',
      taskId: detail.modelChangeTaskId,
      iconOrAbbreviation: <AlertTriangle className="w-3.5 h-3.5" />,
      title: 'Cambio del modelo pendiente',
      subtitle: detail.modelChangeTaskId ? `Tarea gobernada ${detail.modelChangeTaskId}` : undefined,
      variant: 'amber',
    });
  }

  const roleRemovalsCount = detail.technicalRoleRemovalPendingIds?.length ?? 0;
  if (roleRemovalsCount > 0) {
    items.push({
      id: 'role-removals-pending',
      iconOrAbbreviation: <AlertTriangle className="w-3.5 h-3.5" />,
      title:
        roleRemovalsCount === 1
          ? '1 baja pendiente en roles técnicos'
          : `${roleRemovalsCount} bajas pendientes en roles técnicos`,
      variant: 'amber',
    });
  }

  const permissionRemovalsCount = detail.technicalPermissionRemovalPendingIds?.length ?? 0;
  if (permissionRemovalsCount > 0) {
    items.push({
      id: 'permission-removals-pending',
      iconOrAbbreviation: <AlertTriangle className="w-3.5 h-3.5" />,
      title:
        permissionRemovalsCount === 1
          ? '1 baja pendiente en permisos técnicos'
          : `${permissionRemovalsCount} bajas pendientes en permisos técnicos`,
      variant: 'amber',
    });
  }

  return (
    <OperationalAlerts
      items={items}
      governedOperations={governedOperations ?? detail.governedOperations}
      pendingOperations={pendingOperations ?? detail.pendingOperations}
      maxVisibleItems={pendingOperations || detail.pendingOperations ? undefined : maxVisibleItems}
    />
  );
}

export default LaborRoleMetrics;
