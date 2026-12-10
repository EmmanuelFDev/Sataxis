import { DashboardListCard } from '@/shared/ui/Dashboard/DashboardListCard';
import { ProcessProgressCard } from '@/shared/ui/Dashboard/ProcessProgressCard';
import { Pill } from '@/shared/ui/Pill/Pill';
import { Link } from 'react-router-dom';
import type { DashboardOperationsData } from '../domain/types/dashboardViewModels';

interface DashboardOperationsSectionProps {
  operations: DashboardOperationsData | null;
  isLoading?: boolean;
  workerDataOutdated?: boolean;
}

/**
 * DashboardOperationsSection: Columna de Operaciones y Plataformas (5 columnas).
 * 1. Fila ejecutiva compacta del Worker (sin 4 tarjetas sobredimensionadas).
 * 2. Errores operativos consolidados (solo se muestra si existen errores).
 */
export function DashboardOperationsSection({
  operations,
  isLoading = false,
  workerDataOutdated = false,
}: DashboardOperationsSectionProps) {
  if (isLoading || !operations) {
    return (
      <div className="flex flex-col gap-6 flex-1 min-w-0 animate-pulse select-none">
        <div className="h-4 bg-zinc-200  rounded w-36 mb-2" />
        <div className="h-14 bg-zinc-100  rounded-xl" />
      </div>
    );
  }

  const { workerCompact, errorItems, totalErrors, errorCardTitle } = operations;
  const workerTone =
    workerDataOutdated
      ? 'amber'
      : workerCompact.state === 'offline'
        ? 'rose'
        : workerCompact.state === 'paused' || workerCompact.state === 'stalled'
          ? 'amber'
          : workerCompact.state === 'running'
            ? 'emerald'
            : 'slate';
  const workerStatusLabel =
    workerDataOutdated
      ? 'Datos sin actualizar'
      : workerCompact.state === 'running'
        ? 'En línea'
        : workerCompact.stateLabel;

  return (
    <div className="flex flex-col gap-6 flex-1 min-w-0 h-full">
      {/* 1. Procesos activos: sin texto innecesario de heartbeat */}
      <ProcessProgressCard
        className="h-full flex-1 flex flex-col"
        title="Procesos en ejecución"
        meta={
          <span
            title={
              workerDataOutdated
                ? 'No se pudo actualizar el estado del Worker; se conserva el último dato disponible.'
                : undefined
            }
          >
            <Pill showIcon glowColor={workerTone} className="border-transparent" size="xs" type="bordered">
              {workerStatusLabel}
            </Pill>
          </span>
        }
        actionLabel="Ver monitor"
        to={workerCompact.monitorUrl}
        toState={{ status: 'Running' }}
        emptyAction={
          <Link
            to={workerCompact.logsUrl}
            className="text-xs font-medium text-secondary-color underline underline-offset-2 transition-colors hover:text-primary-color"
          >
            Ver logs
          </Link>
        }
        items={workerCompact.runningProcesses}
        emptyTitle="No hay procesos en ejecución"
        emptyText="El Worker tomará nuevas tareas de la cola cuando corresponda."
      />

      {/* 2. Errores Operativos (Fase 1 y 6.5: Ocultar si está vacío; título dinámico si hay alertas previas) */}
      {totalErrors > 0 && (
        <DashboardListCard
          title={errorCardTitle || 'Errores operativos recientes'}
          count={totalErrors}
          limit={5}
          enableDrawer={true}
          seeAllText="Ver listado"
          drawerTitle={errorCardTitle || 'Errores operativos recientes'}
          drawerSubtitle="Fallos registrados en remediaciones, conectores, worker o tareas programadas"
          items={errorItems}
          emptyText="Sin errores operativos registrados"
        />
      )}
    </div>
  );
}

export default DashboardOperationsSection;
