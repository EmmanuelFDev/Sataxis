import { useMemo } from 'react';
import { KpiCountValue, KpiStrip, presentKpiCount, type KpiMetricItem } from '@/shared/ui/KpiStrip';
import type { DashboardKpis } from '@/features/dashboard/domain/types/dashboardApiTypes';
import type { CampaignExecutionKPIs } from '../../domain/certificationExecution.types';

export interface CertificationExecutionsKPIsProps {
  kpis: Pick<DashboardKpis, 'runsPendingVerification' | 'accessDeviationsOpen' | 'accountDeviationsOpen'> | null;
  executionKpis: CampaignExecutionKPIs;
  isLoading?: boolean;
  hasFilters?: boolean;
}

/**
 * CertificationExecutionsKPIs: Indicadores ejecutivos de Campañas ejecutadas (/certification-campaigns).
 * Presenta las ejecuciones del período y los desvíos únicos pendientes actuales.
 */
export function CertificationExecutionsKPIs({
  kpis,
  executionKpis,
  isLoading = false,
  hasFilters = false,
}: CertificationExecutionsKPIsProps) {
  const items = useMemo<KpiMetricItem[]>(() => {
    const executedCount = executionKpis.executed;
    const verifiedCount = executionKpis.verified;
    const pendingCount = kpis?.runsPendingVerification;
    const runningCount = executionKpis.running;
    const pendingDeviations = kpis?.accessDeviationsOpen !== undefined && kpis.accountDeviationsOpen !== undefined
      ? kpis.accessDeviationsOpen + kpis.accountDeviationsOpen : undefined;
    const executionsCopy = {
      zero: 'ejecuciones', singular: 'ejecución', plural: 'ejecuciones',
    };
    const runningCopy = {
      zero: 'ejecuciones activas', singular: 'ejecución activa', plural: 'ejecuciones activas',
    };
    const pendingVerificationCopy = {
      zero: 'ejecuciones por verificar', singular: 'ejecución por verificar', plural: 'ejecuciones por verificar', unavailable: 'sin información',
    };
    const pendingDeviationsCopy = {
      zero: 'desvíos pendientes', singular: 'desvío único', plural: 'desvíos únicos', unavailable: 'sin información',
    };
    const executionsPresentation = presentKpiCount(executedCount, executionsCopy);
    const verifiedPresentation = presentKpiCount(verifiedCount, {
      zero: 'ejecuciones verificadas', singular: 'ejecución verificada', plural: 'ejecuciones verificadas',
    });

    return [
      // 1. Ejecuciones del período
      {
        id: 'executions-period',
        label: hasFilters ? 'EJECUCIONES ENCONTRADAS' : 'EJECUCIONES DEL PERÍODO',
        value: <KpiCountValue count={executedCount} copy={executionsCopy} />,
        tooltipTitle: hasFilters ? 'Ejecuciones encontradas' : 'Ejecuciones del período',
        tooltipDescription: `${executionsPresentation.phrase} registradas y ${verifiedPresentation.phrase.replace(/^Sin/, 'sin')} según los filtros de la lista.`,
      },

      // 2. En ejecución
      {
        id: 'running',
        label: 'EN EJECUCIÓN',
        value: <KpiCountValue count={runningCount} copy={runningCopy} />,
        tooltipTitle: 'En ejecución',
        tooltipDescription: 'Ejecuciones activas, sin filtro de fechas.',
      },

      // 3. Pendientes de verificación
      {
        id: 'pending-verification',
        label: 'PENDIENTES DE VERIFICACIÓN',
        value: <KpiCountValue count={pendingCount} copy={pendingVerificationCopy} />,
        tooltipTitle: 'Pendientes de verificación',
        tooltipDescription: 'En el período, sin filtro de búsqueda o estado.',
      },

      // 4. Casos únicos pendientes actuales
      {
        id: 'pending-deviations',
        label: 'DESVÍOS PENDIENTES',
        value: <KpiCountValue count={pendingDeviations} copy={pendingDeviationsCopy} />,
        tooltipTitle: 'Desvíos pendientes actuales',
        tooltipDescription: 'Casos únicos de desvíos de accesos y Cuentas abiertos, en revisión o pendientes de remediación, sin filtro de período, búsqueda, estado o Campaña. Excluye incidencias de evaluación, casos resueltos, falsos positivos y riesgos aceptados.',
      },
    ];
  }, [executionKpis, hasFilters, kpis]);

  return (
    <div className="w-full pt-1 pb-1">
      <KpiStrip items={items} isLoading={isLoading} skeletonCount={items.length} />
    </div>
  );
}

export default CertificationExecutionsKPIs;
