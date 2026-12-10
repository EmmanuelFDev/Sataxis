import { AlertTriangle, LoaderCircle, ShieldCheck, Users } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { UiTooltip, type UiTooltipPage } from '@/components/tooltip/tooltip';
import { cn } from '@/lib/utils';
import type { CertificationEvidenceSourceDto } from '@/features/certification-process/domain/certificationExecution.types';
import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import { SHOW_FORBIDDEN_REFERENCES } from '@/shared/constants/forbiddenPresentation';
import { SHOW_UNMAPPED_INDICATOR } from '@/shared/constants/unmappedPresentation';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { DistributionProgressCard } from '@/shared/ui/Dashboard/DistributionProgressCard';
import { HeatmapGridCard } from '@/shared/ui/Dashboard/HeatmapGridCard';
import { EmptyState } from '@/shared/ui/EmptyState/EmptyState';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import type { CertificationRunIncidentGroup, CertificationRunOverview } from '../domain/certificationRunOverview.types';
import type { CertificationPersonResult } from '../domain/campaignTypes';
import { CERTIFICATION_PERSON_STATUS_DESCRIPTIONS } from '../domain/certificationPersonResultsPresentation';
import { certificationPercentage } from '../domain/certificationRunOverview.types';
import { CertificationSummarySectionHeader } from './CertificationSummarySectionHeader';
import { useEffect, useState } from 'react';

const wrappedSecondary = 'text-xs font-normal text-secondary-color whitespace-normal break-words';
const PEOPLE_PER_PAGE = 28;
const PEOPLE_HEATMAP_COLUMNS = 14;
const HEATMAP_DEMO_DEVIATIONS = [0, 1, 2, 4, 8] as const;

function personDeviationCount(result: CertificationPersonResult): number {
  return result.metrics.totalDeviationCount
    ?? result.metrics.findingCount + (result.metrics.accountFindingCount ?? 0);
}

function stableDemoRank(result: CertificationPersonResult): number {
  return String(result.person.personPublicId).split('').reduce(
    (hash, character) => Math.imul(hash ^ character.charCodeAt(0), 16777619) >>> 0,
    2166136261,
  );
}

function deviationMapClassName(value: number): string {
  if (value >= 80) return 'bg-red-500 dark:bg-red-400';
  if (value >= 60) return 'bg-red-400 dark:bg-red-500';
  if (value >= 40) return 'bg-red-300 dark:bg-red-600';
  if (value > 0) return 'bg-red-200 dark:bg-red-700';
  return 'bg-zinc-100/70 dark:bg-zinc-800';
}

function personMapStatusLabel(result: CertificationPersonResult): string {
  const hasDeviations = personDeviationCount(result) > 0;
  if (hasDeviations && result.metrics.status === 'CoverageIncomplete') return 'Con desvíos · cobertura incompleta';
  if (hasDeviations) return 'Con desvíos';
  if (result.metrics.status === 'CoverageIncomplete') return 'Cobertura incompleta';
  return 'Sin desvíos';
}

function personTooltipPages(result: CertificationPersonResult): readonly UiTooltipPage[] {
  const deviations = personDeviationCount(result);
  return [
    {
      eyebrow: result.person.employeeNumber || 'Identidad',
      title: result.person.personName,
      subtitle: CERTIFICATION_PERSON_STATUS_DESCRIPTIONS[result.metrics.status],
      meta: deviations > 0
        ? `${deviations.toLocaleString('es-AR')} ${deviations === 1 ? 'desvío' : 'desvíos'}`
        : personMapStatusLabel(result),
    },
    {
      eyebrow: 'Evaluación',
      title: `${result.metrics.evaluatedCount.toLocaleString('es-AR')} de ${result.metrics.totalItems.toLocaleString('es-AR')} accesos evaluados`,
      subtitle: `${result.metrics.notEvaluableCount.toLocaleString('es-AR')} no evaluables · ${deviations.toLocaleString('es-AR')} ${deviations === 1 ? 'desvío' : 'desvíos'}`,
      meta: result.metrics.evidenceComplete ? 'Evidencia completa' : 'Evidencia incompleta',
    },
  ];
}

