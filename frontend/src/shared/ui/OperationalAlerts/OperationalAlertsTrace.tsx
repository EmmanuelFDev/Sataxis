import { useState, type ReactNode } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import {
  AlertTriangle,
  CheckCircle2,
  ChevronDown,
  Clock,
  Layers,
  Loader2,
  ShieldAlert,
} from 'lucide-react';
import {
  hasVisibleGovernedOperation,
  type GovernedOperationSummary,
} from '@/shared/governed-operations/governedOperationSchema';
import { useEntityOperationContext } from '@/shared/governed-operations/EntityOperationContext';
import { operationTaskNavigation } from '@/shared/governed-operations/operationTaskNavigation';
import { governedOperationAlertPresentation } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusPill';
import { ThinkingState, type ThinkingTraceRow } from '@/shared/ui/ThinkingState';
import {
  UiTooltip,
  UiTooltipTriggerBadge,
  type UiTooltipPage,
} from '@/components/tooltip/tooltip';
import type { PillVariant } from '@/shared/ui/Pill/Pill';
import { Button } from '@/components/ui/button';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { cn } from '@/lib/utils';
import type { OperationalAlertItem, OperationalAlertsOverflowMode } from './OperationalAlerts';

export interface OperationalAlertsTraceProps {
  items?: readonly OperationalAlertItem[];
  governedOperations?: readonly GovernedOperationSummary[];
  beforeNavigate?: () => boolean | Promise<boolean>;
  maxVisibleItems?: number;
  defaultExpanded?: boolean;
  title?: string;
  moreItemsLabel?: (hiddenCount: number) => string;
  relatedTaskIds?: ReadonlySet<string>;
  showRelatedOperations?: boolean;
  /** Agrupa tareas idénticas en una fila con contador (×N). Por defecto false. */
  groupIdentical?: boolean;
  /** Cómo resolver exceso de filas: 'modal' (default), 'inline' o 'scroll'. */
  overflowMode?: OperationalAlertsOverflowMode;
  maxHeight?: string | number;
  className?: string;
}

function relatedOperationMessage(
  message: string,
  operation: GovernedOperationSummary,
  emphasized: boolean,
): ReactNode {
  if (!emphasized) return message;
  const compact = operation.compactElementLabel?.trim();
  const type = operation.elementTypeLabel?.trim();
  const label = compact || type;
  if (!label) return message;

  const index = message.toLocaleLowerCase('es').indexOf(label.toLocaleLowerCase('es'));
  if (index < 0) return message;
  return <>
    {message.slice(0, index)}
    <strong className="font-bold text-primary-color">{message.slice(index, index + label.length)}</strong>
    {message.slice(index + label.length)}
  </>;
}

type TraceTone = 'rose' | 'amber' | 'blue' | 'slate';

const DOT_TONE_CLASSES: Record<TraceTone, string> = {
  rose: 'bg-rose-500',
  amber: 'bg-amber-500',
  blue: 'bg-blue-500',
  slate: 'bg-slate-400',
};

function mapPillVariantToTraceTone(variant: PillVariant): TraceTone {
  if (variant === 'rose') return 'rose';
  if (variant === 'blue') return 'blue';
  if (variant === 'slate') return 'slate';
  return 'amber';
}

function resolveTriggerLabel(
  operation: GovernedOperationSummary,
  tone: TraceTone,
  hasContextMenu: boolean,
): string {
  if (!hasContextMenu) return 'Ver tarea';
  if (operation.canManageFromContext === false) return 'Ver estado';
  if (tone === 'rose') return 'Resolver';
  return 'Ver acciones';
}

function resolveToneIcon(tone: TraceTone): ReactNode {
  if (tone === 'rose') return <ShieldAlert className="size-3.5 text-rose-600" />;
  if (tone === 'blue') return <Clock className="size-3.5 text-blue-600" />;
  if (tone === 'slate') return <CheckCircle2 className="size-3.5 text-slate-500" />;
  return <AlertTriangle className="size-3.5 text-amber-600" />;
}

