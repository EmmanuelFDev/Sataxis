import { useCanReadReport } from '@/features/reports-catalog/hooks/useReportAccess';
import Button from '@/components/ui/AxisButton/Button';
import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import { SHOW_FORBIDDEN_REFERENCES } from '@/shared/constants/forbiddenPresentation';
import { SHOW_UNMAPPED_INDICATOR } from '@/shared/constants/unmappedPresentation';
import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { accessDeviationsForRunNavigation } from '@/features/access-deviations/domain/accessDeviationsNavigation';
import { certificationReportNavigation } from '@/features/reports-catalog/reportsCatalogNavigation';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { DistributionProgressCard } from '@/shared/ui/Dashboard/DistributionProgressCard';
import { KpiStatCard } from '@/shared/ui/Dashboard/KpiStatCard';
import { getTickGaugeTheme, TickGaugeCard } from '@/shared/ui/Dashboard/TickGaugeCard';
import {
  DataTable,
  DATA_TABLE_GROUP_BACKGROUNDS,
  type DataTableColDef,
  type DataTableGroupDefinition,
  type DataTableRowGrouping,
} from '@/shared/ui/DataTable';
import { DetailHeader } from '@/shared/ui/DetailHeader';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { KpiStrip } from '@/shared/ui/KpiStrip/KpiStrip';
import {
  LabelAccordion,
  LinearPropertyRow,
} from '@/shared/ui/LabelAccordion/LabelAccordion';
import { Pill } from '@/shared/ui/Pill/Pill';
import { CertificationTableMessage, CertificationTableNoRowsOverlay } from './CertificationTableMessage';
import { SplitDetailHeader } from '@/shared/ui/SplitLayout/SplitDetailHeader';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import type { CertificationEvidencePackageDto, CertificationEvidenceSourceDto } from '@/features/certification-process/domain/certificationExecution.types';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import {
  Activity,
  AlertCircle,
  AlertTriangle,
  AppWindow,
  Calendar,
  CheckCircle2,
  Clock,
  Database,
  FileCheck,
  FileText,
  Layers,
  Server,
  ShieldCheck,
  Users,
  Zap,
} from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';
import { FilterBar } from '@/shared/ui/FilterBar/FilterBar';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { Link } from 'react-router-dom';
import { nextColumnSort, SortableColumnButton, type ColumnSort } from '../../../shared/ui/DataTable/SortableHeader';
import { Pagination } from '../../../shared/ui/Pagination/Pagination';
import { t, technicalJsonForDisplay, type AnyRecord } from '../../../utils/display';
import { AccountDiscoveryRunPanel } from '../../account-discovery/AccountDiscoveryRunPanel';
import { campaignRunMetrics, dateTime, durationLabel, get, number, overallSeverity, runFrom, scopeLabel, severityDistribution, severityLabel, statusLabel, text } from '../domain/campaignPresentation';
import type { RunDetail } from '../domain/campaignTypes';
import type { CertificationRunCoverageRow } from '../domain/certificationRunCoverage.types';
import { CertificationRunCoveragePanel } from './CertificationRunCoveragePanel';
import type { CertificationHierarchyLoadingPolicy } from '../domain/certificationHierarchyLoadingPolicy';
import { CampaignPersonResultsDataGrid } from './CampaignPersonResultsDataGrid';
import './CampaignRunSummary.css';
import { CampaignRunTimeline } from './CampaignRunTimeline';
import { CampaignRunScopeSelection } from './CampaignRunScopeSelection';
import { CertificationCurrentStatusMap, CertificationRunOutcomeSummary } from './CertificationRunOutcomeSummary';
import { CertificationSummarySectionHeader } from './CertificationSummarySectionHeader';
import { certificationFindingScopeLabel, certificationOverviewAccessMetrics, type CertificationRunOverview } from '../domain/certificationRunOverview.types';
import { CertificationHierarchyPanel } from './CertificationHierarchyPanel';
import { CertificationRunFindingsTable } from './CertificationRunFindingsTable';
import { useRememberedViewState } from '@/shared/hooks/useRememberedViewState';
import { CertificationResultCell } from './CertificationResultCell';
import { UnclassifiedExternalAccessesPanel } from './UnclassifiedExternalAccessesPanel';

type CampaignRunSummaryTab =
  | 'overview'
  | 'hierarchy'
  | 'nominal'
  | 'evidence'
  | 'findings'
  | 'accounts'
  | 'external-accesses'
  | 'timeline';

const HIERARCHY_LOADING_POLICY = {
  mode: 'viewport',
  maxAutoExpandDepth: 2,
  observerSettleMs: 20,
} satisfies CertificationHierarchyLoadingPolicy;

interface CampaignRunContextAccordionProps {
  run: AnyRecord;
  campaign: AnyRecord;
  scope: AnyRecord;
  items: AnyRecord[];
  personResults: AnyRecord[];
  platforms: CertificationRunCoverageRow[];
  technicalScopeApplications: AnyRecord[];
  ianaTimeZone: string;
  compact?: boolean;
}

function CampaignRunContextAccordion({
  run,
  campaign,
  scope,
  items,
  personResults,
  platforms,
  technicalScopeApplications,
  ianaTimeZone,
  compact = false,
}: CampaignRunContextAccordionProps) {
  const startedAt = text(run, 'StartedAt', 'startedAt');
  const finishedAt = text(run, 'FinishedAt', 'finishedAt');
  const retryOfRunId = text(run, 'RetryOfRunId', 'retryOfRunId');
  const sourceDimensionsValue = get(scope, 'SourceDimensions', 'sourceDimensions');
  const sourceDimensions = Array.isArray(sourceDimensionsValue) ? sourceDimensionsValue as AnyRecord[] : [];
  const scopeName = text(campaign, 'ScopeName', 'scopeName')
    || text(scope, 'Summary', 'summary', 'scopeName', 'tribeName')
    || 'Alcance definido';
  const scopeType = scopeLabel(
    text(campaign, 'ScopeType', 'scopeType')
    || text(scope, 'scopeType')
    || text(sourceDimensions[0], 'Type', 'type'),
  );

  const rawScopeText = text(campaign, 'ScopeName', 'scopeName')
    || text(scope, 'Summary', 'summary', 'scopeName', 'tribeName')
    || '';
  const rawSegments = (rawScopeText || scopeName).split(/\s*·\s*/).map(s => s.trim()).filter(Boolean);
  const scopeOrientation = rawSegments[0] || (scopeType === '-' ? scopeName : `${scopeType}: ${scopeName}`);

  const findCount = (keywordRegex: RegExp, fallbackCount: number) => {
    for (const seg of rawSegments.slice(1)) {
      const match = seg.match(new RegExp(`^([\\d.,]+)\\s*${keywordRegex.source}`, 'i'));
      if (match) return match[1];
    }
    return fallbackCount > 0 ? fallbackCount.toLocaleString('es-AR') : null;
  };

  const peopleCount = findCount(/persona/i, personResults.length);
  const platformsCount = findCount(/plataforma/i, platforms.length);
  const appsCount = findCount(/aplicaci/i, technicalScopeApplications.length);
  const permissionsCount = findCount(/permiso/i, items.length);

  const verifiedAt = text(run, 'VerifiedAt', 'verifiedAt');
  const verificationComment = text(run, 'VerificationComment', 'verificationComment');

  return (
    <LabelAccordion
      title="Propiedades"
      icon={<Layers />}
      className="certificationSummaryProperties"
      action={
        retryOfRunId ? (
          <div className="flex items-center gap-2">
            <Pill size="sm" variant="slate">Reintento de ejecución</Pill>
          </div>
        ) : undefined
      }
      defaultOpen
    >
      <div className="space-y-3">
        <div className="space-y-0">
          {!compact && <LinearPropertyRow
            label="Alcance"
            icon={<Layers className="w-3.5 h-3.5" />}
            tooltip="Orientación y delimitación del alcance configurado para esta campaña."
          >
            <span>{scopeOrientation}</span>
          </LinearPropertyRow>}

          {!compact && peopleCount && (
            <LinearPropertyRow
              label="Identidades"
              icon={<Users className="w-3.5 h-3.5" />}
              tooltip={`${peopleCount} identidades evaluadas en el alcance de la certificación.`}
            >
              <span>{peopleCount} identidades</span>
            </LinearPropertyRow>
          )}

          {platformsCount && (
            <LinearPropertyRow
              label="Plataformas"
              icon={<Server className="w-3.5 h-3.5" />}
              tooltip={`${platformsCount} plataformas técnicas incluidas en el alcance.`}
            >
              <span>{platformsCount} plataformas</span>
            </LinearPropertyRow>
          )}

          {appsCount && (
            <LinearPropertyRow
              label="Aplicaciones"
              icon={<AppWindow className="w-3.5 h-3.5" />}
              tooltip={`${appsCount} aplicaciones de negocio cubiertas en la evaluación.`}
            >
              <span>{appsCount} aplicaciones</span>
            </LinearPropertyRow>
          )}

          {permissionsCount && (
            <LinearPropertyRow
              label="Permisos"
              icon={<ShieldCheck className="w-3.5 h-3.5" />}
              tooltip={`${permissionsCount} permisos y roles técnicos evaluados.`}
            >
              <span>{permissionsCount} permisos</span>
            </LinearPropertyRow>
          )}

          {!compact && <LinearPropertyRow
            label="Inicio"
            icon={<Calendar className="w-3.5 h-3.5" />}
            tooltip={`La ejecución inició el ${dateTime(startedAt, ianaTimeZone)}.`}
          >
            <span>{dateTime(startedAt, ianaTimeZone)}</span>
          </LinearPropertyRow>}

          {!compact && <LinearPropertyRow
            label="Fin"
            icon={<Calendar className="w-3.5 h-3.5" />}
            tooltip={`La ejecución finalizó el ${dateTime(finishedAt, ianaTimeZone)}.`}
          >
            <span>{dateTime(finishedAt, ianaTimeZone)}</span>
          </LinearPropertyRow>}

          <LinearPropertyRow
            label="Duración"
            icon={<Clock className="w-3.5 h-3.5" />}
            tooltip={`Iniciado: ${dateTime(startedAt, ianaTimeZone)} · Finalizado: ${dateTime(finishedAt, ianaTimeZone)}`}
          >
            <span>{durationLabel(startedAt, finishedAt)}</span>
          </LinearPropertyRow>

          {!compact && <LinearPropertyRow
            label="Estado"
            icon={<Activity className="w-3.5 h-3.5" />}
            tooltip="Estado operativo y de revisión de la ejecución. Finalizar o verificar no acredita por sí solo cobertura completa ni ausencia de desvíos."
          >
            <span>{statusLabel(run)}</span>
          </LinearPropertyRow>}

          {verifiedAt && (
            <LinearPropertyRow
              label="Motivo"
              icon={<FileText className="w-3.5 h-3.5" />}
              tooltip="Motivo de la verificación"
            >
              <span>{verificationComment || 'Sin comentario informado.'}</span>
            </LinearPropertyRow>
          )}
        </div>
      </div>
    </LabelAccordion>
  );
}