export function CertificationCurrentStatusMapSkeleton() {
  return <section className="mt-4 min-h-[92px]" aria-label="Cargando Identidades con desvíos">
    <CertificationSummarySectionHeader
      title="Identidades con desvíos"
      icon={<Users className="size-4 text-primary-color" />}
    />
    <div className="mt-2 grid w-full grid-cols-[repeat(14,16px)] gap-1" aria-hidden="true">
      {Array.from({ length: PEOPLE_PER_PAGE }, (_, index) => (
        <Skeleton key={index} className="size-4 rounded-[5px]" />
      ))}
    </div>
    <div className="mt-3 flex items-center justify-center gap-2" aria-hidden="true">
      <Skeleton className="h-3 w-16" />
      <Skeleton className="h-2 w-36 rounded-full" />
      <Skeleton className="h-3 w-8" />
    </div>
  </section>;
}

export function CertificationCurrentStatusMap({ personResults, enableDemoData = false, remote, onPersonSelect }: {
  personResults: CertificationPersonResult[];
  enableDemoData?: boolean;
  remote?: { page: number; pageSize: number; total: number; maximumDeviationCount: number; loading?: boolean; onPageChange: (page: number) => void };
  onPersonSelect?: (person: CertificationPersonResult) => void;
}) {
  const [peoplePage, setPeoplePage] = useState(1);
  const peopleIdentity = personResults.map(result =>
    `${result.person.personPublicId}:${result.metrics.status}:${personDeviationCount(result)}`).join('\u0000');
  useEffect(() => setPeoplePage(1), [peopleIdentity]);
  const evaluatedPeople = personResults.filter(result => result.metrics.status !== 'CoverageIncomplete');
  const useDemoPeople = enableDemoData && evaluatedPeople.length === 0 && personResults.length > 0;
  const hasEvaluatedItems = useDemoPeople || personResults.some(result => result.metrics.evaluatedCount > 0);
  const heatmapPeople = useDemoPeople
    ? personResults.map((result, index) => {
      const deviations = HEATMAP_DEMO_DEVIATIONS[index % HEATMAP_DEMO_DEVIATIONS.length];
      return {
        ...result,
        metrics: {
          ...result.metrics,
          status: deviations > 0 ? 'WithFindings' as const : 'CertifiedWithoutFindings' as const,
          findingCount: deviations,
          accountFindingCount: 0,
          totalDeviationCount: deviations,
          evidenceComplete: true,
        },
      };
    })
    : evaluatedPeople;
  const orderedPeople = useDemoPeople
    ? [...heatmapPeople].sort((left, right) => stableDemoRank(left) - stableDemoRank(right))
    : heatmapPeople;
  const peoplePageCount = Math.max(1, Math.ceil(orderedPeople.length / PEOPLE_PER_PAGE));
  const currentPeoplePage = remote?.page ?? Math.min(peoplePage, peoplePageCount);
  const effectivePageSize = remote?.pageSize ?? PEOPLE_PER_PAGE;
  const totalPeople = remote?.total ?? heatmapPeople.length;
  const firstPersonIndex = (currentPeoplePage - 1) * effectivePageSize;
  const visiblePeople = remote ? orderedPeople : orderedPeople.slice(firstPersonIndex, firstPersonIndex + effectivePageSize);
  const maxDeviationCount = remote?.maximumDeviationCount ?? Math.max(0, ...heatmapPeople.map(personDeviationCount));
  const heatmapValues = visiblePeople.map(result => maxDeviationCount > 0
    ? Math.round(personDeviationCount(result) / maxDeviationCount * 100)
    : 0);
  const heatmapColumnCount = Math.min(PEOPLE_HEATMAP_COLUMNS, Math.max(1, visiblePeople.length));
  const heatmapMatrix = Array.from({ length: Math.ceil(heatmapValues.length / heatmapColumnCount) }, (_, rowIndex) =>
    heatmapValues.slice(rowIndex * heatmapColumnCount, rowIndex * heatmapColumnCount + heatmapColumnCount));
  const visiblePersonAt = (rowIndex: number, columnIndex: number) =>
    visiblePeople[rowIndex * heatmapColumnCount + columnIndex];

  if (personResults.length === 0 || heatmapPeople.length === 0 || !hasEvaluatedItems) {
    return <section className="mt-4 min-h-[92px]">
      <CertificationSummarySectionHeader
        title="Identidades con desvíos"
        icon={<Users className="size-4 text-primary-color" />}
      />
      <EmptyState
        icon={<AlertTriangle className='text-secondary-color' />}
        title="Sin evaluaciones disponibles"
        description="No hay identidades con accesos evaluados para determinar desvíos."
        size="sm"
        className="!py-4"
      />
    </section>;
  }

  if (maxDeviationCount <= 0) {
    return <section className="mt-4 min-h-[92px]">
      <CertificationSummarySectionHeader
        title="Identidades con desvíos"
        icon={<Users className="size-4 text-primary-color" />}
      />
      <EmptyState
        icon={<ShieldCheck />}
        iconTone="success"
        title="No se detectaron identidades con desvíos"
        description="Las identidades evaluadas no presentan problemas de acceso."
        size="sm"
        className="!py-4"
      />
    </section>;
  }

  return <section className="relative mt-4 min-h-[92px]">
    {remote?.loading && <div className="pointer-events-none absolute inset-0 z-10 flex items-center justify-center rounded-md bg-background/45" role="status" aria-label="Actualizando mapa de Identidades">
      <LoaderCircle className="size-4 animate-spin text-secondary-color" />
    </div>}
    {visiblePeople.length > 0 && <>
      <HeatmapGridCard
        title="Identidades con desvíos"
        titleIcon={<Users className="size-4 text-primary-color" />}
        description=""
        matrix={heatmapMatrix}
        yLabels={heatmapMatrix.map(() => '')}
        showAxes={false}
        columnCount={heatmapColumnCount}
        collectionCellSize={16}
        fillCollectionWidth
        cellCount={visiblePeople.length}
        tone="red"
        minLegend="0"
        maxLegend="100%"
        legendClassName="from-red-100 via-red-300 to-red-500 dark:from-red-800 dark:via-red-600 dark:to-red-400"
        zeroState={{ label: 'Sin desvíos', className: 'bg-zinc-100/70 dark:bg-zinc-800' }}
        compact
        getCellClassName={(_, __, value) => deviationMapClassName(value)}
        getCellAriaLabel={(rowIndex, columnIndex) => {
          const result = visiblePersonAt(rowIndex, columnIndex);
          if (!result) return undefined;
          return `${result.person.personName}. ${personMapStatusLabel(result)}`;
        }}
        getTooltipPages={(rowIndex, columnIndex) => {
          const result = visiblePersonAt(rowIndex, columnIndex);
          return result ? personTooltipPages(result) : [];
        }}
        onCellClick={(rowIndex, columnIndex) => {
          const result = visiblePersonAt(rowIndex, columnIndex);
          if (result) onPersonSelect?.(result);
        }}
      />
      {totalPeople > effectivePageSize && <div className="mt-1 flex items-center justify-between border-t border-soft pt-1">
        <span className="text-xs text-secondary-color">Identidades {firstPersonIndex + 1}–{firstPersonIndex + visiblePeople.length} de {totalPeople.toLocaleString('es-AR')}</span>
        <div className="w-32 shrink-0">
          <Pagination page={currentPeoplePage} pageSize={effectivePageSize} total={totalPeople} itemLabel="identidades" minimal onPageChange={nextPage => remote ? remote.onPageChange(nextPage) : setPeoplePage(nextPage)} />
        </div>
      </div>}
    </>}
  </section>;
}