function buildOperationPages(
  operation: GovernedOperationSummary,
  actionName: string,
  pillLabel: string,
  tone: TraceTone,
): UiTooltipPage[] {
  const pages: UiTooltipPage[] = [
    {
      icon: resolveToneIcon(tone),
      eyebrow: operation.operationLabel || actionName,
      title: operation.summary || operation.errorMessage || pillLabel,
      subtitle: operation.errorMessage && operation.errorMessage !== operation.summary ? (
        <>
          <mark className="rounded bg-rose-50 px-1 py-0.5 font-medium text-rose-900">
            {operation.errorMessage}
          </mark>
          {operation.waitingReason ? ` · ${operation.waitingReason}` : null}
        </>
      ) : (
        operation.waitingReason ||
        operation.transitionLabel ||
        pillLabel
      ),
      meta: `Tarea ${operation.taskId.slice(0, 8)} · ${operation.jobType}`,
    },
  ];

  if (operation.operationalRecovery) {
    pages.push({
      icon: <CheckCircle2 className="size-3.5 text-emerald-600" />,
      eyebrow: 'Recuperación operativa',
      title: 'Recuperación registrada manualmente',
      subtitle: operation.operationalRecovery.reason || 'La operación fue marcada como recuperada.',
      meta: `Estado previo: ${operation.operationalRecovery.previousStatus}`,
    });
  } else if (operation.childSummary.total > 0) {
    const { total, completed, active, failed, verificationPending } = operation.childSummary;
    pages.push({
      icon: <Layers className="size-3.5 text-zinc-700" />,
      eyebrow: 'Trabajos derivados',
      title: `${total} ${total === 1 ? 'trabajo derivado' : 'trabajos derivados'}`,
      subtitle: `${completed} completados, ${active} activos y ${failed} con error.`,
      meta:
        verificationPending > 0
          ? `${verificationPending} pendientes de verificación`
          : `Estado efectivo: ${operation.effectiveState || pillLabel}`,
    });
  } else if (operation.workerDispatch || (operation.operationApprovals && operation.operationApprovals.length > 0)) {
    const dispatch = operation.workerDispatch;
    const firstApproval = operation.operationApprovals?.[0];
    const approved = dispatch?.approvalCount ?? firstApproval?.approvalCount ?? 0;
    const required = dispatch?.requiredApprovalCount ?? firstApproval?.requiredApprovalCount ?? 0;
    pages.push({
      icon: <Layers className="size-3.5 text-zinc-700" />,
      eyebrow: 'Flujo de aprobación',
      title: dispatch?.policy || firstApproval?.operationLabel || 'Control de aprobación',
      subtitle:
        dispatch?.blockReason ||
        (required > 0
          ? `Aprobaciones registradas: ${approved} de ${required}.`
          : `Estado del flujo: ${dispatch?.status ?? firstApproval?.status ?? 'En evaluación'}.`),
      meta: `Ámbito: ${dispatch?.group || operation.entityType}`,
    });
  }

  return pages;
}

function resolveDomainTone(variant?: OperationalAlertItem['variant']): TraceTone {
  if (variant === 'rose') return 'rose';
  if (variant === 'blue') return 'blue';
  if (variant === 'slate') return 'slate';
  return 'amber';
}

interface ModalViewState {
  subtitle: string;
  ownRows: ThinkingTraceRow[];
  relatedRows: ThinkingTraceRow[];
  mode: 'all' | 'group';
  grouped: boolean;
}

interface DisplayTraceItem {
  row: ThinkingTraceRow;
  itemCount: number;
}

function ModalTraceList({ rows }: { rows: readonly ThinkingTraceRow[] }) {
  return (
    <div className="relative pl-6">
      <div className="flex flex-col gap-3">
        {rows.map((row, index) => (
          <div
            key={row.id ?? `modal-row-${index}`}
            className="relative flex items-start gap-2 text-[12.5px] leading-relaxed"
          >
            <span className="absolute -left-6 top-1 z-10 flex size-4 items-center justify-center">
              {row.icon}
            </span>
            <span className="min-w-0 flex-1 font-medium text-slate-800">
              {row.primary}
            </span>
          </div>
        ))}
      </div>
    </div>
  );
}