export function CampaignRunSeveritiesAccordion({
  severities,
  totalFindings,
  overview,
  defaultOpen = true,
}: {
  severities: { label: string; value: number; tone: string }[];
  totalFindings: number;
  overview?: Omit<CertificationRunOverview, 'incidentGroups'> | null;
  defaultOpen?: boolean;
}) {
  const visibleSeverities = severities.filter(s => s.value > 0);
  if (totalFindings <= 0 || (visibleSeverities.length === 0 && !overview)) return null;

  return (
    <LabelAccordion
      title={visibleSeverities.length > 0 ? 'Severidad de los desvíos' : 'Desvíos detectados'}
      icon={<AlertCircle />}
      defaultOpen={defaultOpen}
      action={
        <UiTooltip text="Total de desvíos de accesos y de Cuentas u otros controles. No equivale al número de accesos con desvíos ni al de Identidades afectadas. Las incidencias que impiden evaluar se presentan por separado.">
          <span className="text-xs font-semibold text-secondary-color">
            {totalFindings.toLocaleString('es-AR')} {totalFindings === 1 ? 'desvío' : 'desvíos'}
          </span>
        </UiTooltip>
      }
    >
      {overview && <p className="pb-2 text-xs leading-relaxed text-secondary-color">{certificationFindingScopeLabel(overview)}</p>}
      <div className="space-y-0">
        {visibleSeverities.map(sev => {
          const pct = totalFindings > 0 ? Math.round((sev.value / totalFindings) * 100) : 0;
          return (
            <LinearPropertyRow
              key={sev.label}
              label={sev.label}
              icon={<AlertCircle className="w-3.5 h-3.5" />}
              tooltip={`Desvíos con severidad ${sev.label.toLowerCase()}, de accesos y de Cuentas u otros controles. El porcentaje se calcula sobre todos los desvíos de la ejecución, no sobre Identidades ni accesos.`}
            >
              <span className="text-xs">
                <strong className="font-semibold text-primary-color">{sev.value.toLocaleString('es-AR')}</strong>
                <span className="text-secondary-color ml-1.5">({pct}%)</span>
              </span>
            </LinearPropertyRow>
          );
        })}
      </div>
    </LabelAccordion>
  );
}

