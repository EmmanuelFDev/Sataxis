import { Fragment, useState } from 'react';
import { ArrowUpRight, History, Loader2, RotateCcw } from 'lucide-react';
import { Link, useNavigate } from 'react-router-dom';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { CopyButton } from '@/shared/ui/Buttons/CopyButton';
import { DrawerListItem } from '@/shared/ui/DrawerListItem';
import { ExpandableText } from '@/shared/ui/ExpandableContent/ExpandableContent';
import { StaticSearchInput } from '@/shared/ui/Inputs/StaticSearchInput';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { DetailPanelError } from '@/shared/ui/SplitLayout/DetailPanelError';
import { DetailPanelLoading } from '@/shared/ui/SplitLayout/DetailPanelLoading';
import { RelativeDateTime } from '@/shared/ui/DateCell';
import { useExecutionQueueFailures } from '@/features/worker-operations/hooks/useExecutionQueueFailures';
import { getDerivedFailureCounts } from '@/features/worker-operations/domain/workerOperationStatus';
import { workerOperationNavigation } from '@/features/worker-operations/domain/workerOperationsNavigation';
import type { ExecutionQueueFailureItem } from '@/features/worker-operations/executionQueueFailureTypes';
import type { AccessChangeTask } from '../../../domain/accessChangeTask.types';

const PAGE_SIZE = 20;

function FailureListItem({ failure, onOpen, onRetry, retrying }: {
  failure: ExecutionQueueFailureItem;
  onOpen: () => void;
  onRetry: () => void;
  retrying: boolean;
}) {
  const navigation = workerOperationNavigation(failure.id);
  const subtitle = [
    failure.personReference?.displayName,
    failure.taskReference,
    failure.relationship,
  ].filter(Boolean).join(' · ');

  const actionClass = 'inline-flex h-6 items-center justify-center gap-1 rounded-md border border-soft bg-transparent px-2 text-[11px] font-medium text-secondary-color transition-colors hover:bg-muted hover:text-primary-color disabled:pointer-events-none disabled:opacity-40';

  return (
    <DrawerListItem
      title={<ExpandableText text={failure.label} maxLines={2} label="nombre del trabajo" />}
      headerMeta={failure.isHistoricalAttempt ? (
        <span className="inline-flex items-center gap-1 rounded-full bg-muted px-2 py-0.5 text-[11px] text-secondary-color">
          <History className="size-3" aria-hidden="true" />
          {failure.isAdministrativelyClosed ? 'Seguimiento cerrado' : 'Intento anterior'}
        </span>
      ) : undefined}
      footer={(
        <div className="flex flex-wrap items-center gap-x-2 gap-y-0.5 text-xs text-secondary-color">
          <span>Intento {failure.attempts} de {failure.maxAttempts}</span>
          {failure.finishedAt && (
            <>
              <span className="text-placeholder-color" aria-hidden="true">·</span>
              <RelativeDateTime value={failure.finishedAt} />
            </>
          )}
          {failure.correlationId && (
            <>
              <span className="text-placeholder-color" aria-hidden="true">·</span>
              <span className="max-w-[220px] truncate font-mono" title={failure.correlationId}>
                {failure.correlationId}
              </span>
            </>
          )}
        </div>
      )}
      footerAction={(
        <div className="flex items-center gap-1.5 opacity-0 transition-opacity focus-within:opacity-100 group-hover/failure:opacity-100">
          {failure.correlationId && (
            <CopyButton
              text={failure.correlationId}
              label="Copiar"
              copiedLabel="Copiado"
              tooltipText="Copiar correlación técnica"
              size="xs"
              className="!h-6 !rounded-md !border-soft !bg-transparent !px-2 !py-0 hover:!bg-muted"
            />
          )}
          {!failure.isHistoricalAttempt && failure.actionCapabilities?.canRetry.allowed === true && (
            <button
              type="button"
              className={actionClass}
              disabled={retrying}
              onClick={(event) => { event.stopPropagation(); onRetry(); }}
              onDoubleClick={(event) => event.stopPropagation()}
            >
              {retrying
                ? <Loader2 className="size-3 animate-spin" aria-hidden="true" />
                : <RotateCcw className="size-3" aria-hidden="true" />}
              Reintentar
            </button>
          )}
          <Link
            {...navigation}
            className={actionClass}
            onClick={(event) => event.stopPropagation()}
            onDoubleClick={(event) => event.stopPropagation()}
          >
            <ArrowUpRight className="size-3" aria-hidden="true" />
            Ver trabajo
          </Link>
        </div>
      )}
      role="listitem"
      aria-label={failure.label}
      tabIndex={0}
      className="group/failure hover:!bg-muted focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--input-focus-border)]"
      onDoubleClick={onOpen}
      onKeyDown={(event) => {
        if (event.target !== event.currentTarget || event.key !== 'Enter') return;
        event.preventDefault();
        onOpen();
      }}
    >
      {subtitle && (
        <p className="mt-0.5 text-xs font-normal leading-snug text-secondary-color">{subtitle}</p>
      )}
      <ExpandableText
        text={failure.message}
        maxLines={3}
        label="detalle del error"
        className="mt-1.5 text-sm text-primary-color"
      />
      {!failure.isHistoricalAttempt
        && failure.actionCapabilities?.canRetry.allowed === false
        && failure.actionCapabilities.canRetry.blockReason && (
          <p className="mt-1.5 text-xs leading-relaxed text-secondary-color">
            {failure.actionCapabilities.canRetry.blockReason}
          </p>
        )}
    </DrawerListItem>
  );
}

