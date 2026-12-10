import { useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { ChevronDown, ListChecks } from 'lucide-react';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { hasVisibleGovernedOperation, type GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { useWatchGovernedOperationFeedback } from '@/shared/governed-operations/GovernedOperationFeedbackContext';
import { DropdownTriggerPill } from '@/components/ui/DropdownListLayout';
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu';
import { useEntityOperationContext } from '@/shared/governed-operations/EntityOperationContext';
import { operationTaskNavigation } from '@/shared/governed-operations/operationTaskNavigation';
import { DeletionPendingPill } from '@/shared/ui/DeletionPendingPill';
import { Pill } from '@/shared/ui/Pill/Pill';
import { governedOperationStatusLabel, governedOperationStatusTooltip, GovernedOperationStatusPill } from './GovernedOperationStatusPill';
import { Pagination } from '@/shared/ui/Pagination/Pagination';

export interface GovernedOperationHistoryControl {
  representative: GovernedOperationSummary | null;
  total: number;
  page: number;
  pageSize: number;
  loading: boolean;
  error: boolean;
  onOpen: () => void;
  onRetry: () => void;
  onPageChange: (page: number, pageSize: number) => void;
}

/** El backend ordena la relevancia; la celda conserva acceso a todas las tareas devueltas. */
export function GovernedOperationStatusCell({
  operations: allOperations = [],
  deletionPending = false,
  deletionTaskId,
  beforeNavigate,
  purpose = 'pending',
  readOnly = false,
  multipleOperationsPresentation = 'first-and-count',
  showAllOperations = false,
  fillAvailableWidth = true,
  historyPage,
}: {
  operations?: readonly GovernedOperationSummary[];
  deletionPending?: boolean;
  deletionTaskId?: string | number | null;
  beforeNavigate?: () => boolean | Promise<boolean>;
  purpose?: 'pending' | 'history';
  readOnly?: boolean;
  multipleOperationsPresentation?: 'first-and-count' | 'bundle';
  /** Muestra una píldora por operación. Útil en superficies amplias como drawers. */
  showAllOperations?: boolean;
  /** Permite que la celda complete una columna tabular; en filas compactas debe medir por contenido. */
  fillAvailableWidth?: boolean;
  historyPage?: GovernedOperationHistoryControl;
}) {
  const [open, setOpen] = useState(false);
  const trigger = useRef<HTMLButtonElement>(null);
  const selectedTaskId = useRef<string | null>(null);
  const context = useEntityOperationContext();
  const navigate = useNavigate();
  const visible = purpose === 'history' ? allOperations : allOperations.filter(hasVisibleGovernedOperation);
  const historyRepresentative = purpose === 'history' ? historyPage?.representative : undefined;
  const pageOperations = historyRepresentative
    ? [historyRepresentative, ...visible.filter(operation => operation.taskId !== historyRepresentative.taskId)] : visible;
  const operations = readOnly ? pageOperations.map(operation => ({ ...operation, canManageFromContext: false })) : pageOperations;
  useWatchGovernedOperationFeedback(pageOperations.filter(operation => operation.taskKind !== 'AccessRemediationTask' && operation.taskKind !== 'WorkerTask'));
  if (!operations.length) {
    if (historyPage?.loading) return <span className="text-secondary-color text-xs">Cargando tareas…</span>;
    if (historyPage?.error) return <button type="button" className="text-secondary-color text-xs" onClick={historyPage.onRetry}>Reintentar tareas</button>;
    return (
      <DeletionPendingPill
        deletionPending={deletionPending}
        deletionTaskId={deletionTaskId}
        beforeNavigate={beforeNavigate}
        readOnly={readOnly}
      />
    );
  }
  if (showAllOperations) {
    return <div
      className="governedOperationStatusCell flex min-w-0 max-w-full flex-col items-start gap-2"
    >
      {operations.map(operation => (
        <GovernedOperationStatusPill
          key={operation.taskId}
          purpose={purpose}
          operation={operation}
          beforeNavigate={beforeNavigate}
        />
      ))}
    </div>;
  }
  const total = historyPage?.total ?? operations.length;
  const additionalTaskCount = total - 1;
  const bundled = multipleOperationsPresentation === 'bundle' && total > 1;
  const menuOperations = bundled ? operations : operations.slice(1);
  const selectOperation = (operation: GovernedOperationSummary) => {
    if (selectedTaskId.current === operation.taskId) return;
    selectedTaskId.current = operation.taskId;
    setOpen(false);
    if (context) context.open({ operation, beforeNavigate, anchor: trigger.current ?? undefined });
    else void (async () => { if (!beforeNavigate || await beforeNavigate()) {
      const navigation = operationTaskNavigation(operation);
      navigate(navigation.to, { state: navigation.state });
    } })();
  };
  return <div className={`governedOperationStatusCell flex min-w-0 max-w-full flex-nowrap items-center justify-start gap-1.5 ${fillAvailableWidth ? 'w-full' : 'w-auto shrink-0'}`}>
    {!bundled && <GovernedOperationStatusPill operation={operations[0]} beforeNavigate={beforeNavigate}
      purpose={purpose} onOpenContext={() => setOpen(false)} />}
    {total > 1 && <DropdownMenu open={open} onOpenChange={next => {
      if (next) selectedTaskId.current = null;
      if (next) {
        context?.closeMenu?.();
        historyPage?.onOpen();
      }
      setOpen(next);
    }}>
      <DropdownMenuTrigger asChild>{bundled
        ? <button ref={trigger}
          type="button"
          className="governedTaskPillTrigger inline-flex max-w-full overflow-hidden rounded-md border-0 bg-transparent p-0"
          data-operation-trigger={operations.map(operation => operation.taskId).join(' ')}
          aria-label={`${total} tareas pendientes`}
          title={`Ver ${total} tareas pendientes`}
          onPointerDown={event => event.stopPropagation()}
          onClick={event => event.stopPropagation()}>
          <Pill size="sm" variant="slate" className="governedTaskPill flex items-center justify-start gap-2">
            <ListChecks className="size-3.5 shrink-0 text-secondary-color" aria-hidden="true" />
            <span className="min-w-0 truncate text-xs font-medium">{total} tareas pendientes</span>
            <ChevronDown className="size-3.5 shrink-0 text-secondary-color" aria-hidden="true" />
          </Pill>
        </button>
        : <DropdownTriggerPill ref={trigger}
          data-operation-trigger={operations.slice(1).map(operation => operation.taskId).join(' ')}
          aria-label={`+${additionalTaskCount} ${additionalTaskCount === 1 ? 'tarea' : 'tareas'}`}
          title={`${additionalTaskCount} ${additionalTaskCount === 1 ? 'tarea adicional' : 'tareas adicionales'}`}
          onPointerDown={event => event.stopPropagation()}
          onClick={event => event.stopPropagation()}
          label={`+${additionalTaskCount}`} />}</DropdownMenuTrigger>
      <DropdownMenuContent align="start" aria-label={purpose === 'history' ? 'Resultados de tareas' : 'Tareas pendientes'} aria-labelledby={undefined} className="max-h-80 max-w-80 overflow-y-auto overscroll-contain">
        {historyPage?.error && <button type="button" onClick={historyPage.onRetry} className="text-secondary-color text-xs p-2">No se pudieron cargar las tareas. Reintentar</button>}
        {menuOperations.map(operation => <UiTooltip key={operation.taskId} text={governedOperationStatusTooltip(operation)}
          side="left" align="center" triggerClassName="flex w-full" suppressAfterClick>
          <DropdownMenuItem className="w-full gap-2 py-2"
          onClick={event => { event.stopPropagation(); selectOperation(operation); }}
          onSelect={event => {
            event.preventDefault();
            selectOperation(operation);
          }}>
          <ListChecks className="size-4 shrink-0 text-secondary-color" /><span className="whitespace-normal">{governedOperationStatusLabel(operation)}</span>
          </DropdownMenuItem>
        </UiTooltip>)}
        {historyPage && <div onClick={event => event.stopPropagation()}>
          <Pagination page={historyPage.page} pageSize={historyPage.pageSize} total={historyPage.total}
            loading={historyPage.loading} onPageChange={historyPage.onPageChange} minimal />
        </div>}
      </DropdownMenuContent>
    </DropdownMenu>}
  </div>;
}