export function CampaignRunSummary({ detail, ianaTimeZone, onClose, onRetry, retrying, onVerify = () => undefined, verifying = false, canManageDiscovery = false }: { detail: RunDetail; ianaTimeZone: string; onClose?: () => void; onRetry: () => void; retrying: boolean; onVerify?: () => void; verifying?: boolean; canManageDiscovery?: boolean }) {
  const canReadReport = useCanReadReport('CERT_CAMPAIGN_RESULTS');
  const [activeTab, setActiveTab] = useState<CampaignRunSummaryTab>('overview');
  const run = runFrom(detail); const campaign = detail.campaign ?? {}; const scope = detail.campaignScope ?? {}; const evaluations = (detail.evaluations ?? []).map(evaluation => ({ ...evaluation })); const items = detail.items?.length ? detail.items : evaluations; const personResults = detail.personResults ?? []; const accessDeviations = (detail.accessDeviations ?? []).map(deviation => ({ ...deviation })); const campaignEvents = detail.eventDetails?.length ? detail.eventDetails : detail.events ?? []; const evidence = detail.certificationEvidencePackage ?? {}; const evidenceSources = detail.evidenceSources ?? [];
  const metrics = campaignRunMetrics(run, items, accessDeviations); const { total, compliant, missing, excess, forbidden, orphan, unmapped, notEvaluable, evaluated, findings, inconsistencies } = metrics;
  const runStatus = text(run, 'Status', 'status').replace(/[\s_-]/g, '').toLowerCase(); const noEvidence = runStatus === 'noevidence' || (evaluated === 0 && notEvaluable > 0); const compliance = evaluated > 0 ? Math.round((compliant / evaluated) * 1000) / 10 : 0; const maximumSeverity = overallSeverity(accessDeviations, items); const duration = durationLabel(text(run, 'StartedAt', 'startedAt'), text(run, 'FinishedAt', 'finishedAt'));
  const results = [{ label: 'Conformes', value: compliant, tone: 'success' }, { label: 'Faltantes', value: missing, tone: 'warning' }, { label: 'Excesivos', value: excess, tone: 'danger' }, ...(SHOW_FORBIDDEN_REFERENCES ? [{ label: 'Prohibidos', value: forbidden, tone: 'critical' }] : []), ...(SHOW_ORPHAN_REFERENCES ? [{ label: 'Huérfanos', value: orphan, tone: 'neutral' }] : []), ...(SHOW_UNMAPPED_INDICATOR ? [{ label: 'Sin mapear', value: unmapped, tone: 'neutral' }] : []), { label: 'No evaluables', value: notEvaluable, tone: 'danger' }]; const severities = severityDistribution(items, accessDeviations);
  const sourceDimensionsValue = get(scope, 'SourceDimensions', 'sourceDimensions'); const sourceDimensions = Array.isArray(sourceDimensionsValue) ? sourceDimensionsValue as AnyRecord[] : []; const technicalScopeValue = get(scope, 'TechnicalScopeApplications', 'technicalScopeApplications'); const technicalScopeApplications = Array.isArray(technicalScopeValue) ? technicalScopeValue : [];
  const platforms = detail.coverage?.platforms ?? [];
  const organizationUnits = detail.coverage?.organizationUnits ?? [];
  const runId = text(run, 'id'); const unavailableSources = number(run, 'UnavailableEvidenceSourceCount', 'unavailableEvidenceSourceCount'); const campaignName = text(run, 'CampaignName', 'campaignName', 'Name', 'name') || 'Campaña ejecutada'; const campaignId = text(run, 'CampaignId', 'campaignId'); const reportTarget = certificationReportNavigation({ runId, certificationId: campaignId, certificationName: campaignName }); const scopeName = text(campaign, 'ScopeName', 'scopeName') || text(scope, 'Summary', 'summary', 'scopeName', 'tribeName') || 'Alcance definido'; const scopeType = scopeLabel(text(campaign, 'ScopeType', 'scopeType') || text(scope, 'scopeType') || text(sourceDimensions[0], 'Type', 'type'));
  const evaluationFailed = runStatus === 'failed';
  const unassessed = noEvidence || evaluationFailed;
  const canVerify = Boolean(get(run, 'CanVerify', 'canVerify'));
  const verifiedAt = text(run, 'VerifiedAt', 'verifiedAt');
  const verificationComment = text(run, 'VerificationComment', 'verificationComment');
  const gaugeTheme = getTickGaugeTheme(compliance, evaluated);
  const constrainedTab = activeTab === 'hierarchy'
    || activeTab === 'nominal'
    || activeTab === 'evidence'
    || activeTab === 'findings'
    || activeTab === 'accounts'
    || activeTab === 'external-accesses';
  const toneColor: Record<string, string> = {
    success: 'bg-emerald-500',
    warning: 'bg-amber-400',
    danger: 'bg-orange-500',
    critical: 'bg-rose-500',
    neutral: 'bg-zinc-300',
  };
  return <section className={`certificationRunReport flex flex-col gap-6 p-4 lg:p-6 text-primary-color ${constrainedTab ? 'h-full min-h-0 overflow-hidden' : ''}`} aria-label={`Informe ejecutivo de ${campaignName}`}>
    <header className="flex flex-col gap-4 border-b border-soft pb-5 lg:flex-row lg:justify-between">
      <div className="min-w-0">
        <div className="flex flex-wrap items-center gap-3">
          <h2 className="text-xl font-semibold m-0">{campaignName}</h2>
          <Pill size="sm" variant={evaluationFailed ? 'rose' : noEvidence ? 'amber' : runStatus === 'verified' ? 'emerald' : 'slate'}>{statusLabel(run)}</Pill>
          {text(run, 'retryOfRunId') && <Pill size="sm" variant="slate">Reintento de ejecución</Pill>}
        </div>
        <p className="text-sm text-subtitle-color mt-2">{text(run, 'Message', 'message') || 'Evaluación de accesos y evidencia de las plataformas incluidas en el alcance.'}</p>
        <div className="flex flex-wrap gap-x-4 gap-y-1 text-xs text-secondary-color mt-2"><span>{scopeType === '-' ? 'Alcance' : scopeType}: {scopeName}</span><span>{dateTime(text(run, 'StartedAt', 'startedAt'), ianaTimeZone)}</span><span>Duración: {duration}</span></div>
      </div>
      <div className="flex flex-wrap items-start gap-2 max-w-full">
        {onClose && <Button variant="ghost" size="sm" onClick={onClose}>Cerrar</Button>}
        {canVerify && <Button variant="primary" size="sm" onClick={onVerify} disabled={verifying}>Verificar ejecución</Button>}
        {(unavailableSources > 0 || number(run, 'retryableDiscoverySourceCount') > 0) && <Button variant="outline" size="sm" onClick={onRetry} disabled={retrying}>Reintentar fuentes fallidas</Button>}
        {canReadReport && <Link className="certificationReportLink" to={reportTarget.to} state={reportTarget.state}>Ir a reporte</Link>}
        <Link
          className="certificationReportLink"
          {...accessDeviationsForRunNavigation(runId)}
        >
          Ir a desvíos
        </Link>
      </div>
    </header>
    {verifiedAt && <div className="rounded-xl border border-soft background-muted p-4 text-sm"><strong>Ejecución verificada el {dateTime(verifiedAt, ianaTimeZone)}</strong><p className="text-secondary-color mt-1">{verificationComment || 'Sin comentario informado.'}</p></div>}
    {inconsistencies.length > 0 && <div className="campaignPremiumEmpty" role="alert"><strong>Los totales guardados no coinciden con el detalle de esta ejecución</strong><span>{inconsistencies.join(' ')}</span></div>}
    <section aria-label="Métricas de la ejecución" className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-4 gap-4">
      <TickGaugeCard title="Cumplimiento" percentage={compliance} label={evaluated ? 'accesos conformes' : 'Sin accesos evaluables'} footerLabel="Sobre accesos evaluados" footerMeta={`${compliant.toLocaleString('es-AR')} de ${evaluated.toLocaleString('es-AR')} evaluados`} bgClassName={gaugeTheme.bgClassName} inactiveTickColor={gaugeTheme.inactiveTickColor} />
      <KpiStatCard title="Accesos evaluados" value={evaluated.toLocaleString('es-AR')} description={`${notEvaluable.toLocaleString('es-AR')} no evaluables`} className="border-soft background-muted" />
      <KpiStatCard title="Desvíos" value={findings.toLocaleString('es-AR')} description={evaluationFailed ? 'La evaluación falló; no hay una conclusión válida' : noEvidence ? 'No hubo evidencia para evaluar desvíos' : SHOW_FORBIDDEN_REFERENCES || SHOW_ORPHAN_REFERENCES ? `${forbidden + orphan} críticos por política` : 'Desvíos registrados en esta ejecución'} className="border-soft background-muted" />
      <KpiStatCard title="Severidad general" value={evaluationFailed ? 'Sin conclusión' : noEvidence ? 'Sin evidencia' : severityLabel(maximumSeverity)} description={unassessed ? 'No se evaluó la severidad' : 'Mayor severidad detectada'} className="border-soft background-muted" />
    </section>
    <Tabs<CampaignRunSummaryTab>
      value={activeTab}
      onValueChange={setActiveTab}
      ariaLabel="Detalle de la ejecución"
      className={constrainedTab ? 'w-full flex-1 min-h-0' : 'w-full'}
      contentClassName={activeTab === 'accounts' || activeTab === 'external-accesses'
        ? 'pt-4 overflow-y-auto overflow-x-hidden sataxis-custom-scrollbar'
        : constrainedTab ? 'pt-4 overflow-hidden' : 'pt-4'}
    >
      <Tab name="overview" label="Resumen">
        <div className="mx-auto grid w-full max-w-[1280px] grid-cols-1 items-start gap-8 xl:grid-cols-[minmax(0,820px)_minmax(280px,320px)] xl:justify-between xl:gap-12">
          <div className="min-w-0 space-y-4">
            <DistributionProgressCard
              className="w-full"
              title="Distribución de accesos"
              total={String(total.toLocaleString('es-AR'))}
              items={results.map(r => ({ label: r.label, value: r.value, percentage: total > 0 ? Math.round(r.value / total * 100) : 0, colorClassName: toneColor[r.tone] ?? 'bg-zinc-300' }))}
              layout="list"
            />
            <CampaignRunSeveritiesAccordion
              severities={severities}
              totalFindings={findings}
            />
            <div>
              <span className="text-xs font-medium text-secondary-color uppercase tracking-wide">Cobertura</span>
              <h3 className="text-sm font-normal text-primary-color m-0">Plataformas y unidades organizativas</h3>
            </div>
            <div className="space-y-8">
              <CertificationRunCoveragePanel title="Cobertura por plataforma" subtitle="Cobertura de Identidades y accesos evaluados en cada Plataforma." rows={platforms} displayMode="pagination" itemLabel={{ singular: 'plataforma', plural: 'plataformas' }} />
              <CertificationRunCoveragePanel title="Cobertura por unidad organizativa" subtitle="Población histórica según la unidad de la asignación formal principal. Incluye Identidades sin accesos aplicables." rows={organizationUnits} displayMode="pagination" itemLabel={{ singular: 'unidad', plural: 'unidades' }} />
            </div>
          </div>
          <aside className="min-w-0 xl:sticky xl:top-4">
            <CampaignRunContextAccordion
              run={run}
              campaign={campaign}
              scope={scope}
              items={items}
              personResults={personResults}
              platforms={platforms}
              technicalScopeApplications={technicalScopeApplications}
              ianaTimeZone={ianaTimeZone}
            />
          </aside>
        </div>
      </Tab>
      <Tab name="hierarchy" label="Jerarquía de certificación">
        <div className="flex h-full min-h-0 w-full flex-1 flex-col overflow-hidden">
          <CertificationHierarchyPanel
            runId={runId}
            ianaTimeZone={ianaTimeZone}
            evaluations={evaluations.length ? evaluations : items}
            personResults={personResults}
            technicalScopeApplications={technicalScopeApplications}
            evidenceSources={evidenceSources}
            loadingPolicy={HIERARCHY_LOADING_POLICY}
          />
        </div>
      </Tab>
      <Tab name="nominal" label="Resultado nominal">
        <div className="flex h-full min-h-0 w-full flex-1 flex-col overflow-hidden">
          <CampaignPersonResultsDataGrid runId={runId} ianaTimeZone={ianaTimeZone} />
        </div>
      </Tab>
      <Tab name="evidence" label="Evidencia"><div className="flex h-full min-h-0 flex-1 flex-col gap-4"><EvidenceSourcesPanel runId={runId} rows={evidenceSources} ianaTimeZone={ianaTimeZone} />
        <EvidencePackageSummary evidence={evidence} ianaTimeZone={ianaTimeZone} />
      </div></Tab>
      <Tab name="findings" label="Desvíos">
        <div className="flex h-full min-h-0 flex-1 flex-col">{accessDeviations.length ? <CertificationRunFindingsTable runId={runId} deviations={accessDeviations} evaluations={detail.evaluations ?? []} ianaTimeZone={ianaTimeZone} /> : <CriticalDeviationsEmptyState evaluationFailed={evaluationFailed} noEvidence={noEvidence} notEvaluable={notEvaluable} />}</div>
      </Tab>
      <Tab name="accounts" label="Descubrimiento por conector" hidden={!canManageDiscovery}>
        <div className="flex h-full min-h-0 min-w-0 flex-1 flex-col gap-4 pb-3">
          <AccountDiscoveryRunPanel key={`discovery:${runId}`} runId={runId} ianaTimeZone={ianaTimeZone} />
        </div>
      </Tab>
      <Tab name="external-accesses" label="Accesos externos">
        <div className="flex h-full min-h-0 min-w-0 flex-1 flex-col gap-4 pb-3">
          <UnclassifiedExternalAccessesPanel key={`unclassified:${runId}`} runId={runId} evidenceSources={evidenceSources} />
        </div>
      </Tab>
      <Tab name="timeline" label="Línea de tiempo y auditoría"><div className="flex flex-col gap-4"><CampaignRunTimeline events={campaignEvents} runId={runId} ianaTimeZone={ianaTimeZone} />
        <CampaignRunTechnicalAuditDetails detail={detail} ianaTimeZone={ianaTimeZone} />
      </div></Tab>
    </Tabs>
  </section>;
}

