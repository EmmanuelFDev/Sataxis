import { KpiStatCard } from '@/shared/ui/Dashboard/KpiStatCard';
import { Pill, type PillVariant } from '@/shared/ui/Pill/Pill';
import type { DashboardExecutiveKpis } from '../domain/types/dashboardViewModels';

interface DashboardKpiGridProps {
  kpis: DashboardExecutiveKpis | null;
  isLoading?: boolean;
}

function resolvePillVariant(variant?: string): PillVariant {
  switch (variant) {
    case 'danger':
      return 'rose';
    case 'warning':
      return 'amber';
    case 'success':
      return 'emerald';
    default:
      return 'slate';
  }
}

/**
 * DashboardKpiGrid: Indicadores clave ejecutivos de SATAxis (Fase 4).
 * Utiliza exactamente la variante "open" estándar de lab/dashboard (sin fondos pesados ni bordes de tarjeta).
 * En escritorio amplio (xl) usa 6 columnas; adaptable en md y sm.
 */
export function DashboardKpiGrid({ kpis, isLoading = false }: DashboardKpiGridProps) {
  if (isLoading || !kpis) {
    return (
      <section className="grid grid-cols-2 sm:grid-cols-3 xl:grid-cols-6 gap-6 w-full">
        {[1, 2, 3, 4, 5, 6].map((i) => (
          <div key={i} className="flex flex-col gap-2 p-1 animate-pulse select-none">
            <div className="h-3.5 bg-zinc-200  rounded w-28" />
            <div className="h-7 bg-zinc-200  rounded w-16 my-1" />
            <div className="h-3 bg-zinc-200  rounded w-36" />
          </div>
        ))}
      </section>
    );
  }

  return (

    <div className=" p-0 rounded-3xl">
      <div className="grid grid-cols-2 lg:grid-cols-6 gap-6">
        {/* KPI 1: Personas */}
        <KpiStatCard
          variant="bordered"
          className="bg-gray-100/80 border-transparent"
          title={kpis.persons.title}
          value={kpis.persons.value}
          description={kpis.persons.description}
          to={kpis.persons.to}
        />

        {/* KPI 2: Cuentas */}
        <KpiStatCard
          variant="bordered"
          className="bg-gray-100/80 border-transparent" title={kpis.accounts.title}
          value={kpis.accounts.value}
          description={kpis.accounts.description}
          badgePosition={kpis.accounts.badgePosition ?? "bottom"}
          badge={
            kpis.accounts.badge ? (
              <Pill size="xs" variant={resolvePillVariant(kpis.accounts.badge.variant)} type="bordered">
                {kpis.accounts.badge.label}
              </Pill>
            ) : undefined
          }
          to={kpis.accounts.to}
        />



        {/* KPI 4: Verificación y remediación (No navegable directamente para no inventar ruta intermedia) */}
        <KpiStatCard
          variant="bordered"
          className="bg-gray-100/80 border-transparent"
          title={kpis.verificationAndRemediation.title}
          value={kpis.verificationAndRemediation.value}
          description={kpis.verificationAndRemediation.description}
        />

        {/* KPI 5: volumen pendiente; el estado operativo se presenta en Servicio Worker */}
        <KpiStatCard
          variant="bordered"
          className="bg-gray-100/80 border-transparent" title={kpis.workerQueue.title}
          value={kpis.workerQueue.value}
          description={kpis.workerQueue.description}
          to={kpis.workerQueue.to}
        />

        {/* KPI 6: Sin responsables (No navegable directamente) */}
        <KpiStatCard
          variant="bordered"
          className="bg-gray-100/80 border-transparent" title={kpis.ownershipExceptions.title}
          value={kpis.ownershipExceptions.value}
          description={kpis.ownershipExceptions.description}
        />

        {/* KPI 3: Desvíos de acceso */}
        <KpiStatCard
          variant="bordered"
          className="bg-gray-100/80 border-transparent" title={kpis.criticalDeviations.title}
          value={kpis.criticalDeviations.value}
          description={kpis.criticalDeviations.description}
          badge={
            kpis.criticalDeviations.badge ? (
              <Pill size="xs" variant={resolvePillVariant(kpis.criticalDeviations.badge.variant)} type="bordered">
                {kpis.criticalDeviations.badge.label}
              </Pill>
            ) : undefined
          }
          to={kpis.criticalDeviations.to}
        />
      </div>
    </div>


  );
}

export default DashboardKpiGrid;
