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
  AppWindow,
  CheckCircle2,
  FileText,
  HelpCircle,
  Layers,
  Loader2,
  RefreshCw,
  Server,
  UserRound,
} from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import type {
  HierarchyNode,
} from '../domain/certificationHierarchy.types';
import type { CertificationPersonReadSummary } from '../domain/certificationPersonRead.types';
import { CertificationPersonIncidents } from './CertificationPersonIncidents';
import { CertificationPersonFindingsQuery } from './CertificationPersonFindingsQuery';
import { CertificationPersonUnclassifiedAccesses } from './CertificationPersonUnclassifiedAccesses';
import { useCertificationPersonObservations } from '../hooks/useCertificationPersonObservations';
import { CERTIFICATION_PERSON_STATUS_DESCRIPTIONS } from '../domain/certificationPersonResultsPresentation';
import { CertificationAccessReviewPanel } from './CertificationAccessReviewPanel';
import { UnsavedChangesNavigationContext } from '@/shared/hooks/UnsavedChangesNavigationContext';
import { useUnsavedChangesScope } from '@/shared/hooks/useUnsavedChangesScope';

export interface CertificationHierarchyPersonDrawerProps {
  node: HierarchyNode | null;
  ianaTimeZone: string;
  detail: CertificationPersonReadSummary | null;
  loading: boolean;
  error: string;
  onRetry: () => void;
  onClose: () => void;
  onBeforeCloseChange: (guard: (() => Promise<boolean>) | null) => void;
}

function personStatusLabel(status: CertificationPersonReadSummary['personResult']['metrics']['status']) {
  if (status === 'WithFindings') return 'Con desvíos';
  if (status === 'CoverageIncomplete') return 'Cobertura incompleta';
  if (status === 'NoApplicableAccess') return 'Conforme (sin accesos aplicables)';
  return 'Certificada sin desvíos';
}