export type CampaignRunSupplementalTab = 'summary' | 'evidence' | 'findings' | 'accounts' | 'external-accesses';

interface CampaignRunSupplementalTabContentProps {
  tab: CampaignRunSupplementalTab;
  detail: RunDetail;
  ianaTimeZone: string;
  canManageDiscovery?: boolean;
  onRefresh?: () => void;
  onOpenIncidents?: () => void;
  tabPanel?: boolean;
}

/**
 * Contenido adicional aportado por el informe ejecutivo de campañas.
 * No incluye cabecera, acciones, KPI ni navegación: el shell propietario del
 * detalle decide dónde y cómo montar cada tab.
 */
export function CampaignRunSupplementalTabContent({
  tab,
  detail,
  ianaTimeZone,
  canManageDiscovery = false,
  onRefresh,
  onOpenIncidents,
  tabPanel = false,
}: CampaignRunSupplementalTabContentProps) {
  const [coverageView, setCoverageView] = useState<'platforms' | 'organization-units'>('platforms');
  const run = runFrom(detail);
  const campaign = detail.campaign ?? {};
  const scope = detail.campaignScope ?? {};
  const evaluations = (detail.evaluations ?? []).map(evaluation => ({ ...evaluation }));
  const items = detail.items ?? evaluations;
  const personResults = detail.personResults ?? [];
  const accessDeviations = (detail.accessDeviations ?? []).map(deviation => ({ ...deviation }));
  const evidence = detail.certificationEvidencePackage ?? {};
  const evidenceSources = detail.evidenceSources ?? [];
  const runId = text(run, 'id');

  if (tab === 'accounts') {
    return (
      <div className="flex h-full min-h-0 min-w-0 flex-1 flex-col gap-4">
        {canManageDiscovery && <AccountDiscoveryRunPanel key={`discovery:${runId}`} runId={runId} ianaTimeZone={ianaTimeZone} tabPanel={tabPanel} />}
      </div>
    );
  }

  if (tab === 'external-accesses') {
    return (
      <div className="flex h-full min-h-0 min-w-0 flex-1 flex-col gap-4">
        <UnclassifiedExternalAccessesPanel key={`unclassified:${runId}`} runId={runId} evidenceSources={evidenceSources} tabPanel={tabPanel} />
      </div>
    );
  }

  if (tab === 'evidence') {
    return (
      <div className="flex h-full min-h-0 flex-1 flex-col gap-4">
        <EvidenceSourcesPanel runId={runId} rows={evidenceSources} ianaTimeZone={ianaTimeZone} />
        <EvidencePackageSummary evidence={evidence} ianaTimeZone={ianaTimeZone} />
      </div>
    );
  }

  const metrics = detail.overview ? certificationOverviewAccessMetrics(detail.overview) : campaignRunMetrics(run, items, accessDeviations);
  const {
    notEvaluable,
    evaluated,
    findings,
    inconsistencies,
  } = metrics;
  const runStatusValue = text(run, 'Status', 'status');
  const runStatus = runStatusValue.replace(/[\s_-]/g, '').toLowerCase();
  const evaluationFailed = runStatus === 'failed';
  const noEvidence = runStatus === 'noevidence' || (evaluated === 0 && notEvaluable > 0);

  if (tab === 'findings') {
    return (
      <div className="flex h-full min-h-0 flex-1 flex-col">
        {accessDeviations.length ? (
          <CertificationRunFindingsTable runId={runId} deviations={accessDeviations} evaluations={evaluations} ianaTimeZone={ianaTimeZone} onRefresh={onRefresh} tabPanel={tabPanel} />
        ) : (
          <CriticalDeviationsEmptyState
            evaluationFailed={evaluationFailed}
            noEvidence={noEvidence}
            notEvaluable={notEvaluable}
            tabPanel={tabPanel}
          />
        )}
      </div>
    );
  }

  const severities = severityDistribution(items, accessDeviations);
  const technicalScopeValue = get(scope, 'TechnicalScopeApplications', 'technicalScopeApplications');
  const technicalScopeApplications = Array.isArray(technicalScopeValue) ? technicalScopeValue : [];
  const platforms = detail.coverage?.platforms ?? [];
  const organizationUnits = detail.coverage?.organizationUnits ?? [];
  return (
    <div className="mx-auto w-full max-w-[1280px] space-y-6">
      {inconsistencies.length > 0 && (
        <InlineCallout tone="warning" title="Los totales guardados no coinciden">
          {inconsistencies.join(' ')}
        </InlineCallout>
      )}
      <div className="grid w-full grid-cols-1 items-start gap-8 xl:grid-cols-[minmax(0,1fr)_320px] xl:gap-8">
        <div className="min-w-0">

          {detail.overview && <CertificationRunOutcomeSummary overview={detail.overview}
            incidentGroups={detail.overview.incidentGroups}
            incidentCount={detail.overview.incidentGroups.reduce((count, group) => count + group.incidentCount, 0)}
            evidenceSources={evidenceSources}
            onOpenIncidents={onOpenIncidents} />}
          <section
            className="mt-6 border-t border-soft pt-6"
            data-certification-tour="coverage"
          >
            <CertificationSummarySectionHeader
              title={coverageView === 'platforms' ? 'Cobertura por plataforma' : 'Cobertura por unidad organizativa'}
              subtitle={coverageView === 'platforms'
                ? 'Cobertura de Identidades y accesos evaluados en cada Plataforma.'
                : 'Población histórica según la unidad de la asignación formal principal. Incluye Identidades sin accesos aplicables.'}
              controls={<PillGroup
                variant="segmented"
                wrap
                className="justify-end"
                groups={{
                  id: 'certification-coverage-view',
                  value: coverageView,
                  onChange: value => {
                    if (value === 'platforms' || value === 'organization-units') setCoverageView(value);
                  },
                  options: [
                    { label: 'Plataformas', value: 'platforms', icon: <Server className="size-3.5" /> },
                    { label: 'Unidades organizativas', value: 'organization-units', icon: <Layers className="size-3.5" /> },
                  ],
                }}
              />}
            />
            <div>
              {coverageView === 'platforms'
                ? <CertificationRunCoveragePanel
                  title="Cobertura por plataforma"
                  subtitle="Cobertura de Identidades y accesos evaluados en cada Plataforma."
                  rows={platforms}
                  displayMode="pagination"
                  itemLabel={{ singular: 'plataforma', plural: 'plataformas' }}
                  hideHeader
                />
                : <CertificationRunCoveragePanel
                  title="Cobertura por unidad organizativa"
                  subtitle="Población histórica según la unidad de la asignación formal principal. Incluye Identidades sin accesos aplicables."
                  rows={organizationUnits}
                  displayMode="pagination"
                  itemLabel={{ singular: 'unidad', plural: 'unidades' }}
                  hideHeader
                />}
            </div>
          </section>
        </div>

        <aside className="min-w-0 border-soft xl:border-l xl:pl-8">
          <div className="pb-5">
            <CampaignRunScopeSelection summary={detail.scopeSelectionSummary} compact />
          </div>
          <div className="border-t border-soft py-5">
            <CampaignRunContextAccordion
              run={run}
              campaign={campaign}
              scope={scope}
              items={items}
              personResults={personResults}
              platforms={platforms}
              technicalScopeApplications={technicalScopeApplications}
              ianaTimeZone={ianaTimeZone}
              compact={Boolean(detail.overview)}
            />
            {detail.overview && <CertificationCurrentStatusMap personResults={personResults} />}
          </div>
          <div className="border-t border-soft pt-5">
            <CampaignRunSeveritiesAccordion severities={severities} totalFindings={findings} overview={detail.overview} />
          </div>
        </aside>
      </div>
    </div>
  );
}

