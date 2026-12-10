import { Pill, type PillVariant } from '@/shared/ui/Pill/Pill';
import { OperationalAlerts, type OperationalAlertItem } from '@/shared/ui/OperationalAlerts';
import { AlertTriangle } from 'lucide-react';
import React from 'react';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export interface AlertPillProps {
  children: React.ReactNode;
  title?: string;
  variant?: 'amber' | 'rose' | PillVariant;
}

export function AlertPill({
  children,
  title,
  variant = 'amber',
}: AlertPillProps) {
  return (
    <Pill variant={variant} size="sm" showIcon title={title}>
      <span className="flex items-center gap-1.5">
        <AlertTriangle className="w-3.5 h-3.5 shrink-0" />
        {children}
      </span>
    </Pill>
  );
}

export interface PositionMetricsProps {
  impactedPeople?: number;
  pendingChanges?: number;
  pendingRoleRemovalsCount?: number;
  deletionPending?: boolean;
  deletionTaskId?: string | null;
  isDirty?: boolean;
  maxVisibleItems?: number;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}

export function PositionMetrics({
  pendingChanges = 0,
  pendingRoleRemovalsCount = 0,
  deletionPending = false,
  deletionTaskId,
  maxVisibleItems,
  governedOperations = [],
  pendingOperations,
}: PositionMetricsProps) {
  const pendingText =
    pendingChanges === 1
      ? '1 cambio pendiente'
      : `${pendingChanges} cambios pendientes`;

  const pendingRoleText =
    pendingRoleRemovalsCount === 1
      ? '1 baja de Rol Laboral pendiente'
      : `${pendingRoleRemovalsCount} bajas de Roles Laborales pendientes`;

  const items: OperationalAlertItem[] = [];

  if (deletionPending) {
    items.push({
      id: 'deletion-pending',
      taskId: deletionTaskId,
      iconOrAbbreviation: <AlertTriangle className="w-3.5 h-3.5" />,
      title: 'Eliminación pendiente',
      subtitle: deletionTaskId ? `Tarea gobernada ${deletionTaskId}` : undefined,
      variant: 'rose',
    });
  }

  if (pendingRoleRemovalsCount > 0) {
    items.push({
      id: 'pending-role-removals',
      iconOrAbbreviation: <AlertTriangle className="w-3.5 h-3.5" />,
      title: pendingRoleText,
      variant: 'amber',
    });
  }

  if (pendingChanges > 0) {
    items.push({
      id: 'pending-worker-changes',
      iconOrAbbreviation: <AlertTriangle className="w-3.5 h-3.5" />,
      title: pendingText,
      variant: 'amber',
    });
  }

  return (
    <OperationalAlerts
      items={items}
      governedOperations={governedOperations}
      pendingOperations={pendingOperations}
      maxVisibleItems={pendingOperations ? undefined : maxVisibleItems}
    />
  );
}
