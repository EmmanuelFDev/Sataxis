import { KpiCountValue, KpiStrip, MiniCircularGauge, type KpiMetricItem } from '@/shared/ui/KpiStrip';
import type { CertificationRunOverview } from '../domain/certificationRunOverview.types';
import { certificationPercentage, certificationPercentageNumber } from '../domain/certificationRunOverview.types';

export function CertificationRunOverviewIndicators({
  overview,
  incidentCount,
  loading = false,
  onOpenIncidents,
  onOpenFindings,
}: {
  overview: Omit<CertificationRunOverview, 'incidentGroups'> | null;
  incidentCount: number;
  loading?: boolean;
  onOpenIncidents?: () => void;
  onOpenFindings?: () => void;
}) {
  if (loading) return null;
  if (!overview) return null;

  const totalPeople = overview.totalPeople;
  const certifiedCount = overview.certifiedPeople;
  const peopleWithFindings = overview.peopleWithFindings;
  const incompleteCount = overview.coverageIncompletePeople;
  const completelyEvaluatedPeople = overview.completelyEvaluatedPeople ?? (totalPeople - incompleteCount);
  const totalFindings = overview.accessFindings + overview.nonAccessFindings;
  const incidents = incidentCount;

  const items: KpiMetricItem[] = [
    {
      id: 'certified-people',
      label: 'PERSONAS CONFORMES',
      leading: (
        <MiniCircularGauge
          value={certificationPercentageNumber(certifiedCount, totalPeople)}
        />
      ),
      value: (
        <KpiCountValue
          count={certifiedCount}
          copy={{
            zero: 'personas conformes',
            singular: `de ${totalPeople.toLocaleString('es-AR')} · ${certificationPercentage(certifiedCount, totalPeople)}`,
            plural: `de ${totalPeople.toLocaleString('es-AR')} · ${certificationPercentage(certifiedCount, totalPeople)}`,
          }}
        />
      ),
      tooltipTitle: 'Identidades con conformidad acreditada',
      tooltipDescription: 'Identidades con evaluación completa y sin desvíos de accesos ni de Cuentas, incluidas quienes no necesitan accesos dentro del alcance. El porcentaje se calcula sobre toda la población alcanzada. Las Identidades con cobertura incompleta quedan fuera de Conformes.',
    },
    {
      id: 'people-with-findings',
      label: 'PERSONAS CON DESVÍOS',
      value: completelyEvaluatedPeople === 0 && peopleWithFindings === 0 ? (
        <span className="font-normal text-secondary-color text-sm">No evaluable</span>
      ) : (
        <KpiCountValue
          count={peopleWithFindings}
          copy={{
            zero: 'personas con desvíos',
            singular: `identidad · ${certificationPercentage(peopleWithFindings, totalPeople)}`,
            plural: `identidades · ${certificationPercentage(peopleWithFindings, totalPeople)}`,
          }}
        />
      ),
      tooltipTitle: 'Identidades con problemas comprobados',
      tooltipDescription: completelyEvaluatedPeople === 0 && peopleWithFindings === 0
        ? 'No se pudieron evaluar desvíos por falta de evidencia de captura en los conectores.'
        : peopleWithFindings === 0
          ? 'No se registraron identidades con desvíos en esta ejecución.'
          : `${peopleWithFindings.toLocaleString('es-AR')} ${peopleWithFindings === 1 ? 'identidad tiene desvíos' : 'identidades tienen desvíos'} comprobados (${certificationPercentage(peopleWithFindings, totalPeople)} del alcance). Cada Identidad se cuenta una sola vez.`,
    },
    {
      id: 'coverage',
      label: 'COBERTURA',
      value: <KpiCountValue count={completelyEvaluatedPeople} copy={{
        zero: 'evaluaciones completas',
        singular: `de ${totalPeople.toLocaleString('es-AR')}`,
        plural: `de ${totalPeople.toLocaleString('es-AR')}`,
      }} />,
      tooltipTitle: 'Identidades con evaluación concluida',
      tooltipDescription: incompleteCount === 0
        ? `Se obtuvo evidencia completa para evaluar al 100% de la población (${totalPeople.toLocaleString('es-AR')} ${totalPeople === 1 ? 'identidad' : 'identidades'}).`
        : `${completelyEvaluatedPeople.toLocaleString('es-AR')} de ${totalPeople.toLocaleString('es-AR')} identidades evaluadas completamente (${certificationPercentage(completelyEvaluatedPeople, totalPeople)}). ${incompleteCount.toLocaleString('es-AR')} ${incompleteCount === 1 ? 'identidad quedó' : 'identidades quedaron'} con evaluación inconclusa por falta de evidencia de captura.`,
    },
    {
      id: 'access-findings',
      label: 'DESVÍOS',
      onClick: onOpenFindings,
      value: completelyEvaluatedPeople === 0 && totalFindings === 0 ? (
        <span className="font-normal text-secondary-color text-sm">No evaluable</span>
      ) : (
        <KpiCountValue count={totalFindings} copy={{ zero: 'desvíos', singular: 'desvío', plural: 'desvíos' }} />
      ),
      tooltipTitle: 'Desvíos detectados en esta ejecución',
      tooltipDescription: completelyEvaluatedPeople === 0 && totalFindings === 0
        ? 'No se detectaron ni descartaron desvíos porque ninguna persona pudo ser evaluada por falta de evidencia.'
        : totalFindings === 0
          ? 'No se detectaron desvíos de Roles, Permisos Técnicos ni Cuentas en esta ejecución.'
          : `Total de ${totalFindings.toLocaleString('es-AR')} ${totalFindings === 1 ? 'desvío detectado' : 'desvíos detectados'}: ${overview.accessFindings.toLocaleString('es-AR')} de Roles y Permisos Técnicos y ${overview.nonAccessFindings.toLocaleString('es-AR')} de Cuentas. Suma los desvíos detectados en esta ejecución. Una Identidad puede tener varios. Las incidencias que impiden evaluar se informan por separado.`,
    },
    {
      id: 'incidents', label: 'INCIDENCIAS', onClick: onOpenIncidents,
      value: <KpiCountValue count={incidents} copy={{ zero: 'incidencias', singular: 'incidencia', plural: 'incidencias' }} />,
      tooltipTitle: 'Incidencias de esta ejecución',
      tooltipDescription: 'Problemas únicos que impiden completar la evaluación: Cuenta receptora sin resolver, identificación o evidencia incompleta. Cada causa se cuenta una vez por Persona y destino, aunque afecte a varios accesos. Los desvíos confirmados de Cuenta se consultan en Desvíos.',
    },
  ];

  return (
    <section
      aria-label="Indicadores del resultado"
      className="space-y-2 pb-2"
      data-certification-tour="indicators"
    >
      <KpiStrip items={items} className="certificationSummaryKpis px-2 pt-2 pb-0" gap="gap-x-8 gap-y-4" />
      {/*       <p className="text-xs text-secondary-color">Una Identidad puede tener desvíos detectados y cobertura incompleta; esos dos indicadores pueden solaparse.</p>*/}
    </section>
  );
}
