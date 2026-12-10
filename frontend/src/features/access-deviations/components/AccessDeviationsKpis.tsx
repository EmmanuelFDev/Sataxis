import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import { useMemo } from 'react';
import { KpiCountValue, KpiStrip, type KpiMetricItem } from '@/shared/ui/KpiStrip';
import type { AccessDeviationKpis, AccessDeviationView } from '../domain/accessDeviationTypes';

interface AccessDeviationsKpisProps {
  kpis: AccessDeviationKpis;
  isLoading?: boolean;
  className?: string;
  view?: AccessDeviationView;
}

export function AccessDeviationsKpis({
  kpis,
  isLoading = false,
  className,
  view = 'pending',
}: AccessDeviationsKpisProps) {
  const items = useMemo<KpiMetricItem[]>(() => {
    const open = kpis?.total ?? kpis?.open ?? 0;
    const critical = kpis?.critical ?? 0;
    const high = kpis?.high ?? 0;
    const unauthorized = kpis?.unauthorized ?? 0;
    const missing = kpis?.missing ?? 0;

    return [
      {
        id: 'open-deviations',
        label: view === 'pending' ? 'DESVÍOS PENDIENTES' : 'DESVÍOS DETECTADOS',
        value: (
          <>
            <KpiCountValue
              count={open}
              copy={view === 'pending'
                ? { zero: 'problemas únicos', singular: 'problema único', plural: 'problemas únicos' }
                : { zero: 'detecciones', singular: 'detección', plural: 'detecciones' }}
            />
            {view === 'history' && open > 0 ? (
              <span className="text-xs font-normal text-secondary-color">
                · {(kpis.unique ?? 0).toLocaleString('es-AR')} desvíos únicos
              </span>
            ) : null}
          </>
        ),
        tooltipTitle: view === 'pending' ? 'Pendientes únicos' : 'Detecciones del período',
        tooltipDescription: view === 'pending' ? 'Problemas únicos de accesos y cuentas pendientes de resolución, incluidos los detectados antes del período. Los falsos positivos y riesgos aceptados se consultan en el histórico.'
          : 'Cada detección se conserva. El mismo problema encontrado en dos evaluaciones suma dos detecciones. La cantidad de desvíos únicos agrupa esas repeticiones. Los indicadores respetan los filtros de la lista.',
      },
      {
        id: 'critical-deviations',
        label: 'CRÍTICOS',
        value: <KpiCountValue count={critical} copy={view === 'history'
          ? { zero: 'detecciones críticas', singular: 'detección crítica', plural: 'detecciones críticas' }
          : { zero: 'desvíos críticos', singular: 'desvío que requiere atención prioritaria', plural: 'desvíos que requieren atención prioritaria' }} />,
        tooltipTitle: view === 'history' ? 'Detecciones críticas' : 'Desvíos críticos',
        tooltipDescription: view === 'history' ? 'Detecciones de severidad crítica dentro del período y filtros seleccionados. Incluye repeticiones y casos ya resueltos; la opción de únicos sólo agrupa las filas de la tabla.' : 'Desvíos únicos pendientes de severidad crítica que requieren atención prioritaria.',
      },
      {
        id: 'high-deviations',
        label: 'ALTOS',
        value: <KpiCountValue count={high} copy={view === 'history'
          ? { zero: 'detecciones altas', singular: 'detección alta', plural: 'detecciones altas' }
          : { zero: 'desvíos altos', singular: 'desvío que requiere atención', plural: 'desvíos que requieren atención' }} />,
        tooltipTitle: view === 'history' ? 'Detecciones altas' : 'Desvíos altos',
        tooltipDescription: view === 'history' ? 'Detecciones de severidad alta dentro del período y filtros seleccionados, incluidas las repeticiones.' : 'Desvíos únicos pendientes de severidad alta.',
      },
      {
        id: 'unauthorized-access',
        label: 'ACCESOS NO AUTORIZADOS',
        value: <KpiCountValue count={unauthorized} copy={view === 'history'
          ? { zero: 'detecciones de accesos no autorizados', singular: 'detección', plural: 'detecciones' }
          : { zero: 'accesos no autorizados', singular: 'acceso encontrado', plural: 'accesos encontrados' }} />,
        tooltipTitle: 'Accesos de más',
        tooltipDescription: (view === 'history' ? 'Detecciones de accesos de más en el período, incluidas las repeticiones.' : 'Accesos de más pendientes de resolución.')
          + (SHOW_ORPHAN_REFERENCES ? ' Las cuentas huérfanas se cuentan como desvíos de cuentas.' : ''),
      },
      {
        id: 'missing-access',
        label: 'ACCESOS FALTANTES',
        value: <KpiCountValue count={missing} copy={view === 'history'
          ? { zero: 'detecciones de accesos faltantes', singular: 'detección', plural: 'detecciones' }
          : { zero: 'accesos requeridos ausentes', singular: 'acceso requerido ausente', plural: 'accesos requeridos ausentes' }} />,
        tooltipTitle: 'Accesos faltantes',
        tooltipDescription: view === 'history' ? 'Detecciones de accesos requeridos ausentes en el período, incluidas las repeticiones.' : 'Accesos esperados por roles o políticas cuya ausencia fue acreditada y sigue pendiente de resolución.',
      },
    ];
  }, [kpis, view]);

  return (
    <div className={`w-full px-1 py-1 ${className ?? ''}`}>
      <KpiStrip items={items} isLoading={isLoading} />
    </div>
  );
}