interface CampaignRunTechnicalAuditDetailsProps {
  detail: RunDetail;
  ianaTimeZone: string;
}

export function CampaignRunTechnicalAuditDetails({
  detail,
  ianaTimeZone,
}: CampaignRunTechnicalAuditDetailsProps) {
  const run = runFrom(detail);
  const campaignEvents = detail.eventDetails?.length ? detail.eventDetails : detail.events ?? [];
  const runId = text(run, 'id');

  return (
    <details className="campaignPremiumTechnical">
      <summary>Detalle técnico y datos de auditoría</summary>
      <div className="campaignPremiumTechnicalGrid">
        <div><span>ID de ejecución</span><strong>{runId || '-'}</strong></div>
        <div><span>Versión de evaluación</span><strong>{text(run, 'EvaluationVersion', 'evaluationVersion') || '-'}</strong></div>
        <div><span>Inicio</span><strong>{dateTime(text(run, 'StartedAt', 'startedAt'), ianaTimeZone)}</strong></div>
        <div><span>Fin</span><strong>{dateTime(text(run, 'FinishedAt', 'finishedAt'), ianaTimeZone)}</strong></div>
      </div>
      <pre>{technicalJsonForDisplay({
        run,
        campaign: detail.campaign ?? {},
        campaignScope: detail.campaignScope ?? {},
        personResults: detail.personResults ?? [],
        evidenceSources: detail.evidenceSources ?? [],
        certificationEvidencePackage: detail.certificationEvidencePackage ?? {},
        events: campaignEvents,
      })}</pre>
    </details>
  );
}

export function CriticalDeviationsEmptyState({
  evaluationFailed,
  noEvidence,
  notEvaluable,
  tabPanel = false,
}: {
  evaluationFailed: boolean;
  noEvidence: boolean;
  notEvaluable: number;
  tabPanel?: boolean;
}) {
  const emptyMessage = evaluationFailed
    ? 'La evaluación no finalizó correctamente; no es posible determinar si existen desvíos.'
    : noEvidence
      ? notEvaluable > 0
        ? `${notEvaluable.toLocaleString('es-AR')} accesos no pudieron evaluarse porque faltó evidencia; no se clasificaron como desvíos.`
        : 'No hay evidencia suficiente para determinar si existen desvíos.'
      : 'No se detectaron desvíos pendientes en los accesos evaluados.';

  return (
    <CertificationTableMessage
      role={evaluationFailed ? 'alert' : undefined}
      className={tabPanel ? 'mx-4 mt-3 w-auto' : undefined}
    >
      {emptyMessage}
    </CertificationTableMessage>
  );
}

export function EvidencePackageSummary({ evidence, ianaTimeZone }: { evidence: Partial<CertificationEvidencePackageDto> | null; ianaTimeZone: string }) {
  const status = evidence?.status ?? '';
  const generatedAt = evidence?.generatedAt ?? '';
  const packageNumber = evidence?.packageNumber ?? '';
  const integrityHash = evidence?.integrityHash ?? '';
  const storageReference = evidence?.storageReference ?? '';

  return (
    <LabelAccordion
      defaultOpen={false}
      title="Paquete de evidencia"
      action={
        <Pill variant={status.toLowerCase() === 'sealed' ? 'emerald' : 'slate'}>
          {t(status || 'Pending')}
        </Pill>
      }
    >
      <div className="space-y-2">
        <p className="text-xs text-secondary-color m-0">
          Referencia conservada para verificar la integridad y trazabilidad de esta ejecución.
        </p>

        <AdaptiveGrid
          cols={{ base: 1, md: 2 }}
          breakpoints={{ md: 660 }}
          gap="gap-x-10 gap-y-0"
          className="items-start"
        >
          <div>
            <LinearPropertyRow
              label="Identificador"
              icon={<FileCheck className="w-3.5 h-3.5" />}
              tooltip="Número de paquete de evidencia generado."
            >
              <span>{packageNumber || 'Aún no generado'}</span>
            </LinearPropertyRow>

            <LinearPropertyRow
              label="Fecha de generación"
              icon={<Calendar className="w-3.5 h-3.5" />}
              tooltip="Momento en que se consolidó y generó el paquete."
            >
              <span>{generatedAt ? dateTime(generatedAt, ianaTimeZone) : 'Pendiente de generación'}</span>
            </LinearPropertyRow>
          </div>

          <div>
            <LinearPropertyRow
              label="Huella de integridad"
              icon={<ShieldCheck className="w-3.5 h-3.5" />}
              tooltip="Huella SHA-256 para verificar que el paquete no fue alterado."
            >
              <span className="break-all font-mono text-[11px]">{integrityHash || 'Disponible al sellar el paquete'}</span>
            </LinearPropertyRow>

            <LinearPropertyRow
              label="Ubicación"
              icon={<Database className="w-3.5 h-3.5" />}
              tooltip="Ruta o repositorio donde se almacena el paquete de evidencia."
            >
              <span>{storageReference || 'Repositorio de evidencia SATAxis'}</span>
            </LinearPropertyRow>
          </div>
        </AdaptiveGrid>
      </div>
    </LabelAccordion>
  );
}

export function evidenceSourceCounts(row: CertificationEvidenceSourceDto) {
  const targets = row.targetAccountCount;
  const values: string[] = [];
  if (targets !== null && Number.isFinite(targets)) {
    values.push(`${targets.toLocaleString('es-AR')} ${targets === 1 ? 'cuenta objetivo' : 'cuentas objetivo'}`);
    if (targets > 0 && !row.evidenceAvailable)
      values.push(`0 de ${targets.toLocaleString('es-AR')} cuentas con evidencia utilizable`);
  }
  if (row.identityCount > 0) values.push(`${row.identityCount.toLocaleString('es-AR')} ${row.identityCount === 1 ? 'identidad' : 'identidades'}`);
  if (row.assignmentCount > 0) values.push(`${row.assignmentCount.toLocaleString('es-AR')} ${row.assignmentCount === 1 ? 'asignación' : 'asignaciones'}`);
  if (row.accountCount > 0) values.push(`${row.accountCount.toLocaleString('es-AR')} ${row.accountCount === 1 ? 'cuenta' : row.assignmentCount > 0 && row.identityCount === 0 ? 'cuentas únicas' : 'cuentas'}`);
  if (row.technicalAccessCount > 0) values.push(`${row.technicalAccessCount.toLocaleString('es-AR')} ${row.technicalAccessCount === 1 ? 'acceso' : 'accesos'}`);
  if (values.length > 0) return values.join(' · ');
  return row.recordsRead > 0 || row.recordsNormalized > 0
    ? `${row.recordsRead.toLocaleString('es-AR')} leídos · ${row.recordsNormalized.toLocaleString('es-AR')} normalizados`
    : 'Sin registros capturados';
}

