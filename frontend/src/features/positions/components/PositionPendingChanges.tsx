import { AlertTriangle } from 'lucide-react';
import { Pill } from '@/shared/ui/Pill/Pill';

export interface PositionPendingChangesProps {
  pendingRoleRemovalsCount: number;
  deletionPending: boolean;
  deletionTaskId?: string | null;
}

export function PositionPendingChanges({
  pendingRoleRemovalsCount,
  deletionPending,
  deletionTaskId,
}: PositionPendingChangesProps) {
  if (pendingRoleRemovalsCount === 0 && !deletionPending) {
    return null;
  }

  const pendingRoleText =
    pendingRoleRemovalsCount === 1
      ? '1 baja de Rol Laboral pendiente; continúa vigente'
      : `${pendingRoleRemovalsCount} bajas de Roles Laborales pendientes; continúan vigentes`;

  return (
    <div className="flex flex-wrap items-center gap-2 py-1">
      {pendingRoleRemovalsCount > 0 && (
        <Pill
          variant="amber"
          size="sm"
          showIcon
        >
          <span className="flex items-center gap-1.5">
            <AlertTriangle className="w-3.5 h-3.5" />
            {pendingRoleText}
          </span>
        </Pill>
      )}

      {deletionPending && (
        <Pill
          variant="rose"
          size="sm"
          title={deletionTaskId ? `Tarea gobernada ${deletionTaskId}` : undefined}
          showIcon
        >
          <span className="flex items-center gap-1.5">
            <AlertTriangle className="w-3.5 h-3.5" />
            Eliminación pendiente {deletionTaskId ? `(Tarea ${deletionTaskId})` : ''}
          </span>
        </Pill>
      )}
    </div>
  );
}