function SummaryMetricRow({
  label,
  value,
  secondary,
  colorClassName,
  tooltip,
}: {
  label: string;
  value: string;
  secondary?: string;
  colorClassName?: string;
  tooltip: string;
}) {
  const row = <div data-distribution-metric
    className="grid grid-cols-[minmax(0,1fr)_minmax(0,1fr)] items-start gap-x-3 rounded-md px-1.5 py-0.5 text-xs transition-colors -mx-1.5 hover:bg-zinc-50 dark:hover:bg-zinc-900">
    <div className="flex min-w-0 items-center gap-1.5">
      {colorClassName && <span data-metric-dot className={cn('size-2 shrink-0 rounded-full', colorClassName)} aria-hidden="true" />}
      <span className="truncate font-medium text-zinc-600 dark:text-zinc-400">{label}</span>
    </div>
    <CellTextStack
      primary={value}
      secondary={secondary}
      className="!h-auto !text-right"
      primaryClassName="text-xs font-semibold text-primary-color leading-5 whitespace-normal break-words"
      secondaryClassName="text-xs font-normal text-secondary-color leading-5 whitespace-normal break-words"
    />
  </div>;
  return <UiTooltip text={tooltip} triggerClassName="w-full" side="top" align="start">{row}</UiTooltip>;
}