function evidenceSourceHasNoTargets(row: CertificationEvidenceSourceDto) {
  return row.status === 'Sin objetivos';
}

function evidenceSourceResultLabel(row: CertificationEvidenceSourceDto) {
  if (evidenceSourceHasNoTargets(row)) return 'Captura omitida';
  if (row.evidenceAvailable) {
    if (row.status === 'CompletedWithWarnings') return 'Evidencia disponible con advertencias';
    return row.inherited
      ? 'Evidencia heredada'
      : 'Evidencia disponible';
  }
  return 'Sin evidencia';
}

function evidenceSourceStatusGlowColor(row: CertificationEvidenceSourceDto): string {
  if (evidenceSourceHasNoTargets(row)) return 'slate';
  const status = (row.status || '').toLowerCase();
  if (status === 'failed' || status === 'fallida' || status === 'error') return 'rose';
  if (status === 'completedwithwarnings' || status === 'completadaconadvertencias' || status === 'completada con advertencias' || !row.evidenceAvailable) return 'amber';
  if (status === 'completed' || status === 'completada') return 'emerald';
  if (status === 'running' || status === 'en ejecución' || status === 'enejecucion') return 'blue';
  return 'slate';
}

function evidenceSourceStatusLabel(row: CertificationEvidenceSourceDto) {
  if (!row.status) return 'Sin estado';
  if (row.status === 'Sin objetivos') return row.status;
  return t(row.status);
}

function evidenceMetricCount(value: number, singular: string, plural: string, emptyLabel: string) {
  if (value <= 0) return emptyLabel;
  return `${value.toLocaleString('es-AR')} ${value === 1 ? singular : plural}`;
}

function EvidenceSourceDetailDrawer({
  source,
  ianaTimeZone,
  onClose,
}: {
  source: CertificationEvidenceSourceDto | null;
  ianaTimeZone: string;
  onClose: () => void;
}) {
  const [activeTab, setActiveTab] = useState<'summary' | 'traceability'>('summary');
  const [maximized, setMaximized] = useState(false);

  useEffect(() => {
    setActiveTab('summary');
    setMaximized(false);
  }, [source]);

  if (!source) return null;

  const connectorName = source.connectorName || source.connectorCode || 'Fuente de evidencia';
  const connectorCode = source.connectorCode;
  const connectorId = String(source.connectorId);
  const connectorRunId = source.connectorRunId == null ? '' : String(source.connectorRunId);
  const evidenceAvailable = source.evidenceAvailable;
  const inherited = source.inherited;
  const result = evidenceSourceResultLabel(source);
  const message = evidenceSourceMessage(source, evidenceAvailable);
  const connectorType = t(source.connectorType) || '—';
  const capturedAt = dateTime(source.capturedAt || '', ianaTimeZone);
  const { recordsRead, recordsNormalized, errorCount, warningCount, identityCount,
    accountCount, assignmentCount, technicalAccessCount, targetAccountCount } = source;

  return (
    <Drawer open onOpenChange={(open) => { if (!open) onClose(); }} swipeDirection="right">
      <DrawerContent
        style={{
          width: maximized ? 'calc(100vw - 1rem)' : '72rem',
          maxWidth: maximized ? 'calc(100vw - 1rem)' : '94vw',
        }}
        className="m-2 flex flex-col overflow-hidden rounded-2xl border border-soft bg-[#fffefe] p-0 shadow-2xl outline-none"
      >
        <SplitDetailHeader
          title={connectorCode || connectorName}
          isDrawer
          isMaximized={maximized}
          layoutMode={maximized ? 'split' : 'drawer'}
          onToggleExpand={() => setMaximized(value => !value)}
          onClose={onClose}
        />

        <div className="flex min-h-0 flex-1 flex-col bg-background">
          <DetailHeader>
            <DetailHeader.Top>
              <DetailHeader.Identity>
                <DetailHeader.Avatar
                  gradient="from-indigo-500 via-purple-500 to-pink-500"
                />
                <DetailHeader.Headings>
                  <DetailHeader.Title>{connectorName}</DetailHeader.Title>
                  <DetailHeader.Subtitle>
                    <span>{connectorCode || 'Sin código de conector'} · {connectorType}</span>
                  </DetailHeader.Subtitle>
                </DetailHeader.Headings>
              </DetailHeader.Identity>
            </DetailHeader.Top>

            <DetailHeader.Kpis>
              <KpiStrip
                gap="gap-2.5"
                items={[
                  {
                    id: 'evidence-status',
                    icon: <Activity />,
                    label: 'Estado',
                    value: evidenceSourceStatusLabel(source),
                    tooltipDescription: 'Estado real informado para la captura de esta fuente.',
                  },
                  {
                    id: 'evidence-result',
                    icon: <FileCheck />,
                    label: 'Resultado',
                    value: result,
                    tooltipDescription: message,
                  },
                  {
                    id: 'evidence-errors',
                    icon: <AlertCircle />,
                    label: 'Errores',
                    value: evidenceMetricCount(errorCount, 'error', 'errores', 'Sin errores'),
                    tooltipDescription: 'Errores registrados durante la captura de evidencia.',
                  },
                  {
                    id: 'evidence-warnings',
                    icon: <AlertCircle />,
                    label: 'Advertencias',
                    value: evidenceMetricCount(warningCount, 'advertencia', 'advertencias', 'Sin advertencias'),
                    tooltipDescription: 'Advertencias registradas durante la captura de evidencia.',
                  },
                ]}
              />
            </DetailHeader.Kpis>
          </DetailHeader>

          <div className="min-h-0 flex-1 overflow-y-auto px-0 pb-4 sataxis-custom-scrollbar">
            <DrawerTabs
              className="mx-0"
              value={activeTab}
              onValueChange={(value) => setActiveTab(value as typeof activeTab)}
            >
              <Tab name="summary" label="Resumen" icon={<Layers className="size-3.5" />}>
                <div>
                  <AdaptiveGrid
                    cols={{ base: 1, md: 2 }}
                    breakpoints={{ md: 660 }}
                    gap="gap-x-10 gap-y-6"
                    className="items-start"
                  >
                    <LabelAccordion title="Resultado de la captura" defaultOpen>
                      <LinearPropertyRow
                        label="Estado"
                        tooltip="Estado real informado por la captura de evidencia."
                        icon={<Activity className="size-3.5" />}
                      >
                        <Pill
                          size="xs"
                          variant="slate"
                          showIcon
                          glowColor={evidenceSourceStatusGlowColor(source)}
                        >
                          {evidenceSourceStatusLabel(source)}
                        </Pill>
                      </LinearPropertyRow>
                      <LinearPropertyRow
                        label="Resultado"
                        tooltip="Conclusión funcional de la captura para esta fuente."
                        icon={<FileCheck className="size-3.5" />}
                      >
                        <span className="font-medium">{result}</span>
                      </LinearPropertyRow>
                      <LinearPropertyRow
                        label="Detalle"
                        tooltip="Mensaje completo informado por la captura."
                        icon={<FileText className="size-3.5" />}
                        alignTop
                      >
                        <span className="whitespace-pre-wrap break-words leading-relaxed">{message}</span>
                      </LinearPropertyRow>
                      <LinearPropertyRow
                        label="Disponibilidad"
                        tooltip="Indica si la fuente dejó evidencia utilizable."
                        icon={<ShieldCheck className="size-3.5" />}
                      >
                        <span>{evidenceAvailable ? 'Evidencia disponible' : 'Sin evidencia disponible'}</span>
                      </LinearPropertyRow>
                      <LinearPropertyRow
                        label="Origen"
                        tooltip="Indica si la evidencia pertenece a esta ejecución o fue heredada."
                        icon={<Server className="size-3.5" />}
                      >
                        <span>{inherited ? 'Heredada de una captura anterior' : 'Capturada en esta ejecución'}</span>
                      </LinearPropertyRow>
                    </LabelAccordion>

                    <LabelAccordion title="Fuente y captura" defaultOpen>
                      <LinearPropertyRow
                        label="Tipo de fuente"
                        tooltip="Tecnología del conector que produjo la evidencia."
                        icon={<Database className="size-3.5" />}
                      >
                        <span>{connectorType}</span>
                      </LinearPropertyRow>
                      <LinearPropertyRow
                        label="Fecha de captura"
                        tooltip="Fecha y hora registrada para la captura."
                        icon={<Calendar className="size-3.5" />}
                      >
                        <span>{capturedAt}</span>
                      </LinearPropertyRow>
                      <LinearPropertyRow
                        label="Registros leídos"
                        tooltip="Cantidad de registros obtenidos desde la fuente."
                        icon={<Activity className="size-3.5" />}
                      >
                        <span>{evidenceMetricCount(recordsRead, 'registro', 'registros', 'Sin registros')}</span>
                      </LinearPropertyRow>
                      <LinearPropertyRow
                        label="Registros normalizados"
                        tooltip="Cantidad de registros incorporados al modelo normalizado."
                        icon={<FileCheck className="size-3.5" />}
                      >
                        <span>{evidenceMetricCount(recordsNormalized, 'registro', 'registros', 'Sin registros')}</span>
                      </LinearPropertyRow>
                      <LinearPropertyRow
                        label="Errores"
                        tooltip="Errores registrados durante la captura."
                        icon={<AlertCircle className="size-3.5" />}
                      >
                        <span>{evidenceMetricCount(errorCount, 'error', 'errores', 'Sin errores')}</span>
                      </LinearPropertyRow>
                      <LinearPropertyRow
                        label="Advertencias"
                        tooltip="Advertencias registradas durante la captura."
                        icon={<AlertCircle className="size-3.5" />}
                      >
                        <span>{evidenceMetricCount(warningCount, 'advertencia', 'advertencias', 'Sin advertencias')}</span>
                      </LinearPropertyRow>
                    </LabelAccordion>
                  </AdaptiveGrid>
                </div>
              </Tab>

              <Tab name="traceability" label="Trazabilidad" icon={<FileText className="size-3.5" />}>
                <div>
                  <AdaptiveGrid
                    cols={{ base: 1, md: 2 }}
                    breakpoints={{ md: 660 }}
                    gap="gap-x-10 gap-y-6"
                    className="items-start"
                  >
                    <LabelAccordion title="Identificadores" defaultOpen>
                      <LinearPropertyRow
                        label="ID del conector"
                        tooltip="Identificador interno del conector utilizado."
                        icon={<Server className="size-3.5" />}
                      >
                        <span className="break-all font-mono text-xs">{connectorId || '—'}</span>
                      </LinearPropertyRow>
                      <LinearPropertyRow
                        label="ID de ejecución del conector"
                        tooltip="Identificador de la ejecución técnica que produjo la captura."
                        icon={<Activity className="size-3.5" />}
                      >
                        <span className="break-all font-mono text-xs">{connectorRunId || '—'}</span>
                      </LinearPropertyRow>
                    </LabelAccordion>

                    <LabelAccordion title="Cobertura registrada" defaultOpen>
                      <LinearPropertyRow label="Cuentas objetivo" icon={<Users className="size-3.5" />}>
                        <span>{targetAccountCount === null || !Number.isFinite(targetAccountCount)
                          ? 'No informado'
                          : evidenceMetricCount(targetAccountCount, 'cuenta objetivo', 'cuentas objetivo', 'Sin cuentas objetivo')}</span>
                      </LinearPropertyRow>
                      <LinearPropertyRow label="Identidades" icon={<Users className="size-3.5" />}>
                        <span>{evidenceMetricCount(identityCount, 'identidad', 'identidades', 'Sin identidades')}</span>
                      </LinearPropertyRow>
                      <LinearPropertyRow label="Cuentas" icon={<Server className="size-3.5" />}>
                        <span>{evidenceMetricCount(accountCount, 'cuenta', 'cuentas', 'Sin cuentas')}</span>
                      </LinearPropertyRow>
                      <LinearPropertyRow label="Asignaciones" icon={<Layers className="size-3.5" />}>
                        <span>{evidenceMetricCount(assignmentCount, 'asignación', 'asignaciones', 'Sin asignaciones')}</span>
                      </LinearPropertyRow>
                      <LinearPropertyRow label="Accesos técnicos" icon={<ShieldCheck className="size-3.5" />}>
                        <span>{evidenceMetricCount(technicalAccessCount, 'acceso técnico', 'accesos técnicos', 'Sin accesos técnicos')}</span>
                      </LinearPropertyRow>
                    </LabelAccordion>
                  </AdaptiveGrid>
                </div>
              </Tab>
            </DrawerTabs>
          </div>
        </div>
      </DrawerContent>
    </Drawer>
  );
}