export function OperationalAlertsTrace({
  items = [],
  governedOperations = [],
  beforeNavigate,
  maxVisibleItems = 3,
  defaultExpanded = true,
  title,
  moreItemsLabel,
  relatedTaskIds,
  showRelatedOperations = true,
  groupIdentical = false,
  overflowMode = 'modal',
  maxHeight,
  className,
}: OperationalAlertsTraceProps) {
  const [showAllInline, setShowAllInline] = useState(false);
  const [modalView, setModalView] = useState<ModalViewState | null>(null);
  const navigate = useNavigate();
  const operationContext = useEntityOperationContext();

  const governedTaskIds = new Set(governedOperations.map((operation) => operation.taskId));
  const domainItems = items.filter((item) => !item.taskId || !governedTaskIds.has(item.taskId));

  const preparedOperations = governedOperations
    .filter(operation => showRelatedOperations || relatedTaskIds?.has(operation.taskId) !== true)
    .filter(hasVisibleGovernedOperation)
    .map((operation) => {
      const isRelated = relatedTaskIds?.has(operation.taskId) === true;
      const { actionName, pillLabel, variant, isRunning } = governedOperationAlertPresentation(operation);
      const requestingRetry = operationContext?.pendingTaskIds?.has(operation.taskId) === true;
      const visiblePillLabel = requestingRetry ? 'Solicitando reintento…' : pillLabel;
      const tone = requestingRetry ? 'blue' : mapPillVariantToTraceTone(variant);
      const pages = buildOperationPages(operation, actionName, visiblePillLabel, tone);
      const backendMessage = requestingRetry
        ? 'Se está solicitando el reintento de los trabajos fallidos.'
        : isRelated && operation.compactSummary?.trim()
        ? operation.compactSummary.trim()
        : operation.operationalRecovery
        ? operation.summary
        : operation.errorMessage || operation.summary || 'Operación gobernada';
      const navigation = operationTaskNavigation(operation);
      const hasContextMenu = Boolean(operationContext);
      const triggerLabel = resolveTriggerLabel(operation, tone, hasContextMenu);
      const linkAriaLabel = `${actionName}. ${
        hasContextMenu
          ? operation.canManageFromContext === false
            ? 'Ver estado'
            : 'Ver acciones'
          : 'Ir a tarea gobernada'
      }`;
      const groupKey = `${isRelated ? 'related' : 'own'}::${backendMessage}::${visiblePillLabel}::${tone}`;

      return {
        operation,
        isRelated,
        actionName,
        visiblePillLabel,
        tone,
        isRunning,
        requestingRetry,
        backendMessage,
        pages,
        navigation,
        hasContextMenu,
        triggerLabel,
        linkAriaLabel,
        groupKey,
      };
    });

  const buildIndividualRow = (
    entry: (typeof preparedOperations)[number],
    inModal = false,
  ): ThinkingTraceRow => {
    const {
      operation,
      isRelated,
      visiblePillLabel,
      tone,
      isRunning,
      requestingRetry,
      backendMessage,
      pages,
      navigation,
      hasContextMenu,
      triggerLabel,
      linkAriaLabel,
    } = entry;

    return {
      id: `trace-op-${operation.taskId}${inModal ? '-modal' : ''}`,
      icon: requestingRetry || isRunning
        ? <Loader2 className="size-3.5 animate-spin text-blue-600" aria-hidden="true" />
        : <span className={cn('size-2 rounded-full ring-2 ring-white', DOT_TONE_CLASSES[tone])} />,
      primary: (
        <span className="font-normal text-secondary-color leading-relaxed">
          <span>{relatedOperationMessage(
            backendMessage,
            operation,
            isRelated,
          )}</span>{' '}
          <UiTooltip
            variant="popover"
            side="top"
            align="start"
            sideOffset={8}
            delay={120}
            triggerElement="span"
            triggerClassName="inline-flex align-middle"
            pages={pages}
          >
            <UiTooltipTriggerBadge
              icon={resolveToneIcon(tone)}
              label={visiblePillLabel}
              countSuffix={pages.length > 1 ? `+${pages.length - 1}` : undefined}
            />
          </UiTooltip>{' '}
          <Link
            to={navigation.to}
            state={navigation.state}
            replace={navigation.replace}
            data-operation-trigger={operation.taskId}
            aria-label={linkAriaLabel}
            aria-haspopup={hasContextMenu ? 'menu' : undefined}
            aria-expanded={hasContextMenu ? operationContext?.menuTaskId === operation.taskId : undefined}
            className="inline-flex items-center gap-0.5 align-baseline text-xs font-medium text-primary-color no-underline hover:underline outline-none"
            onPointerDown={(event) => event.stopPropagation()}
            onDoubleClick={(event) => event.stopPropagation()}
            onClick={async (event) => {
              event.stopPropagation();
              if (
                operationContext &&
                !event.ctrlKey &&
                !event.metaKey &&
                !event.shiftKey &&
                !event.altKey &&
                event.button === 0
              ) {
                event.preventDefault();
                operationContext.open({
                  operation,
                  beforeNavigate,
                  anchor: event.currentTarget,
                });
                return;
              }
              if (
                !beforeNavigate ||
                event.ctrlKey ||
                event.metaKey ||
                event.shiftKey ||
                event.altKey ||
                event.button !== 0
              ) {
                return;
              }
              event.preventDefault();
              if (await beforeNavigate()) {
                navigate(navigation.to, { state: navigation.state });
              }
            }}
          >
            <span>{triggerLabel}</span>
            {hasContextMenu && <ChevronDown className="size-3 shrink-0 text-secondary-color" aria-hidden="true" />}
          </Link>
        </span>
      ),
    };
  };

  const groupOperationEntries = (
    entries: (typeof preparedOperations),
  ): DisplayTraceItem[] => {
    const groups = new Map<string, (typeof preparedOperations)>();
    for (const entry of entries) {
      const existing = groups.get(entry.groupKey);
      if (existing) {
        existing.push(entry);
      } else {
        groups.set(entry.groupKey, [entry]);
      }
    }

    return Array.from(groups.values()).map((group) => {
      if (group.length === 1) {
        return { row: buildIndividualRow(group[0], false), itemCount: 1 };
      }
      const rep = group[0];
      const anyRunning = group.some(item => item.requestingRetry || item.isRunning);
      return {
        itemCount: group.length,
        row: {
          id: `trace-group-${rep.groupKey}`,
          icon: anyRunning
            ? <Loader2 className="size-3.5 animate-spin text-blue-600" aria-hidden="true" />
            : <span className={cn('size-2 rounded-full ring-2 ring-white', DOT_TONE_CLASSES[rep.tone])} />,
          primary: (
            <span className="font-normal text-secondary-color leading-relaxed">
              <span>{relatedOperationMessage(
                rep.backendMessage,
                rep.operation,
                rep.isRelated,
              )}</span>{' '}
              <UiTooltip
                variant="popover"
                side="top"
                align="start"
                sideOffset={8}
                delay={120}
                triggerElement="span"
                triggerClassName="inline-flex align-middle"
                pages={rep.pages}
              >
                <UiTooltipTriggerBadge
                  icon={resolveToneIcon(rep.tone)}
                  label={rep.visiblePillLabel}
                />
              </UiTooltip>{' '}
              <span className="inline-flex items-center rounded-full bg-slate-100 px-1.5 py-0.5 text-[11px] font-semibold text-slate-700 align-middle">
                ×{group.length}
              </span>{' '}
              <button
                type="button"
                onClick={(event) => {
                  event.stopPropagation();
                  setModalView({
                    subtitle: `${group.length} tareas agrupadas · ${rep.visiblePillLabel}`,
                    ownRows: rep.isRelated ? [] : group.map(item => buildIndividualRow(item, true)),
                    relatedRows: rep.isRelated ? group.map(item => buildIndividualRow(item, true)) : [],
                    mode: 'group',
                    grouped: false,
                  });
                }}
                className="inline-flex cursor-pointer items-center gap-0.5 align-baseline !border-0 !bg-transparent !p-0 text-xs font-medium text-primary-color hover:underline outline-none"
              >
                Ver {group.length} tareas
              </button>
            </span>
          ),
        },
      };
    });
  };

  const domainItemsDisplay: DisplayTraceItem[] = domainItems.map((item, index) => {
    const tone = resolveDomainTone(item.variant);
    const pages: UiTooltipPage[] = [
      {
        icon: resolveToneIcon(tone),
        eyebrow: 'Alerta operativa',
        title: item.title,
        subtitle: item.subtitle ?? 'Revisá el contexto operativo de esta entidad.',
      },
    ];

    return {
      itemCount: 1,
      row: {
        id: item.id !== undefined ? String(item.id) : `trace-domain-${index}`,
        icon: <span className={cn('size-2 rounded-full ring-2 ring-white', DOT_TONE_CLASSES[tone])} />,
        primary: (
          <span className="font-normal text-secondary-color leading-relaxed">
            <span>{item.title}</span>{' '}
            <UiTooltip
              variant="popover"
              side="top"
              align="start"
              sideOffset={8}
              delay={120}
              triggerElement="span"
              triggerClassName="inline-flex align-middle"
              pages={pages}
            >
              <UiTooltipTriggerBadge
                icon={resolveToneIcon(tone)}
                label="Detalle"
              />
            </UiTooltip>
          </span>
        ),
      },
    };
  });

  const ownEntries = preparedOperations.filter(entry => !entry.isRelated);
  const relatedEntries = preparedOperations.filter(entry => entry.isRelated);

  const ownGroupedItems = groupOperationEntries(ownEntries);
  const relatedGroupedItems = groupOperationEntries(relatedEntries);

  const ownDisplayItems: DisplayTraceItem[] = groupIdentical
    ? ownGroupedItems
    : ownEntries.map(entry => ({ row: buildIndividualRow(entry, false), itemCount: 1 }));
  const relatedDisplayItems: DisplayTraceItem[] = groupIdentical
    ? relatedGroupedItems
    : relatedEntries.map(entry => ({ row: buildIndividualRow(entry, false), itemCount: 1 }));

  const inlineItems = [...ownDisplayItems, ...domainItemsDisplay, ...relatedDisplayItems];
  if (inlineItems.length === 0) return null;

  const totalIndividualCount = ownEntries.length + domainItemsDisplay.length + relatedEntries.length;
  const totalGroupedRowCount = ownGroupedItems.length + domainItemsDisplay.length + relatedGroupedItems.length;
  const hasGroupedItems = groupIdentical && totalIndividualCount > totalGroupedRowCount;

  const visibleItems = showAllInline ? inlineItems : inlineItems.slice(0, maxVisibleItems);
  const visibleRows = visibleItems.map(item => item.row);
  const hiddenItems = inlineItems.slice(visibleItems.length);
  const hiddenAlertCount = hiddenItems.reduce((sum, item) => sum + item.itemCount, 0);

  const opensModalOnExpand = overflowMode === 'modal' && (hiddenAlertCount > 2 || hasGroupedItems);
  const effectiveMaxHeight = overflowMode === 'scroll' ? (maxHeight ?? 224) : maxHeight;
  const doneLabel = title ?? (totalIndividualCount === 1
    ? '1 alerta operativa'
    : `${totalIndividualCount} alertas operativas`);

  const openFullActivityModal = (grouped: boolean = groupIdentical) => {
    const useGroupedRows = grouped && hasGroupedItems;
    const ownRowsForModal = useGroupedRows
      ? [...ownGroupedItems.map(item => item.row), ...domainItemsDisplay.map(item => item.row)]
      : [...ownEntries.map(entry => buildIndividualRow(entry, true)), ...domainItemsDisplay.map(item => item.row)];
    const relatedRowsForModal = useGroupedRows
      ? relatedGroupedItems.map(item => item.row)
      : relatedEntries.map(entry => buildIndividualRow(entry, true));
    const ownCount = ownEntries.length + domainItemsDisplay.length;
    const relatedCount = relatedEntries.length;
    const hasBoth = ownCount > 0 && relatedCount > 0;
    const groupedSuffix = useGroupedRows
      ? ` · ${totalGroupedRowCount} ${totalGroupedRowCount === 1 ? 'grupo' : 'grupos'}`
      : '';
    setModalView({
      subtitle: hasBoth
        ? `${ownCount} ${ownCount === 1 ? 'propia' : 'propias'} · ${relatedCount} ${relatedCount === 1 ? 'relacionada' : 'relacionadas'} (${totalIndividualCount} en total)${groupedSuffix}`
        : `${totalIndividualCount} ${totalIndividualCount === 1 ? 'registro operativo' : 'registros operativos'}${groupedSuffix}`,
      ownRows: ownRowsForModal,
      relatedRows: relatedRowsForModal,
      mode: 'all',
      grouped: useGroupedRows,
    });
  };

  const modalHasBothGroups = Boolean(
    modalView && modalView.ownRows.length > 0 && modalView.relatedRows.length > 0,
  );
  const modalRowCount = modalView
    ? modalView.ownRows.length + modalView.relatedRows.length
    : 0;

  return (
    <div className={cn('flex w-full flex-col', className)}>
      <ThinkingState
        variant="Steps"
        doneLabel={doneLabel}
        rows={visibleRows}
        autoAnimate={false}
        isWorking={false}
        defaultExpanded={defaultExpanded}
        contentMaxHeight={effectiveMaxHeight}
        className="max-w-none"
      />
      {hiddenAlertCount > 0 ? (
        <button
          type="button"
          onClick={() => {
            if (opensModalOnExpand) {
              openFullActivityModal(groupIdentical);
            } else {
              setShowAllInline(true);
            }
          }}
          className="mt-1.5 ml-6 w-fit cursor-pointer !border-0 !bg-transparent !p-0 text-xs font-medium text-secondary-color hover:text-primary-color hover:underline"
        >
          {moreItemsLabel?.(hiddenAlertCount)
            ?? `Ver ${hiddenAlertCount} ${hiddenAlertCount === 1 ? 'alerta más' : 'alertas más'}`}
        </button>
      ) : hasGroupedItems && overflowMode === 'modal' ? (
        <button
          type="button"
          onClick={() => openFullActivityModal(false)}
          className="mt-1.5 ml-6 w-fit cursor-pointer !border-0 !bg-transparent !p-0 text-xs font-medium text-secondary-color hover:text-primary-color hover:underline"
        >
          Ver toda la actividad ({totalIndividualCount})
        </button>
      ) : null}
      <ActionModalLayout
        open={Boolean(modalView)}
        onClose={() => setModalView(null)}
        title={doneLabel}
        subtitle={modalView?.subtitle}
        headerActions={modalView ? (
          modalView.mode === 'group' && totalIndividualCount > modalRowCount ? (
            <Button
              type="button"
              variant="ghost"
              size="sm"
              onClick={() => openFullActivityModal(false)}
              className="h-6 px-2 text-xs font-medium text-primary-color"
            >
              Ver todas ({totalIndividualCount})
            </Button>
          ) : modalView.mode === 'all' && modalView.grouped ? (
            <Button
              type="button"
              variant="ghost"
              size="sm"
              onClick={() => openFullActivityModal(false)}
              className="h-6 px-2 text-xs font-medium text-primary-color"
            >
              Ver detalle completo ({totalIndividualCount})
            </Button>
          ) : modalView.mode === 'all' && !modalView.grouped && hasGroupedItems ? (
            <Button
              type="button"
              variant="ghost"
              size="sm"
              onClick={() => openFullActivityModal(true)}
              className="h-6 px-2 text-xs font-medium text-primary-color"
            >
              Agrupar ({totalGroupedRowCount})
            </Button>
          ) : undefined
        ) : undefined}
        modalWidth="compact"
        bodyClassName="max-h-[68vh] overflow-y-auto px-5 py-4"
        footer={(
          <Button
            type="button"
            variant="outline"
            size="sm"
            onClick={() => setModalView(null)}
          >
            Cerrar
          </Button>
        )}
      >
        {modalView && (
          modalHasBothGroups ? (
            <div className="flex flex-col gap-5">
              <section className="flex flex-col gap-2.5">
                <h4 className="text-[11px] font-semibold uppercase tracking-wide text-secondary-color">
                  Actividad propia ({modalView.grouped ? ownEntries.length + domainItemsDisplay.length : modalView.ownRows.length})
                </h4>
                <ModalTraceList rows={modalView.ownRows} />
              </section>
              <section className="flex flex-col gap-2.5 border-t border-soft pt-4">
                <h4 className="text-[11px] font-semibold uppercase tracking-wide text-secondary-color">
                  Actividad relacionada ({modalView.grouped ? relatedEntries.length : modalView.relatedRows.length})
                </h4>
                <ModalTraceList rows={modalView.relatedRows} />
              </section>
            </div>
          ) : (
            <ModalTraceList rows={[...modalView.ownRows, ...modalView.relatedRows]} />
          )
        )}
      </ActionModalLayout>
    </div>
  );
}