function normalizeEvidenceStatus(status: string): string {
  return status.trim().toLocaleLowerCase('es-AR').replace(/[\s_-]+/g, '');
}

function connectorKey(value: string | number): string {
  return String(value).trim().toLowerCase();
}

function evidenceSourceNeedsAttention(source: CertificationEvidenceSourceDto): boolean {
  const status = normalizeEvidenceStatus(source.status);
  return !source.evidenceAvailable
    || source.errorCount > 0
    || source.warningCount > 0
    || status === 'failed'
    || status === 'fallida'
    || status === 'error'
    || status === 'completedwithwarnings'
    || status === 'completadaconadvertencias';
}

function evidenceSourceReason(source: CertificationEvidenceSourceDto): string {
  if (source.message.trim()) return source.message.trim();
  if (!source.evidenceAvailable) return 'El Conector no aportó evidencia utilizable para completar la evaluación.';
  if (source.errorCount > 0) return 'La captura registró errores que requieren revisión.';
  return 'La captura finalizó con advertencias que requieren revisión.';
}

function EvidenceSourceProblemRow({ source, incidentCount }: {
  source: CertificationEvidenceSourceDto;
  incidentCount: number | undefined;
}) {
  return <div className="min-w-0 border-t border-soft py-2 first:border-t-0">
    <div className="flex min-w-0 items-start justify-between gap-4">
      <CellTextStack
        primary={source.connectorName || source.connectorCode || 'Conector sin identificar'}
        secondary={evidenceSourceReason(source)}
        className="!h-auto min-w-0"
        primaryClassName="text-xs font-semibold text-primary-color whitespace-normal break-words"
        secondaryClassName={wrappedSecondary}
      />
      <span className="shrink-0 text-xs font-normal text-secondary-color">
        {incidentCount === undefined ? 'Consultando incidencias...' : incidentCount > 0
          ? `${incidentCount.toLocaleString('es-AR')} ${incidentCount === 1 ? 'incidencia' : 'incidencias'}`
          : 'Sin incidencias vinculadas'}
      </span>
    </div>
  </div>;
}