export function CertificationHierarchyPersonDrawer({
  node,
  ianaTimeZone,
  detail,
  loading,
  error,
  onRetry,
  onClose,
  onBeforeCloseChange,
}: CertificationHierarchyPersonDrawerProps) {
  const [activeTab, setActiveTab] = useState<'resumen' | 'accesses' | 'findings' | 'incidents' | 'unclassified'>('resumen');
  const draftScope = useUnsavedChangesScope();
  const hasPerson = Boolean(node);
  useEffect(() => {
    onBeforeCloseChange?.(hasPerson ? draftScope.confirmDeparture : null);
    return () => onBeforeCloseChange?.(null);
  }, [hasPerson, draftScope.confirmDeparture, onBeforeCloseChange]);
  async function changeTab(next: typeof activeTab) {
    if (!findingDetailOpen && next !== activeTab && await draftScope.confirmDeparture()) setActiveTab(next);
  }
  const [findingDetailOpen, setFindingDetailOpen] = useState(false);
  const [selectedIncidentId, setSelectedIncidentId] = useState<string | null>(null);
  const observations = useCertificationPersonObservations(
    String(detail?.runId ?? ''), String(detail?.personResult.person.personPublicId ?? ''), detail?.nodeKey ?? '');
  const [isMaximized, setIsMaximized] = useState(false);
  const drawerContainerRef = useRef<HTMLDivElement>(null);

  const defaultDrawerWidth = typeof window !== 'undefined' ? Math.max(768, Math.round(window.innerWidth * 0.5)) : 768;

  const {
    size: drawerWidthState,
    isDragging: isDrawerDragging,
    handlePointerDown: handleDrawerResizeStart,
    resetSize: resetDrawerSize,
  } = useDrawerResize({
    direction: 'right',
    storageKey: 'sataxis_hierarchy_person_drawer_width',
    initialSize: defaultDrawerWidth,
    minWidth: 540,
    targetRef: drawerContainerRef,
    enabled: Boolean(node),
  });

  useEffect(() => {
    setActiveTab('resumen');
    setSelectedIncidentId(null);
    setFindingDetailOpen(false);
  }, [node?.key, detail?.runId, detail?.nodeKey, detail?.personResult.person.personPublicId]);

  useEffect(() => {
    if (!node) return;
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !findingDetailOpen) {
        onClose();
      }
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [node, onClose, findingDetailOpen]);

  if (!node) return null;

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
            {personStatusLabel(detail.personResult.metrics.status)}
          </span>
        ),
        tooltipTitle: 'Estado de la Identidad',
        tooltipDescription: CERTIFICATION_PERSON_STATUS_DESCRIPTIONS[detail.personResult.metrics.status],
      },
      {
        id: 'evaluated',
        label: 'ACCESOS',
        icon: <CheckCircle2 className="size-3" />,
        value: <KpiCountValue count={detail.personResult.metrics.evaluatedCount} copy={{ zero: 'accesos evaluados', singular: 'acceso evaluado', plural: 'accesos evaluados' }} />,
        tooltipTitle: 'Accesos evaluados',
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
      {
        id: 'notEvaluable',
        label: 'NO EVALUABLES',
        icon: <HelpCircle className="size-3" />,
        value: <KpiCountValue count={detail.personResult.metrics.notEvaluableCount} copy={{ zero: 'accesos no evaluables', singular: 'acceso no evaluable', plural: 'accesos no evaluables' }} />,
        tooltipTitle: 'Accesos sin evidencia concluyente',
      },
      {
        id: 'platform',
        label: 'PLATAFORMA',
        icon: <Server className="size-3" />,
        value: (
          <span className="text-xs font-normal text-secondary-color truncate max-w-[150px] leading-tight">
            {detail.technicalPlatformName || '-'}
          </span>
        ),
        tooltipTitle: 'Plataforma técnica',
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
            title={detail?.personResult.person.employeeNumber || node.person?.employeeNumber || node.name}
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
                    <span>{detail?.personResult.person.personName || node.name}</span>
                  </DetailHeader.Title>
                  <DetailHeader.Subtitle>
                    <span>{detail?.personResult.person.employeeNumber || node.person?.employeeNumber || 'Sin legajo informado'}</span>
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
              <div className="flex flex-col items-center justify-center py-16 gap-2 text-secondary-color flex-1">
                <Loader2 className="w-6 h-6 animate-spin text-primary-color" />
                <span className="text-xs">Cargando accesos de la Identidad...</span>
              </div>
            )}

            {error && !loading && (
              <div className="m-5 p-4 rounded-xl border border-rose-200 bg-rose-50/60 dark:bg-rose-950/30 flex flex-col gap-2 text-xs text-rose-900 dark:text-rose-200">
                <strong className="font-semibold">No se pudo cargar el detalle</strong>
                <span>{error}</span>
                <button
                  type="button"
                  className="self-start mt-1 px-3 py-1 text-xs rounded border border-rose-300 hover:bg-rose-100 dark:hover:bg-rose-900 font-medium transition-colors flex items-center gap-1.5"
                  onClick={onRetry}
                >
                  <RefreshCw className="w-3.5 h-3.5" />
                  Reintentar
                </button>
              </div>
            )}

            {detail && (
              <DrawerTabs<typeof activeTab>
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
                          label="Plataforma"
                          alignTop
                          icon={<Server className="w-3.5 h-3.5" />}
                        >
                          <span className="break-words whitespace-normal text-xs leading-relaxed">{detail.technicalPlatformName || '-'}</span>
                        </LinearPropertyRow>

                        <LinearPropertyRow
                          label="Aplicación"
                          alignTop
                          icon={<AppWindow className="w-3.5 h-3.5" />}
                        >
                          <span className="break-words whitespace-normal text-xs leading-relaxed">{detail.applicationName || '-'}</span>
                        </LinearPropertyRow>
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
                          <span className="break-words whitespace-normal text-xs leading-relaxed">{detail.personResult.person.personName || node.name}</span>
                        </LinearPropertyRow>

                        <LinearPropertyRow
                          label="Legajo"
                          alignTop
                          icon={<FileText className="w-3.5 h-3.5" />}
                        >
                          <span className="break-words whitespace-normal text-xs leading-relaxed">{detail.personResult.person.employeeNumber || node.person?.employeeNumber || 'Sin legajo informado'}</span>
                        </LinearPropertyRow>

                        <LinearPropertyRow
                          label="Accesos evaluados"
                          alignTop
                          icon={<CheckCircle2 className="w-3.5 h-3.5" />}
                        >
                          <span className="break-words whitespace-normal text-xs leading-relaxed">{detail.personResult.metrics.evaluatedCount} evaluados</span>
                        </LinearPropertyRow>

                        <LinearPropertyRow
                          label="Desvíos"
                          alignTop
                          icon={<AlertCircle className="w-3.5 h-3.5" />}
                        >
                          <span className="break-words whitespace-normal text-xs leading-relaxed">{detail.personResult.metrics.totalDeviationCount ?? detail.personResult.metrics.findingCount + (detail.personResult.metrics.accountFindingCount ?? 0)} desvíos</span>
                        </LinearPropertyRow>

                        <LinearPropertyRow
                          label="No evaluables"
                          alignTop
                          icon={<HelpCircle className="w-3.5 h-3.5" />}
                        >
                          <span className="break-words whitespace-normal text-xs leading-relaxed">{detail.personResult.metrics.notEvaluableCount} no evaluables</span>
                        </LinearPropertyRow>

                        <LinearPropertyRow
                          label="No aplicables"
                          alignTop
                          icon={<HelpCircle className="w-3.5 h-3.5" />}
                        >
                          <span className="break-words whitespace-normal text-xs leading-relaxed">{detail.personResult.metrics.notApplicableCount ?? 0} no aplicables</span>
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
                      scopeKey={`${detail.runId}:${detail.nodeKey}:${detail.personResult.person.personPublicId}`}
                      runId={detail.runId}
                      personId={detail.personResult.person.personPublicId}
                      nodeKey={detail.nodeKey}
                      maxEvidenceAttachmentBytes={detail.maxEvidenceAttachmentBytes}
                      ianaTimeZone={ianaTimeZone}
                      onOpenIncident={incidentId => {
                        setSelectedIncidentId(incidentId);
                        setActiveTab('incidents');
                      }}
                      emptyTitle="Sin accesos aplicables en esta rama"
                      emptyDescription={detail.personResult.metrics.evidenceComplete
                        ? 'La evidencia disponible confirmó que no existen accesos para evaluar.'
                        : 'No existe evidencia suficiente para confirmar la ausencia de accesos.'}
                    />
                  </div>
                </Tab>
                <Tab name="findings" label={`Desvíos (${detail.deviationCount})`} icon={<AlertCircle className="size-3.5" />} contentLayout="edge-to-edge">
                  <div className="flex min-h-0 flex-1 flex-col">
                    <CertificationPersonFindingsQuery
                      key={`${detail.runId}:${detail.nodeKey}:${detail.personResult.person.personPublicId}`}
                      runId={detail.runId}
                      personId={detail.personResult.person.personPublicId}
                      nodeKey={detail.nodeKey}
                      ianaTimeZone={ianaTimeZone}
                      onRefresh={() => { if (!findingDetailOpen) onRetry(); }}
                      onDetailOpenChange={setFindingDetailOpen}
                    />
                  </div>
                </Tab>
                <Tab name="incidents" label={`Incidencias (${detail.incidentCount})`} icon={<AlertCircle className="size-3.5" />} contentLayout="edge-to-edge">
                  <CertificationPersonIncidents runId={detail.runId} personId={detail.personResult.person.personPublicId} nodeKey={detail.nodeKey}
                    selectedIncidentId={selectedIncidentId} tabPanel />
                </Tab>
                <Tab name="unclassified" label={`No catalogados (${observations.data?.totalCount ?? '…'})`} icon={<FileText className="size-3.5" />} contentLayout="edge-to-edge">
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
