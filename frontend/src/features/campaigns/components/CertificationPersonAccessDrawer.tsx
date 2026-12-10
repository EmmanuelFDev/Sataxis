import { DrawerResizeHandle, useDrawerResize } from '@/components/ui/drawer';
import { cn } from '@/lib/utils';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { DetailHeader } from '@/shared/ui/DetailHeader';
import { KpiCountValue, KpiStrip, type KpiMetricItem } from '@/shared/ui/KpiStrip';
import {
  LabelAccordion,
  LinearPropertyRow,
} from '@/shared/ui/LabelAccordion/LabelAccordion';
import { SplitDetailHeader } from '@/shared/ui/SplitLayout/SplitDetailHeader';
import { Tab } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import {
  AlertCircle,
  Briefcase,
  Building2,
  CheckCircle2,
  FileText,
  Layers,
  Loader2,
  RefreshCw,
  ShieldCheck,
  UserRound,
  Workflow,
} from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { useCertificationPersonObservations } from '../hooks/useCertificationPersonObservations';
import { CertificationPersonIncidents } from './CertificationPersonIncidents';
import { CertificationPersonFindingsQuery } from './CertificationPersonFindingsQuery';
import { resolveDisplayTimeZone } from '@/services/displayTimeZone';
import { CertificationPersonUnclassifiedAccesses } from './CertificationPersonUnclassifiedAccesses';
import type { CertificationPersonResult } from '../domain/campaignTypes';
import type { CertificationPersonReadSummary } from '../domain/certificationPersonRead.types';
import {
  CERTIFICATION_PERSON_STATUS_LABELS,
  CERTIFICATION_PERSON_STATUS_DESCRIPTIONS,
} from '../domain/certificationPersonResultsPresentation';
import { CertificationAccessReviewPanel } from './CertificationAccessReviewPanel';
import { UnsavedChangesNavigationContext } from '@/shared/hooks/UnsavedChangesNavigationContext';
import { useUnsavedChangesScope } from '@/shared/hooks/useUnsavedChangesScope';

export type CertificationPersonAccessDrawerTab = 'resumen' | 'accesses' | 'findings' | 'incidents' | 'unclassified';

export interface CertificationPersonAccessDrawerProps {
  ianaTimeZone?: string;
  person: CertificationPersonResult | null;
  detail: CertificationPersonReadSummary | null;
  loading: boolean;
  error: string;
  onRetry: () => void;
  onClose: () => void;
  onBeforeCloseChange: (guard: (() => Promise<boolean>) | null) => void;
  initialTab?: CertificationPersonAccessDrawerTab;
}