export function CertificationRunOutcomeSummary({ overview, evidenceSources = [], incidentGroups, incidentCount,
  connectorIncidentCounts, loading = false, error, onRetry, onOpenIncidents }: {
    overview: Omit<CertificationRunOverview, 'incidentGroups'> | null;
    evidenceSources?: CertificationEvidenceSourceDto[];
    incidentGroups?: readonly CertificationRunIncidentGroup[];
    incidentCount?: number;
    connectorIncidentCounts?: Readonly<Record<string, number>>;
    loading?: boolean;
    error?: string | null;
    onRetry?: () => void;
    onOpenIncidents?: () => void;
  }) {
  if (!overview) return null;
  const people = [
    {
      label: 'Conformes', value: overview.certifiedPeople, colorClassName: 'bg-emerald-500',
      tooltip: 'Identidades con evaluación completa y sin desvíos de accesos ni de Cuentas. Incluye quienes no necesitan accesos dentro del alcance. Porcentaje sobre toda la población alcanzada.'
    },
    {
      label: 'Con desvíos', value: overview.completelyEvaluatedPeople - overview.certifiedPeople, colorClassName: 'bg-red-500',
      tooltip: 'Identidades con evaluación completa y al menos un desvío de accesos o de Cuentas. Quienes tienen desvíos y cobertura incompleta se cuentan en Cobertura incompleta. Porcentaje sobre toda la población alcanzada.'
    },
    {
      label: 'Con cobertura incompleta', value: overview.coverageIncompletePeople, colorClassName: 'bg-zinc-200',
      tooltip: 'Identidades cuya evaluación no pudo concluirse por falta de evidencia o por incidencias. Pueden tener accesos conformes y desvíos conocidos. Porcentaje sobre toda la población alcanzada.'
    },
  ].map(item => ({ ...item, percentage: overview.totalPeople > 0 ? Math.round(item.value / overview.totalPeople * 100) : 0 }));
  const accesses = [
    {
      label: 'Conformes', value: overview.compliantAccesses, colorClassName: 'bg-emerald-500',
      tooltip: 'Roles y Permisos Técnicos cuyo acceso observado coincide con el esperado. No indica por sí solo que toda la Identidad sea conforme. Porcentaje sobre los accesos registrados del alcance.'
    },
    {
      label: 'Excedentes', value: overview.excessAccesses, colorClassName: 'bg-destructive',
      tooltip: 'Roles y Permisos Técnicos observados que la Identidad no necesita según el modelo esperado. Porcentaje sobre los accesos registrados del alcance.'
    },
    ...(SHOW_FORBIDDEN_REFERENCES ? [{
      label: 'Prohibidos', value: overview.forbiddenAccesses, colorClassName: 'bg-destructive',
      tooltip: 'Roles y Permisos Técnicos clasificados como prohibidos por las reglas de evaluación. Porcentaje sobre los accesos registrados del alcance.'
    }] : []),
    {
      label: 'Faltantes', value: overview.missingAccesses, colorClassName: 'bg-amber-400',
      tooltip: 'Roles y Permisos Técnicos requeridos que no fueron encontrados con evidencia suficiente. La falta de evidencia se informa como No evaluable. Porcentaje sobre los accesos registrados del alcance.'
    },
    ...(SHOW_ORPHAN_REFERENCES ? [{
      label: 'Huérfanos', value: overview.orphanAccesses, colorClassName: 'bg-muted-foreground', animate: false,
      tooltip: 'Roles y Permisos Técnicos clasificados como huérfanos por la evaluación. Los desvíos de Cuentas se informan por separado. Porcentaje sobre los accesos registrados del alcance.'
    }] : []),
    ...(SHOW_UNMAPPED_INDICATOR ? [{
      label: 'Sin mapear', value: overview.unmappedAccesses, colorClassName: 'bg-blue-500',
      tooltip: 'Ítems de Roles y Permisos Técnicos sin acceso esperado ni observado. No cuenta accesos externos no catalogados. Porcentaje sobre los accesos registrados del alcance.'
    }] : []),
    {
      label: 'No evaluables', value: overview.notEvaluableAccesses, colorClassName: 'bg-zinc-200', animate: false,
      tooltip: 'Roles y Permisos Técnicos cuya comparación no pudo resolverse por falta de evidencia o incidencias. No acreditan presencia ni ausencia. Porcentaje sobre los accesos registrados del alcance.'
    },
    ...(overview.notApplicableAccesses > 0
      ? [{
        label: 'No aplicables', value: overview.notApplicableAccesses, colorClassName: 'bg-zinc-200', animate: false,
        tooltip: 'Roles y Permisos Técnicos clasificados como no aplicables. Se excluyen de los accesos evaluados y del denominador de cobertura. Porcentaje sobre los accesos registrados del alcance.'
      }] : []),
  ].map(item => ({ ...item, percentage: overview.totalAccesses > 0 ? Math.round(item.value / overview.totalAccesses * 100) : 0 }));
  const applicable = overview.totalAccesses - overview.notApplicableAccesses;
  const hasEvidenceProblems = overview.partialEvidenceSources > 0 || overview.unavailableEvidenceSources > 0;
  const evidenceProblems = evidenceSources.filter(evidenceSourceNeedsAttention);
  const incidentsByConnector = incidentGroups?.reduce((counts, group) => {
    if (group.connectorId === null) return counts;
    const key = connectorKey(group.connectorId);
    counts.set(key, (counts.get(key) ?? 0) + group.incidentCount);
    return counts;
  }, new Map<string, number>());
  return <div className="certificationSummarySection min-w-0 pt-4" data-certification-tour="outcome">
    <section className="pb-6">
      <DistributionProgressCard title="Resultado de Identidades" total={`${overview.totalPeople.toLocaleString('es-AR')} ${overview.totalPeople === 1 ? 'identidad' : 'identidades'}`}
        titleIcon={<Users className="size-4" />} totalAsAction
        description="Conformidad y cobertura sobre la población seleccionada." items={people} layout="list"
        emptyText="Sin resultados aplicables para mostrar." interactiveSegments animateSegments />
      <div className="mt-2 grid grid-cols-1 gap-x-4 gap-y-2 sm:grid-cols-2">
        <SummaryMetricRow
          label="Identidades con evaluación completa"
          value={`${overview.completelyEvaluatedPeople.toLocaleString('es-AR')} de ${overview.totalPeople.toLocaleString('es-AR')} · ${certificationPercentage(overview.completelyEvaluatedPeople, overview.totalPeople)}`}
          tooltip="Incluye Identidades con y sin desvíos cuya evaluación pudo concluirse, también quienes no necesitan accesos dentro del alcance. Excluye cobertura incompleta."
        />
      </div>
    </section>
    <section className="border-t border-soft py-6">
      <DistributionProgressCard title="Distribución de accesos" total={`${overview.totalAccesses.toLocaleString('es-AR')} accesos`}
        titleIcon={<ShieldCheck className="size-4" />} totalAsAction
        description="Roles y Permisos Técnicos del alcance." items={accesses} layout="list" interactiveSegments animateSegments />
      <UiTooltip
        text="Accesos evaluados sobre el total de accesos aplicables registrados, incluidos los no evaluables. No acredita accesos que una captura incompleta no pudo descubrir."
        triggerClassName="mt-2 w-full"
        side="top"
        align="start"
      >
        <div className="flex min-w-0 items-center justify-between gap-3 rounded-md px-1.5 py-0.5 text-xs transition-colors -mx-1.5 hover:bg-zinc-50 dark:hover:bg-zinc-900"
          aria-label="Indicador de accesos evaluados">
          <span className="font-medium text-secondary-color">Accesos evaluados</span>
          <span className="shrink-0 text-right">
            <strong className="font-semibold text-primary-color">{certificationPercentage(overview.evaluatedAccesses, applicable)}</strong>
            <span className="ml-1.5 font-normal text-secondary-color">
              · {overview.evaluatedAccesses.toLocaleString('es-AR')} de {applicable.toLocaleString('es-AR')} aplicables
            </span>
          </span>
        </div>
      </UiTooltip>
    </section>
    {hasEvidenceProblems && <section className="border-t border-soft py-4">
      <CertificationSummarySectionHeader
        title="Problemas que requieren atención"
        icon={<AlertTriangle className="size-4 text-primary-color" />}
        subtitle="Fuentes cuya captura fue parcial o no aportó evidencia utilizable."
        action={incidentCount === undefined ? undefined : `${incidentCount.toLocaleString('es-AR')} incidencias`}
      />
      {error ? <div role="alert" className="text-xs text-secondary-color"><p>{error}</p>
        {onRetry && <Button variant="outline" onClick={onRetry}>Reintentar</Button>}</div> : evidenceProblems.length > 0
        ? <div className="mt-1" aria-label="Conectores con problemas en la evidencia">
          {evidenceProblems.map(source => <EvidenceSourceProblemRow
            key={`${String(source.connectorId)}:${String(source.connectorRunId ?? '')}`}
            source={source}
            incidentCount={loading ? undefined : connectorIncidentCounts
              ? connectorIncidentCounts[connectorKey(source.connectorId)] ?? 0
              : incidentsByConnector ? incidentsByConnector.get(connectorKey(source.connectorId)) ?? 0 : undefined}
          />)}
        </div>
        : <p role="status" className="pt-2 text-xs leading-relaxed text-secondary-color">
          El resumen indica evidencia incompleta, pero esta ejecución no conserva el detalle del Conector que produjo el problema.
        </p>}
      {onOpenIncidents && <div className="flex justify-center pt-3">
        <Button type="button" variant="ghost" size="sm" onClick={onOpenIncidents}>Ver más</Button>
      </div>}
    </section>}
  </div>;
}