export function AccessChangeTaskFailuresTab({
  task,
  preparingRetryTarget,
  onRetryAll,
  onRetryOne,
}: {
  task: AccessChangeTask;
  preparingRetryTarget: string | null;
  onRetryAll: () => void;
  onRetryOne: (failureId: ExecutionQueueFailureItem['id']) => void;
}) {
  const [page, setPage] = useState(1);
  const summary = task.childSummary;
  const { attention, historical } = getDerivedFailureCounts(summary);
  const [includeHistorical, setIncludeHistorical] = useState(() => attention === 0 && historical > 0);
  const [search, setSearch] = useState('');
  const navigate = useNavigate();
  const refreshKey = summary
    ? [summary.pending, summary.running, summary.paused, summary.completed,
    summary.failed, summary.rejected, summary.cancelled, attention, historical].join(':')
    : '';
  const query = useExecutionQueueFailures(task.id, {
    page,
    pageSize: PAGE_SIZE,
    includeHistorical,
    search,
    refreshKey,
  });

  if (query.isPending) return <DetailPanelLoading message="Cargando errores derivados..." />;
  if (query.isError || !query.data) {
    return <DetailPanelError message="No se pudieron cargar los errores de los trabajos derivados."
      onRetry={() => void query.refetch()} />;
  }

  const result = query.data;
  return (
    <div className="flex min-w-0 flex-col gap-1">
      <p className="text-xs text-secondary-color">
        {result.affectedCount} {result.affectedCount === 1 ? 'requiere atención' : 'requieren atención'}
        {' · '}{result.historicalFailureCount} {result.historicalFailureCount === 1 ? 'error histórico' : 'errores históricos'}
      </p>
      <div className="flex min-w-0 items-center justify-between gap-3">
        <StaticSearchInput
          value={search}
          placeholder="Buscar error, trabajo o correlación..."
          onSearchChange={(value) => { setSearch(value); setPage(1); }}
          className="max-w-xs min-w-0"
        />
        <div className="shrink-0">
          <TableButtonDropdown
            headerMode="none"
            tooltipText="Acciones de errores"
            buttons={[
              ...(result.retryableCount > 0 ? [
                <DropdownListItem
                  key="retry-all"
                  icon={preparingRetryTarget === 'all'
                    ? <Loader2 className="size-4 animate-spin" />
                    : <RotateCcw className="size-4" />}
                  label={result.retryableCount === result.currentFailureCount
                    ? 'Reintentar todos'
                    : 'Reintentar disponibles'}
                  isDisabled={preparingRetryTarget !== null}
                  className="hover:!bg-muted hover:!text-primary-color"
                  onClick={onRetryAll}
                />,
              ] : []),
              ...(result.historicalFailureCount > 0 ? [
                <DropdownListItem
                  key="historical"
                  icon={<History className="size-4" />}
                  label={includeHistorical ? 'Ocultar errores históricos' : 'Mostrar errores históricos'}
                  isSelected={includeHistorical}
                  className="hover:!bg-muted hover:!text-primary-color"
                  onClick={() => { setIncludeHistorical((value) => !value); setPage(1); }}
                />,
              ] : []),
            ]}
          />
        </div>
      </div>

      {result.items.items.length === 0 ? (
        <div className="rounded-lg border border-soft bg-surface px-4 py-6 text-center">
          <p className="text-sm font-semibold text-primary-color">
            {search.trim() ? 'La búsqueda no encontró errores' : 'No quedan errores vigentes para mostrar'}
          </p>
          <p className="mt-1 text-xs text-secondary-color">
            {!search.trim() && result.historicalFailureCount > 0 && !includeHistorical
              ? 'El historial conserva los fallos anteriores y los seguimientos cerrados.'
              : null}
          </p>
        </div>
      ) : (
        <div role="list" aria-label="Errores de trabajos derivados" className="flex flex-col gap-2">
          {result.items.items.map((failure, index) => (
            <Fragment key={failure.id}>
              <FailureListItem
                failure={failure}
                retrying={preparingRetryTarget === String(failure.id)}
                onRetry={() => onRetryOne(failure.id)}
                onOpen={() => {
                  const target = workerOperationNavigation(failure.id);
                  void navigate(target.to, { state: target.state, replace: target.replace });
                }}
              />
              {index < result.items.items.length - 1 && (
                <div className="mx-2 h-px bg-[var(--border-soft)]" aria-hidden="true" />
              )}
            </Fragment>
          ))}
        </div>
      )}

      {result.items.total > PAGE_SIZE && (
        <Pagination
          page={result.items.page}
          pageSize={result.items.pageSize}
          total={result.items.total}
          loading={query.isFetching}
          itemLabel="errores"
          pageSizeOptions={[PAGE_SIZE]}
          onPageChange={(nextPage) => setPage(nextPage)}
        />
      )}
    </div>
  );
}