export function CertificationPersonAccessDrawer({
  ianaTimeZone = resolveDisplayTimeZone(),
  person,
  detail,
  loading,
  error,
  onRetry,
  onClose,
  onBeforeCloseChange,
  initialTab = 'resumen',
}: CertificationPersonAccessDrawerProps) {
  const [activeTab, setActiveTab] = useState<CertificationPersonAccessDrawerTab>(initialTab);
  const draftScope = useUnsavedChangesScope();
  const hasPerson = Boolean(person);
  useEffect(() => {
    onBeforeCloseChange?.(hasPerson ? draftScope.confirmDeparture : null);
    return () => onBeforeCloseChange?.(null);
  }, [hasPerson, draftScope.confirmDeparture, onBeforeCloseChange]);
  async function changeTab(next: typeof activeTab) {
    if (!findingDetailOpen && next !== activeTab && await draftScope.confirmDeparture()) setActiveTab(next);
  }
  const [findingDetailOpen, setFindingDetailOpen] = useState(false);
  const [selectedIncidentId, setSelectedIncidentId] = useState<string | null>(null);
  const [isMaximized, setIsMaximized] = useState(false);
  const drawerContainerRef = useRef<HTMLDivElement>(null);
  const personId = person?.person.personPublicId;
  const observations = useCertificationPersonObservations(
    String(detail?.runId ?? ''),
    String(personId ?? ''),
  );

  const defaultDrawerWidth = typeof window !== 'undefined'
    ? Math.min(Math.max(880, Math.round(window.innerWidth * 0.62)), window.innerWidth - 48)
    : 880;

  const {
    size: drawerWidthState,
    isDragging: isDrawerDragging,
    handlePointerDown: handleDrawerResizeStart,
    resetSize: resetDrawerSize,
  } = useDrawerResize({
    direction: 'right',
    storageKey: 'sataxis_certification_person_access_drawer_width_v3',
    initialSize: defaultDrawerWidth,
    minWidth: 540,
    targetRef: drawerContainerRef,
    enabled: Boolean(person),
  });

  useEffect(() => {
    setActiveTab(initialTab);
    setSelectedIncidentId(null);
    setFindingDetailOpen(false);
  }, [personId, detail?.runId, initialTab]);

  useEffect(() => {
    if (!person) return;
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !findingDetailOpen) {
        onClose();
      }
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [person, onClose, findingDetailOpen]);

  const snapshot = detail?.personResult.person ?? person?.person;

  if (!person) return null;

  const kpis: KpiMetricItem[] = detail
    ? [
      {
        id: 'status',
        label: 'ESTADO',
        icon:
          detail.personResult.metrics.status === 'CertifiedWithoutFindings' || detail.personResult.metrics.status === 'NoApplicableAccess' ? (
            <CheckCircle2 className="size-3 text-emerald-500" />
          ) : (
            <AlertCircle className={cn(
              'size-3',
              detail.personResult.metrics.status === 'CoverageIncomplete'
                ? 'text-zinc-400'
                : detail.personResult.metrics.status === 'WithFindings'
                  ? 'text-amber-500'
                  : 'text-secondary-color',
            )} />
          ),
        value: (
          <span className="text-xs font-normal text-secondary-color">
            {CERTIFICATION_PERSON_STATUS_LABELS[detail.personResult.metrics.status]}
          </span>
        ),
        tooltipTitle: 'Resultado consolidado',
        tooltipDescription: CERTIFICATION_PERSON_STATUS_DESCRIPTIONS[detail.personResult.metrics.status],
      },
      {
        id: 'evaluated',
        label: 'EVALUADOS',
        icon: <CheckCircle2 className="size-3" />,
        value: <KpiCountValue count={detail.personResult.metrics.evaluatedCount} copy={{ zero: 'accesos evaluados', singular: 'acceso evaluado', plural: 'accesos evaluados' }} />,
        tooltipTitle: 'Accesos evaluados',
      },
      {
        id: 'compliant',
        label: 'CONFORMES',
        icon: <ShieldCheck className="size-3" />,
        value: <KpiCountValue count={detail.personResult.metrics.compliantCount} copy={{ zero: 'accesos conformes', singular: 'acceso conforme', plural: 'accesos conformes' }} />,
        tooltipTitle: 'Accesos conformes',
      },
      {
        id: 'findings',
        label: 'DESVÍOS',
        icon: <AlertCircle className="size-3" />,
        value: <KpiCountValue
          count={detail.personResult.metrics.totalDeviationCount ?? detail.personResult.metrics.findingCount + (detail.personResult.metrics.accountFindingCount ?? 0)}
          copy={{ zero: 'desvíos', singular: 'desvío', plural: 'desvíos' }}
        />,
        tooltipTitle: 'Desvíos encontrados',
      },
    ]
    : [];

  return (
    <UnsavedChangesNavigationContext.Provider value={draftScope.navigation}>
      {/* Backdrop idéntico a SplitLayout */}
      <div
        className={cn(
          'fixed inset-0 bg-black/20 z-40 transition-opacity sataxis-backdrop-animate-in',
          findingDetailOpen && 'hidden',
        )}
        onClick={() => { if (!findingDetailOpen) onClose(); }}
      />

      {/* Contenedor exterior flotante y redimensionable con el mismo diseño que SplitLayout */}
      <div
        ref={drawerContainerRef}
        data-slot="splitlayout-detail"
        role="dialog"
        aria-modal="true"
        className={cn(
          "fixed top-2 right-2 bottom-2 z-50 flex flex-col overflow-hidden bg-[#fffefe] dark:bg-zinc-900 border border-soft rounded-2xl shadow-2xl sataxis-drawer-animate-in",
          isMaximized && "!top-2 !right-2 !bottom-2 !left-2 !w-auto !max-w-none",
          isDrawerDragging && "isResizing",
          findingDetailOpen && 'hidden',
        )}
        style={
          isMaximized
            ? undefined
            : {
              width: drawerWidthState !== null ? `${drawerWidthState}px` : `${defaultDrawerWidth}px`,
              minWidth: '540px',
              maxWidth: '96vw',
              ...(isDrawerDragging ? { transition: 'none !important' } : {}),
            }
        }
      >
        <DrawerResizeHandle
          direction="right"
          isDragging={isDrawerDragging}
          onPointerDown={handleDrawerResizeStart}
          onDoubleClick={resetDrawerSize}
        />

        <div className="flex flex-col min-h-0 flex-1 w-full overflow-hidden">
          {/* Breadcrumb superior con acciones idéntico a SplitDetailHeader */}
          <SplitDetailHeader
            title={snapshot?.employeeNumber || 'Detalle nominal'}
            isMaximized={isMaximized}
            layoutMode="drawer"
            onToggleExpand={() => setIsMaximized((prev) => !prev)}
            onClose={() => { if (!findingDetailOpen) onClose(); }}
            borderBottom
          />

          {/* Header con identidad (avatar gradiente, nombre, subtítulo) y franja de KPIs */}
          <DetailHeader>
            <DetailHeader.Top>
              <DetailHeader.Identity>
                <DetailHeader.Avatar
                  gradient="from-indigo-500 via-purple-500 to-pink-500"
                />
                <DetailHeader.Headings>
                  <DetailHeader.Title>
                    <span>{snapshot?.personName || 'Identidad'}</span>
                  </DetailHeader.Title>
                  <DetailHeader.Subtitle>
                    <span>{snapshot?.employeeNumber || 'Sin legajo informado'}</span>
                  </DetailHeader.Subtitle>
                </DetailHeader.Headings>
              </DetailHeader.Identity>
            </DetailHeader.Top>

            {detail && kpis.length > 0 && (
              <DetailHeader.Kpis>
                <KpiStrip
                  gap="gap-2.5 sm:gap-3"
                  items={kpis}
                />
              </DetailHeader.Kpis>
            )}
          </DetailHeader>

          {/* Contenido principal con Tabs y scroll controlado */}
          <div className="flex-1 min-h-0 flex flex-col overflow-hidden">
            {loading && !detail && (
              <div className="flex flex-1 flex-col items-center justify-center gap-2 py-16 text-secondary-color">
                <Loader2 className="size-6 animate-spin text-primary-color" />
                <span className="text-xs">Cargando accesos de la Identidad...</span>
              </div>
            )}

            {error && !loading && (
              <div className="m-5 flex flex-col gap-2 rounded-xl border border-rose-200 bg-rose-50/60 p-4 text-xs text-rose-900 dark:bg-rose-950/30 dark:text-rose-200">
                <strong className="font-semibold">No se pudo cargar el detalle</strong>
                <span>{error}</span>
                <button
                  type="button"
                  className="mt-1 inline-flex self-start items-center gap-1.5 rounded border border-rose-300 px-3 py-1 font-medium hover:bg-rose-100 dark:hover:bg-rose-900 transition-colors"
                  onClick={onRetry}
                >
                  <RefreshCw className="size-3.5" /> Reintentar
                </button>
              </div>
            )}

            {detail && snapshot && (
              <DrawerTabs<typeof activeTab>
                alwaysShowHeader
                resetOnOpen={false}
                ariaLabel="Detalle del resultado nominal"
                className="mx-[0px] w-full flex-1 min-h-0"
                contentClassName="flex-1 min-h-0 flex flex-col overflow-hidden"
                value={activeTab}
                onValueChange={next => { void changeTab(next); }}
              >
                <Tab
                  name="resumen"
                  label="Resumen"
                  icon={<Layers className="w-3.5 h-3.5" />}
                >
                  <div className="flex flex-col gap-6 overflow-y-auto sataxis-custom-scrollbar flex-1">
                    <AdaptiveGrid
                      cols={{ base: 1, md: 2 }}
                      breakpoints={{ md: 660 }}
                      gap="gap-x-10 gap-y-6"
                      className="items-start"
                    >
                      {/* Columna Izquierda: Configuración y Alcance */}
                      <LabelAccordion
                        title="Configuración y alcance"
                        defaultOpen
                      >
                        <LinearPropertyRow
                          label="Estructura formal"
                          alignTop
                          icon={<Building2 className="w-3.5 h-3.5" />}
                        >
                          <div className="flex flex-col gap-1 min-w-0 w-full">
                            {snapshot.formalAssignments.length > 0 ? (
                              snapshot.formalAssignments.map((item, idx) => (
                                <span key={idx} className="break-words whitespace-normal text-xs leading-relaxed">
                                  {item.isPrimary ? 'Principal · ' : ''}
                                  {item.organizationPath.map((segment) => segment.name).join(' > ')} · {item.positionName}
                                </span>
                              ))
                            ) : (
                              <span>Sin asignación formal</span>
                            )}
                          </div>
                        </LinearPropertyRow>

                        <LinearPropertyRow
                          label="Roles Laborales"
                          alignTop
                          icon={<Briefcase className="w-3.5 h-3.5" />}
                        >
                          <div className="flex flex-col gap-1 min-w-0 w-full">
                            {snapshot.laborRoles.length > 0 ? (
                              snapshot.laborRoles.map((role, idx) => (
                                <span key={idx} className="break-words whitespace-normal text-xs leading-relaxed">
                                  {role.name}
                                </span>
                              ))
                            ) : (
                              <span>Sin roles laborales</span>
                            )}
                          </div>
                        </LinearPropertyRow>

                        {snapshot.agileRoles.length > 0 && (
                          <LinearPropertyRow
                            label="Roles Agile"
                            alignTop
                            icon={<Workflow className="w-3.5 h-3.5" />}
                          >
                            <div className="flex flex-col gap-1 min-w-0 w-full">
                              {snapshot.agileRoles.map((role, idx) => (
                                <span key={idx} className="break-words whitespace-normal text-xs leading-relaxed">
                                  {role.structureName} · {role.agileRoleName}
                                </span>
                              ))}
                            </div>
                          </LinearPropertyRow>
                        )}
                      </LabelAccordion>

                      {/* Columna Derecha: Identidad y Tiempos */}
                      <LabelAccordion
                        title="Propiedades"
                        defaultOpen
                      >
                        <LinearPropertyRow
                          label="Identidad"
                          alignTop
                          icon={<UserRound className="w-3.5 h-3.5" />}
                        >
                          <span className="break-words whitespace-normal text-xs leading-relaxed">{snapshot.personName || 'Identidad'}</span>
                        </LinearPropertyRow>

                        <LinearPropertyRow
                          label="Legajo"
                          alignTop
                          icon={<FileText className="w-3.5 h-3.5" />}
                        >
                          <span className="break-words whitespace-normal text-xs leading-relaxed">{snapshot.employeeNumber || 'Sin legajo informado'}</span>
                        </LinearPropertyRow>

                        <LinearPropertyRow
                          label="Accesos evaluados"
                          alignTop
                          icon={<CheckCircle2 className="w-3.5 h-3.5" />}
                        >
                          <span className="break-words whitespace-normal text-xs leading-relaxed">{detail.personResult.metrics.evaluatedCount} evaluados</span>
                        </LinearPropertyRow>

                        <LinearPropertyRow
                          label="Accesos conformes"
                          alignTop
                          icon={<ShieldCheck className="w-3.5 h-3.5" />}
                        >
                          <span className="break-words whitespace-normal text-xs leading-relaxed">{detail.personResult.metrics.compliantCount} conformes</span>
                        </LinearPropertyRow>

                        <LinearPropertyRow
                          label="Desvíos"
                          alignTop
                          icon={<AlertCircle className="w-3.5 h-3.5" />}
                        >
                          <span className="break-words whitespace-normal text-xs leading-relaxed">{detail.personResult.metrics.totalDeviationCount ?? detail.personResult.metrics.findingCount + (detail.personResult.metrics.accountFindingCount ?? 0)} desvíos</span>
                        </LinearPropertyRow>
                      </LabelAccordion>
                    </AdaptiveGrid>
                  </div>
                </Tab>

                <Tab
                  name="accesses"
                  label={`Accesos (${detail.accessCount})`}
                  icon={<FileText className="w-3.5 h-3.5" />}
                  contentLayout="edge-to-edge"
                >
                  <div className="flex-1 min-h-0 flex flex-col h-full overflow-hidden">
                    <CertificationAccessReviewPanel
                      scopeKey={`${detail.runId}:${personId}`}
                      runId={detail.runId}
                      personId={detail.personResult.person.personPublicId}
                      maxEvidenceAttachmentBytes={detail.maxEvidenceAttachmentBytes}
                      ianaTimeZone={ianaTimeZone}
                      onOpenIncident={incidentId => {
                        setSelectedIncidentId(incidentId);
                        setActiveTab('incidents');
                      }}
                      emptyTitle="Sin accesos aplicables"
                      emptyDescription={detail.personResult.metrics.evidenceComplete
                        ? 'La evidencia disponible confirmó que no existen accesos para evaluar.'
                        : 'No existe evidencia suficiente para confirmar la ausencia de accesos.'}
                    />
                  </div>
                </Tab>
                <Tab name="findings" label={`Desvíos (${detail.deviationCount})`} icon={<AlertCircle className="size-3.5" />} contentLayout="edge-to-edge">
                  <div className="flex min-h-0 flex-1 flex-col">
                    <CertificationPersonFindingsQuery
                      key={`${detail.runId}:${personId}`}
                      runId={detail.runId}
                      personId={detail.personResult.person.personPublicId}
                      ianaTimeZone={ianaTimeZone}
                      onRefresh={() => { if (!findingDetailOpen) onRetry(); }}
                      onDetailOpenChange={setFindingDetailOpen}
                    />
                  </div>
                </Tab>
                <Tab
                  name="incidents"
                  label={`Incidencias (${detail.incidentCount})`}
                  icon={<AlertCircle className="size-3.5" />}
                  contentLayout="edge-to-edge"
                >
                  <CertificationPersonIncidents
                    runId={detail.runId}
                    personId={detail.personResult.person.personPublicId}
                    selectedIncidentId={selectedIncidentId}
                    tabPanel
                  />
                </Tab>
                <Tab
                  name="unclassified"
                  label={`No catalogados (${observations.data?.totalCount ?? '…'})`}
                  icon={<FileText className="size-3.5" />}
                  contentLayout="edge-to-edge"
                >
                  <CertificationPersonUnclassifiedAccesses {...observations} tabPanel />
                </Tab>
              </DrawerTabs>
            )}
          </div>
        </div>
      </div>
    </UnsavedChangesNavigationContext.Provider>
  );
}