type EvidenceSourceTableRow = CertificationEvidenceSourceDto & { id: string };

const EVIDENCE_SOURCE_STATUS_GROUPS: readonly DataTableGroupDefinition[] = [
  {
    type: 'Completed',
    title: 'Completada',
    icon: <CheckCircle2 className="size-3.5 text-emerald-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.success,
  },
  {
    type: 'CompletedWithWarnings',
    title: 'Completada con advertencias',
    icon: <AlertTriangle className="size-3.5 text-amber-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
  },
  {
    type: 'Failed',
    title: 'Fallida',
    icon: <AlertCircle className="size-3.5 text-rose-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger,
  },
  {
    type: 'Sin objetivos',
    title: 'Sin objetivos',
    icon: <Clock className="size-3.5 text-slate-400" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
  {
    type: 'Running',
    title: 'En ejecución',
    icon: <Zap className="size-3.5 text-blue-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info,
  },
  {
    type: 'Queued',
    title: 'En cola',
    icon: <Clock className="size-3.5 text-slate-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
];

const EVIDENCE_SOURCE_FILTER_OPTIONS = [
  { value: 'Completed', label: 'Completadas' },
  { value: 'CompletedWithWarnings', label: 'Con advertencias' },
  { value: 'Failed', label: 'Fallidas' },
  { value: 'Sin objetivos', label: 'Sin objetivos' },
  { value: 'Running', label: 'En ejecución' },
  { value: 'Queued', label: 'En cola' },
  { value: 'Sin estado', label: 'Sin estado' },
] as const;
type EvidenceSourceStatusFilter = 'all' | typeof EVIDENCE_SOURCE_FILTER_OPTIONS[number]['value'];

function resolveEvidenceSourceGroupType(row: CertificationEvidenceSourceDto): Exclude<EvidenceSourceStatusFilter, 'all'> {
  if (evidenceSourceHasNoTargets(row)) return 'Sin objetivos';
  const s = row.status || '';
  if (s === 'Completed' || s === 'Completada') return 'Completed';
  if (s === 'CompletedWithWarnings' || s === 'Completada con advertencias') return 'CompletedWithWarnings';
  if (s === 'Failed' || s === 'Fallida') return 'Failed';
  if (s === 'Sin objetivos') return 'Sin objetivos';
  if (s === 'Running' || s === 'En ejecución') return 'Running';
  if (s === 'Queued' || s === 'En cola') return 'Queued';
  return 'Sin estado';
}

export function EvidenceSourcesPanel({ runId, rows, ianaTimeZone }: { runId: string; rows: CertificationEvidenceSourceDto[]; ianaTimeZone: string }) {
  const viewStateScope = `certification-run:${runId}:evidence`;
  const [sort, setSort] = useRememberedViewState<ColumnSort | null>(
    `${viewStateScope}:sort`,
    { field: 'source', direction: 'asc' },
  );
  const [page, setPage] = useRememberedViewState(`${viewStateScope}:page`, 1);
  const [pageSize, setPageSize] = useRememberedViewState(`${viewStateScope}:page-size`, 20);
  const [statusFilter, setStatusFilter] = useRememberedViewState<EvidenceSourceStatusFilter>(`${viewStateScope}:status`, 'all');
  const [search, setSearch] = useRememberedViewState(`${viewStateScope}:search`, '');
  const [selectedSource, setSelectedSource] = useState<EvidenceSourceTableRow | null>(null);

  const statusCounts = useMemo(() => {
    const counts: Record<string, number> = {
      all: rows.length,
      Completed: 0,
      CompletedWithWarnings: 0,
      Failed: 0,
      'Sin objetivos': 0,
    };
    for (const row of rows) {
      const type = resolveEvidenceSourceGroupType(row);
      counts[type] = (counts[type] ?? 0) + 1;
    }
    return counts;
  }, [rows]);

  const filterOptions = useMemo(() => [
    { label: <>Todos <span className="ml-1 opacity-60">{rows.length}</span></>, value: 'all' },
    ...EVIDENCE_SOURCE_FILTER_OPTIONS.map(option => ({
      value: option.value,
      label: <>{option.label} <span className="ml-1 opacity-60">{statusCounts[option.value] ?? 0}</span></>,
    })),
  ], [rows.length, statusCounts]);

  const filteredRows = useMemo(() => {
    const q = normalizeSearchText(search);
    return rows.filter((row) => {
      if (statusFilter !== 'all' && resolveEvidenceSourceGroupType(row) !== statusFilter) {
        return false;
      }
      if (!q) return true;
      const name = normalizeSearchText(row.connectorName);
      const code = normalizeSearchText(row.connectorCode);
      const type = normalizeSearchText(t(row.connectorType) || row.connectorType);
      const statusLbl = normalizeSearchText(evidenceSourceStatusLabel(row));
      const resultLbl = normalizeSearchText(evidenceSourceResultLabel(row));
      const msg = normalizeSearchText(evidenceSourceMessage(row, row.evidenceAvailable));
      const countsStr = normalizeSearchText(evidenceSourceCounts(row));
      return (
        name.includes(q) ||
        code.includes(q) ||
        type.includes(q) ||
        statusLbl.includes(q) ||
        resultLbl.includes(q) ||
        msg.includes(q) ||
        countsStr.includes(q)
      );
    });
  }, [rows, statusFilter, search]);

  useEffect(() => {
    if (filteredRows.length === 0) return;
    setPage(previous => Math.min(previous, Math.max(1, Math.ceil(filteredRows.length / pageSize))));
  }, [filteredRows.length, pageSize, setPage]);

  const entries = useMemo(() => {
    const list = filteredRows.map((row, index) => ({ row, index }));
    if (sort) {
      list.sort((a, b) => {
        const keysOf = (row: CertificationEvidenceSourceDto): Array<string | number> => sort.field === 'capturedAt' ? [Date.parse(row.capturedAt || '')]
          : sort.field === 'source' ? [row.connectorName || row.connectorCode, row.connectorCode]
            : sort.field === 'status' ? [evidenceSourceStatusLabel(row)]
              : sort.field === 'result' ? [evidenceSourceResultLabel(row), evidenceSourceMessage(row, row.evidenceAvailable)]
                : [t(row.connectorType)];
        const leftKeys = keysOf(a.row), rightKeys = keysOf(b.row);
        const missing = (value: number | string) => typeof value === 'number' ? !Number.isFinite(value) : !value.trim();
        const tie = String(a.row.connectorId).localeCompare(String(b.row.connectorId))
          || String(a.row.connectorRunId ?? '').localeCompare(String(b.row.connectorRunId ?? '')) || a.index - b.index;
        for (let index = 0; index < leftKeys.length; index++) {
          const left = leftKeys[index], right = rightKeys[index];
          if (missing(left) || missing(right)) {
            if (missing(left) && missing(right)) continue;
            return missing(left) ? 1 : -1;
          }
          const comparison = typeof left === 'number' && typeof right === 'number' ? left - right
            : String(left).localeCompare(String(right), 'es', { sensitivity: 'base', numeric: false });
          if (comparison) return sort.direction === 'desc' ? -comparison : comparison;
        }
        return tie;
      });
    }
    return list;
  }, [filteredRows, sort]);

  const visibleRows: EvidenceSourceTableRow[] = useMemo(() => {
    return entries
      .slice((page - 1) * pageSize, page * pageSize)
      .map(({ row, index }) => ({
        ...row,
        id: `${String(row.connectorId)}:${String(row.connectorRunId ?? 'source')}:${index}`,
      }));
  }, [entries, page, pageSize]);

  const changeSort = (field: string) => {
    setPage(1);
    setSort(previous => nextColumnSort(previous, field));
  };

  const ordering = (field: string, label: string) => ({
    field,
    headerName: label,
    sortable: false,
    renderHeader: () => <SortableColumnButton label={label} field={field} sort={sort} onSort={changeSort} />
  });

  const columns: DataTableColDef<EvidenceSourceTableRow>[] = [
    {
      ...ordering('source', 'Fuente'),
      minWidth: 150,
      flex: 1.1,
      renderCell: ({ row }) => (
        <CellTextStack
          primary={row.connectorName || row.connectorCode || 'Conector'}
          secondary={row.connectorCode}
        />
      ),
    },
    {
      ...ordering('connectorType', 'Tipo'),
      minWidth: 110,
      flex: 0.8,
      renderCell: ({ row }) => (
        <span className="text-primary-color text-sm font-normal">
          {t(row.connectorType)}
        </span>
      ),
    },
    {
      field: 'counts',
      headerName: 'Registros capturados',
      minWidth: 140,
      flex: 1.1,
      sortable: false,
      renderCell: ({ row }) => (
        <span className="text-primary-color whitespace-normal break-words text-sm font-normal leading-5">
          {evidenceSourceCounts(row)}
        </span>
      ),
    },
    {
      ...ordering('capturedAt', 'Fecha de captura'),
      minWidth: 125,
      flex: 0.8,
      renderCell: ({ row }) => (
        <span className="text-primary-color text-sm font-normal">
          {dateTime(row.capturedAt || '', ianaTimeZone)}
        </span>
      ),
    },
    {
      ...ordering('status', 'Estado'),
      minWidth: 120,
      flex: 0.8,
      renderCell: ({ row }) => (
        <Pill
          size="xs"
          variant="slate"
          showIcon
          glowColor={evidenceSourceStatusGlowColor(row)}
        >
          {evidenceSourceStatusLabel(row)}
        </Pill>
      ),
    },
    {
      ...ordering('result', 'Resultado'),
      minWidth: 160,
      flex: 1.4,
      renderCell: ({ row }) => (
        <CertificationResultCell
          title={evidenceSourceResultLabel(row)}
          detail={evidenceSourceMessage(row, row.evidenceAvailable)}
        />
      ),
    },
  ];

  const rowGrouping = useMemo<DataTableRowGrouping<EvidenceSourceTableRow>>(() => ({
    getRowType: resolveEvidenceSourceGroupType,
    groups: EVIDENCE_SOURCE_STATUS_GROUPS,
    collapsible: true,
    showCount: false,
  }), []);

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3">
      <FilterBar className="!flex-row !items-center justify-between gap-2">
        <PillGroup
          maxVisible={3}
          wrap={false}
          groups={{
            id: 'evidence-sources-status-filter',
            options: filterOptions,
            value: statusFilter,
            onChange: value => {
              if (value === 'all' || EVIDENCE_SOURCE_FILTER_OPTIONS.some(option => option.value === value)) {
                setStatusFilter(value as EvidenceSourceStatusFilter);
                setPage(1);
              }
            },
          }}
        />
        <div className="flex items-center gap-1.5">
          <SearchInput
            value={search}
            onSearchChange={value => {
              setSearch(value);
              setPage(1);
            }}
            placeholder="Buscar por fuente, conector o estado..."
          />
        </div>
      </FilterBar>
      <DataTable
        className="min-h-0 flex-1"
        emphasizedHeader
        size="full"
        rows={visibleRows}
        columns={columns}
        getRowId={row => row.id}
        selected={selectedSource}
        onRowClick={setSelectedSource}
        rowHeight="auto"
        slots={{ noRowsOverlay: CertificationTableNoRowsOverlay }}
        rowDividers
        virtualization="off"
        disableHorizontalScroll
        rowGrouping={rowGrouping}
      />
      <Pagination
        page={page}
        pageSize={pageSize}
        total={filteredRows.length}
        itemLabel="fuentes"
        onPageChange={(next, size) => {
          setPage(next);
          setPageSize(size);
        }}
      />
      <EvidenceSourceDetailDrawer source={selectedSource} ianaTimeZone={ianaTimeZone} onClose={() => setSelectedSource(null)} />
    </div>
  );
}

function evidenceSourceMessage(row: CertificationEvidenceSourceDto, isAvailable: boolean) {
  if (row.message.trim()) return row.message;
  if (row.status === 'Sin objetivos') return 'No había cuentas objetivo para este conector.';
  if (isAvailable) return 'Captura completada.';
  return 'No hay evidencia suficiente para evaluar los accesos. Revisá el detalle de la captura.';
}
