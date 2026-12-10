import { useMemo } from 'react';
import { useNavigate } from 'react-router-dom';
import { KpiCountValue, KpiStrip, type KpiMetricItem } from '@/shared/ui/KpiStrip';
import type { AgileOverviewData } from '../domain/agileOverview.types';

export function AgileOverviewKpis({
  data,
  isLoading,
}: {
  data: AgileOverviewData | undefined;
  isLoading: boolean;
}) {
  const navigate = useNavigate();
  const items = useMemo<KpiMetricItem[]>(() => [
    {
      id: 'active-structures',
      label: 'ESTRUCTURA AGILE',
      value: <KpiCountValue
        count={data?.activeStructures}
        copy={{ zero: 'estructuras activas', singular: 'estructura activa', plural: 'estructuras activas' }}
      />,
      tooltipTitle: 'Estructuras activas',
      tooltipDescription: 'Cantidad total de Tribes, Squads, Chapters y Guilds actualmente activas.',
    },
    {
      id: 'assigned-people',
      label: 'IDENTIDADES CON ROL AGILE',
      value: <KpiCountValue
        count={data?.assignedPeople}
        copy={{ zero: 'identidades con asignación vigente', singular: 'identidad con asignación vigente', plural: 'identidades con asignación vigente' }}
      />,
      tooltipTitle: 'Identidades dentro de la organización Agile',
      tooltipDescription: 'Identidades distintas que poseen al menos una asignación Agile vigente.',
    },
    {
      id: 'pending-changes',
      label: 'CAMBIOS EN PROCESO',
      value: <KpiCountValue
        count={data?.pendingChanges}
        copy={{ zero: 'cambios en proceso', singular: 'cambio en proceso', plural: 'cambios en proceso' }}
        positiveClassName="text-amber-500"
      />,
      tooltipTitle: 'Cambios Agile en proceso',
      tooltipDescription: 'Tareas de cambio sobre entidades Agile que todavía requieren aprobación o ejecución.',
      onClick: () => navigate('/access-change-tasks'),
    },
    {
      id: 'unexpected-permissions',
      label: 'ACCESOS FUERA DEL MODELO',
      value: <KpiCountValue
        count={data?.unexpectedPermissions}
        copy={{ zero: 'accesos fuera del modelo', singular: 'acceso fuera del modelo', plural: 'accesos fuera del modelo' }}
        positiveClassName="text-rose-500"
      />,
      tooltipTitle: 'Accesos fuera del modelo Agile',
      tooltipDescription: 'Permisos técnicos observados que no corresponden a las asignaciones Agile vigentes.',
    },
    {
      id: 'sod-conflicts',
      label: 'CONFLICTOS ENTRE FUNCIONES',
      value: <KpiCountValue
        count={data?.soDConflicts}
        copy={{ zero: 'conflictos entre funciones', singular: 'conflicto entre funciones', plural: 'conflictos entre funciones' }}
        positiveClassName="text-rose-500"
      />,
      tooltipTitle: 'Conflictos de segregación de funciones',
      tooltipDescription: 'Combinaciones de acceso incompatibles detectadas en las asignaciones Agile vigentes.',
    },
  ], [data, navigate]);

  return (
    <KpiStrip
      items={items}
      isLoading={isLoading || !data}
      skeletonCount={5}
      className="px-4"
    />
  );
}
