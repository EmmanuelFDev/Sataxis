import { NotificationApprovalListItem } from './NotificationApprovalListItem';
import type { ApprovalDecisionTarget } from '@/shared/governed-operations/approvalFlow';
import { Fragment, useCallback, useEffect, useLayoutEffect, useRef, useState, type ComponentProps } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useVirtualizer } from '@tanstack/react-virtual';
import { Archive, ArchiveRestore, ArrowUpRight, CircleAlert, Inbox, Loader2, Mail, MailOpen, X } from 'lucide-react';
import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { Button } from '@/components/ui/button';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { Title } from '@/shared/ui/Typography';
import { TableSelectionProvider } from '@/shared/ui/TableSelection';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { NotificationListItem } from './NotificationListItem';
import { NotificationReasonListItem } from './NotificationReasonListItem';
import { NotificationDetail } from './NotificationDetail';
import { useNotificationPanel } from './useNotifications';
import { useNotificationActions } from './useNotificationActions';
import { useNotificationSeenTracker } from './useNotificationSeenTracker';
import {
  emptyNotificationDrawerSelection,
  notificationSelectionCount,
  selectAllMatchingNotifications,
  selectedVisibleNotificationIds,
  updateVisibleNotificationSelection,
} from './notificationDrawerSelection';
import { initialNotificationFilter, type NotificationReasonDraft, type UserNotification } from './notificationTypes';
import './notificationCenter.css';

type NotificationDrawerTab = 'All' | 'Unread' | 'ActionRequired' | 'Archived';
type InlineActionDraft = { kind: 'approval'; comment: string; obligationId?: string } | { kind: 'reason'; reason: NotificationReasonDraft };

// Desactivado por decisión de producto: abrir o recorrer el drawer no confirma
// lectura. Se conserva el tracker completo para una eventual reactivación; hoy
// la lectura se registra únicamente cuando el usuario abre el detalle.
const AUTO_MARK_VISIBLE_NOTIFICATIONS_AS_READ = false;
const VIRTUALIZE_AFTER_ITEMS = 75;
const ESTIMATED_NOTIFICATION_HEIGHT = 116;

export function NotificationCenterDrawer({ open, onOpenChange, detailId, onDetailChange, unreadCount, actionRequiredCount, archivedCount, registerNavigationGuard }: {
  open: boolean; onOpenChange: (open: boolean) => void; detailId: string | null; onDetailChange: (id: string | null) => void;
  unreadCount: number; actionRequiredCount: number; archivedCount: number;
  registerNavigationGuard?: (handler: (() => Promise<boolean>) | null) => void;
}) {
  const navigate = useNavigate();
  const [filter, setFilter] = useState(initialNotificationFilter);
  const [selection, setSelection] = useState(emptyNotificationDrawerSelection);
  const [manualUnreadIds, setManualUnreadIds] = useState<Set<string>>(() => new Set());
  const [optimisticReadIds, setOptimisticReadIds] = useState<Set<string>>(() => new Set());
  const [optimisticHiddenIds, setOptimisticHiddenIds] = useState<Set<string>>(() => new Set());
  const scrollArea = useRef<HTMLDivElement>(null);
  const [scrollRoot, setScrollRoot] = useState<HTMLDivElement | null>(null);
  const bindScrollArea = useCallback((node: HTMLDivElement | null) => {
    scrollArea.current = node;
    setScrollRoot(node);
  }, []);
  const loadMoreTrigger = useRef<HTMLDivElement>(null);
  const scrollPosition = useRef(0);
  const query = useNotificationPanel(filter, open && !detailId);
  const actions = useNotificationActions();
  const [expandedActionId, setExpandedActionId] = useState<string | null>(null);
  const [actionDrafts, setActionDrafts] = useState<Record<string, InlineActionDraft>>({});
  const draftNotices = useRef(new Map<string, UserNotification>());
  const actionGuard = useUnsavedChangesGuard(
    Object.keys(actionDrafts).length > 0,
    actions.busy,
    { blockSearchChanges: true, blockStateChanges: true, preventExitWhileSaving: true },
  );
  const actionGuardRef = useRef(actionGuard);
  actionGuardRef.current = actionGuard;
  const closeGuard = useRef<(() => Promise<boolean>) | null>(null);
  const registerClose = useCallback((handler: (() => Promise<boolean>) | null) => { closeGuard.current = handler; registerNavigationGuard?.(handler); }, [registerNavigationGuard]);
  const clearActionDrafts = useCallback(() => {
    draftNotices.current.clear();
    setActionDrafts({});
    setExpandedActionId(null);
  }, []);
  const confirmActionDiscard = useCallback(async () => {
    const confirmed = await actionGuardRef.current.confirmDiscard();
    if (confirmed) {
      actionGuardRef.current.markSaved();
      clearActionDrafts();
    }
    return confirmed;
  }, [clearActionDrafts]);
  const wasOpen = useRef(false);
  useEffect(() => {
    const opened = open && !wasOpen.current;
    const closed = !open && wasOpen.current;
    wasOpen.current = open;
    if (opened || closed) {
      setManualUnreadIds(new Set());
      setOptimisticReadIds(new Set());
      setOptimisticHiddenIds(new Set());
      clearActionDrafts();
    }
  }, [clearActionDrafts, open]);
  useEffect(() => {
    if (!open || detailId) return;
    registerClose(confirmActionDiscard);
    return () => {
      if (closeGuard.current === confirmActionDiscard) registerClose(null);
    };
  }, [confirmActionDiscard, detailId, open, registerClose]);
  const queriedRows = query.isError ? [] : query.data?.pages.flatMap(page => page.items) ?? [];
  // El servidor es la autoridad para determinar la elegibilidad actual. Este
  // filtro defensivo evita mostrar falsos positivos si un proxy o una API
  // desactualizada ignoran temporalmente el parámetro requiresAction.
  const retainedDraftRows = [...draftNotices.current.values()].filter(row => actionDrafts[row.id]
    && !queriedRows.some(current => current.id === row.id));
  const availableRows = [...queriedRows, ...retainedDraftRows];
  const rows = filter.requiresAction ? availableRows.filter(row => row.requiresAction || actionDrafts[row.id]) : availableRows;
  const displayedRows = rows
    .filter(row => !optimisticHiddenIds.has(row.id))
    .map(row => optimisticReadIds.has(row.id) ? { ...row, isRead: true } : row);
  const shouldVirtualize = displayedRows.length > VIRTUALIZE_AFTER_ITEMS;
  const rowVirtualizer = useVirtualizer({
    count: shouldVirtualize ? displayedRows.length : 0,
    getScrollElement: () => scrollRoot,
    estimateSize: () => ESTIMATED_NOTIFICATION_HEIGHT,
    overscan: 6,
    getItemKey: index => displayedRows[index]?.id ?? index,
  });
  const visibleRowIds = displayedRows.map(row => row.id);
  const selectedVisibleIds = selectedVisibleNotificationIds(selection, visibleRowIds);
  const selectedRows = displayedRows.filter(row => selectedVisibleIds.includes(row.id));
  const matchingTotal = query.data?.pages[0]?.total ?? displayedRows.length;
  const selectedCount = notificationSelectionCount(selection, matchingTotal);
  const hasSelected = selectedCount > 0;
  const allSelectedAreRead = hasSelected && (selection.mode === 'allMatching'
    ? selection.filter.read === 'Read'
    : selectedRows.length === selection.ids.length && selectedRows.every(row => row.isRead));
  const activeTab: NotificationDrawerTab = filter.archived ? 'Archived' : filter.requiresAction ? 'ActionRequired' : filter.read === 'Unread' ? 'Unread' : 'All';
  const hasFilters = !!filter.search || filter.read !== 'All' || filter.archived || filter.requiresAction;
  const showSeen = useCallback((ids: readonly string[]) => {
    setOptimisticReadIds(current => {
      const next = new Set(current); ids.forEach(id => next.add(id)); return next;
    });
  }, []);
  const rejectSeen = useCallback((ids: readonly string[]) => {
    setOptimisticReadIds(current => {
      const next = new Set(current); ids.forEach(id => next.delete(id)); return next;
    });
  }, []);
  const confirmSeen = useCallback((ids: readonly string[]) => {
    // El cache ya fue actualizado por el tracker. Recién entonces se puede
    // retirar el respaldo optimista sin que el punto reaparezca al reabrir.
    setOptimisticReadIds(current => {
      const next = new Set(current); ids.forEach(id => next.delete(id)); return next;
    });
  }, []);
  useNotificationSeenTracker({
    enabled: AUTO_MARK_VISIBLE_NOTIFICATIONS_AS_READ
      && open && !detailId && !query.isPending && !query.isError && !actions.busy,
    sessionActive: open,
    root: scrollRoot,
    unreadIds: rows.filter(row => !row.isRead).map(row => row.id),
    excludedIds: [...manualUnreadIds],
    onSeen: showSeen,
    onSeenConfirmed: confirmSeen,
    onSeenRejected: rejectSeen,
  });
  useLayoutEffect(() => { if (!detailId && scrollArea.current) scrollArea.current.scrollTop = scrollPosition.current; }, [detailId, query.data, open]);
  useEffect(() => {
    const root = scrollArea.current;
    const trigger = loadMoreTrigger.current;
    if (!open || detailId || !root || !trigger || !query.hasNextPage || query.isFetchingNextPage || typeof IntersectionObserver === 'undefined') return;
    const observer = new IntersectionObserver(entries => {
      if (entries[0]?.isIntersecting) void query.fetchNextPage();
    }, { root, rootMargin: '180px 0px' });
    observer.observe(trigger);
    return () => observer.disconnect();
  }, [detailId, open, query.fetchNextPage, query.hasNextPage, query.isFetchingNextPage, rows.length]);
  function clearSelection() { setSelection(emptyNotificationDrawerSelection()); }
  function changeFilter(value: typeof filter) { scrollPosition.current = 0; setFilter(value); setOptimisticHiddenIds(new Set()); clearSelection(); }
  function runBulkSelection(action: Parameters<typeof actions.bulk>[0]) {
    return selection.mode === 'allMatching'
      ? actions.bulkSelection(action, selection.filter, selection.excludedIds)
      : actions.bulk(action, selection.ids);
  }
  async function markAllAsRead() {
    if (actions.busy || filter.archived || unreadCount <= 0) return;
    const targetIds = displayedRows.filter(row => !row.isRead).map(row => row.id);
    if (targetIds.length > 0) {
      setOptimisticReadIds(current => {
        const next = new Set(current);
        targetIds.forEach(id => next.add(id));
        return next;
      });
      setManualUnreadIds(current => {
        const next = new Set(current);
        targetIds.forEach(id => next.delete(id));
        return next;
      });
    }
    const ok = await actions.bulkSelection('Read', { ...filter, read: 'Unread', archived: false }, []);
    if (ok) {
      clearSelection();
    } else if (targetIds.length > 0) {
      setOptimisticReadIds(current => {
        const next = new Set(current);
        targetIds.forEach(id => next.delete(id));
        return next;
      });
    }
  }
  async function toggleRead(id: string, currentlyRead: boolean) {
    if (currentlyRead) {
      setManualUnreadIds(current => new Set(current).add(id));
      setOptimisticReadIds(current => { const next = new Set(current); next.delete(id); return next; });
    } else {
      setManualUnreadIds(current => { const next = new Set(current); next.delete(id); return next; });
      setOptimisticReadIds(current => new Set(current).add(id));
    }
    const saved = await actions.state(id, !currentlyRead, false);
    if (!saved) {
      if (currentlyRead) {
        setManualUnreadIds(current => { const next = new Set(current); next.delete(id); return next; });
      } else {
        setOptimisticReadIds(current => { const next = new Set(current); next.delete(id); return next; });
      }
    }
  }
  async function close() { if (!closeGuard.current || await closeGuard.current()) onOpenChange(false); }
  async function openNotification(id: string) {
    if (await confirmActionDiscard()) onDetailChange(id);
  }
  function changeActionDraft(notice: UserNotification, draft: InlineActionDraft | null) {
    if (draft) draftNotices.current.set(notice.id, notice);
    else draftNotices.current.delete(notice.id);
    setActionDrafts(current => {
      const next = { ...current };
      if (draft) next[notice.id] = draft;
      else delete next[notice.id];
      return next;
    });
  }
  function finishAction(notice: UserNotification) {
    changeActionDraft(notice, null);
    setExpandedActionId(current => current === notice.id ? null : current);
  }
  async function decideApproval(notice: UserNotification, approve: boolean, target?: ApprovalDecisionTarget) {
    const draft = actionDrafts[notice.id];
    const comment = draft?.kind === 'approval' ? draft.comment : '';
    if (await (approve ? actions.approve(notice, comment, target) : actions.reject(notice, comment, target))) finishAction(notice);
  }
  async function registerReason(notice: UserNotification, draft: NotificationReasonDraft) {
    if (await actions.registerReason(notice, draft)) finishAction(notice);
  }
  const renderNotificationItem = (row: UserNotification) => {
    const draft = actionDrafts[row.id];
    const onOpen = () => void openNotification(row.id);
    const onRead = () => void toggleRead(row.id, row.isRead);
    const onArchive = () => void (async () => {
      if (draft && !(await confirmActionDiscard())) return;
      setOptimisticHiddenIds(current => new Set(current).add(row.id));
      const saved = await actions.state(row.id, !row.isArchived, true);
      if (!saved) {
        setOptimisticHiddenIds(current => { const next = new Set(current); next.delete(row.id); return next; });
      }
    })();
    const onNavigateResource = (target: Parameters<NonNullable<ComponentProps<typeof NotificationListItem>['onNavigateResource']>>[0]) => {
      void confirmActionDiscard().then(accepted => {
        if (accepted) navigate(target.to, { state: target.state, replace: false });
      });
    };
    const onExpandedChange = (expanded: boolean) => setExpandedActionId(current => expanded ? row.id : current === row.id ? null : current);
    if (row.kind === 'AccessReasonPending') {
      return <NotificationReasonListItem notice={row} busy={actions.busy} expanded={expandedActionId === row.id}
        draft={draft?.kind === 'reason' ? draft.reason : null} onExpandedChange={onExpandedChange}
        onDraftChange={reason => changeActionDraft(row, reason ? { kind: 'reason', reason } : null)}
        onRegister={(notice, reason) => void registerReason(notice, reason)}
        onOpen={onOpen} onRead={onRead} onArchive={onArchive} onNavigateResource={onNavigateResource} />;
    }
    if (row.kind === 'ApprovalPending' || draft?.kind === 'approval') {
      const comment = draft?.kind === 'approval' ? draft.comment : '';
      const obligationId = draft?.kind === 'approval' ? draft.obligationId : undefined;
      return <NotificationApprovalListItem
        notice={row}
        expanded={expandedActionId === row.id}
        comment={comment}
        obligationId={obligationId}
        busy={actions.busy}
        onExpandedChange={onExpandedChange}
        onCommentChange={value => changeActionDraft(row, value || obligationId ? { kind: 'approval', comment: value, obligationId } : null)}
        onObligationChange={id => changeActionDraft(row, id || comment ? { kind: 'approval', comment, obligationId: id } : null)}
        onDecide={(notice, approve, target) => void decideApproval(notice, approve, target)}
        onOpen={onOpen}
        onRead={onRead}
        onArchive={onArchive}
        onNavigateResource={onNavigateResource}
      />;
    }
    return <NotificationListItem notice={row} busy={actions.busy} onOpen={onOpen} onRead={onRead}
      onNavigateResource={onNavigateResource} onArchive={onArchive} />;
  };
  const listContent = <div className="flex min-h-0 flex-1 flex-col">
    <div ref={bindScrollArea} className="flex-1 min-h-0 overflow-y-auto sataxis-custom-scrollbar " onScroll={event => {
      const element = event.currentTarget;
      scrollPosition.current = element.scrollTop;
      if (element.scrollHeight - element.scrollTop - element.clientHeight < 180 && query.hasNextPage && !query.isFetchingNextPage) void query.fetchNextPage();
    }}>
      {query.isPending && <div className="flex h-full min-h-48 items-center justify-center p-6" role="status">
        <div className="flex flex-col items-center gap-2 text-secondary-color">
          <Loader2 className="size-6 animate-spin" aria-hidden="true" />
          <span className="text-sm">Cargando...</span>
        </div>
      </div>}
      {query.isError && <div className="flex h-full min-h-48 items-center justify-center p-6 text-center">
        <div className="flex max-w-xs flex-col items-center gap-2">
          <CircleAlert className="size-8 pb-1 text-placeholder-color" aria-hidden="true" />
          <p className="text-sm font-medium text-primary-color" role="alert">No se pudieron cargar las notificaciones.</p>
          <p className="text-xs text-secondary-color">Comprueba la conexión y vuelve a intentarlo.</p>
          <Button variant="ghost" className={'text-primary-color'} size="sm" onClick={() => void query.refetch()}>Reintentar</Button>
        </div>
      </div>}
      {!query.isPending && !query.isError && !displayedRows.length && <div className="flex h-full min-h-48 items-center justify-center p-6 text-center">
        <div className="flex max-w-xs flex-col items-center gap-2 text-secondary-color">
          <Inbox className="size-6 text-placeholder-color" aria-hidden="true" />
          <p className="m-0 text-sm">{hasFilters ? 'No hay nada que mostrar.' : 'Tu bandeja está vacía.'}</p>
        </div>
      </div>}
      {!!displayedRows.length && (shouldVirtualize
        ? <div role="list" aria-label="Lista de notificaciones" data-virtualized="true" className="relative w-full"
          style={{ height: `${rowVirtualizer.getTotalSize() + 24}px` }}>
          {rowVirtualizer.getVirtualItems().map(virtualRow => {
            const row = displayedRows[virtualRow.index];
            if (!row) return null;
            return <div key={row.id} data-index={virtualRow.index} ref={rowVirtualizer.measureElement}
              className="absolute left-0 top-0 w-full px-3 pb-2"
              style={{ transform: `translateY(${virtualRow.start + 12}px)` }}>
              {renderNotificationItem(row)}
              {virtualRow.index < displayedRows.length - 1 && <div className="mx-2 mt-2 h-px bg-[var(--border-soft)]" aria-hidden="true" />}
            </div>;
          })}
        </div>
        : <div role="list" aria-label="Lista de notificaciones" className="flex flex-col gap-2 p-3">
          {displayedRows.map((row, index) => <Fragment key={row.id}>
            {renderNotificationItem(row)}
            {index < displayedRows.length - 1 && <div className="mx-2 h-px bg-[var(--border-soft)]" aria-hidden="true" />}
          </Fragment>)}
        </div>)}
      {query.hasNextPage && <div ref={loadMoreTrigger} className="flex min-h-8 items-center justify-center px-3 py-2" role={query.isFetchingNextPage ? 'status' : undefined}>
        {query.isFetchingNextPage && <Loader2 className="size-4 animate-spin text-secondary-color" aria-label="Cargando más" />}
      </div>}
    </div>
  </div>;

  return <Drawer open={open} swipeDirection="right" onOpenChange={value => { if (value) onOpenChange(true); else void close(); }}>
    <DrawerContent style={{ width: '38rem', maxWidth: '96vw' }} className="m-2 flex flex-col overflow-hidden rounded-2xl border border-soft  p-0 outline-none">
      {!detailId && <header className="flex items-start justify-between px-4 pb-0 pt-4">
        <div className="flex min-w-0 flex-col">
          <Title size="lg">Notificaciones</Title>
        </div>
        <div className="flex items-center gap-1">
          <TooltipIconButton tooltipText="Cerrar notificaciones" onClick={() => void close()} className="!size-8 !p-0">
            <X className="size-4" />
          </TooltipIconButton>
        </div>
      </header>}
      {detailId ? <NotificationDetail key={detailId} id={detailId} registerClose={registerClose} onClose={() => onDetailChange(null)} onDismiss={() => onOpenChange(false)} /> : <TableSelectionProvider<UserNotification>
        items={displayedRows}
        getItemId={row => row.id}
        enabled
        selectedIds={selectedVisibleIds}
        onSelectedIdsChange={ids => setSelection(current => updateVisibleNotificationSelection(
          current,
          visibleRowIds,
          ids.map(String),
        ))}
        selectionBehavior="accumulative"
      >
        <Tabs<NotificationDrawerTab> value={activeTab}
          onValueChange={tab => changeFilter(tab === 'Archived'
            ? { ...filter, read: 'All', archived: true, requiresAction: false }
            : tab === 'ActionRequired'
              ? { ...filter, read: 'All', archived: false, requiresAction: true }
              : { ...filter, read: tab, archived: false, requiresAction: false })}
          ariaLabel="Bandeja de notificaciones"
          headerClassName="mb-0 px-4"
          contentClassName="overflow-hidden"
          headerRightSlot={!filter.archived && unreadCount > 0 ? (
            <button
              type="button"
              disabled={actions.busy}
              onClick={() => void markAllAsRead()}
              className="whitespace-nowrap rounded-md px-1.5 py-1 text-xs font-medium text-secondary-color transition-colors hover:text-primary-color disabled:pointer-events-none disabled:opacity-50"
            >
              Marcar todo como leído
            </button>
          ) : undefined}
        >
          <Tab name="All" label="Todo" contentLayout="edge-to-edge">{listContent}</Tab>
          <Tab name="Unread" label="Sin leer" count={unreadCount} contentLayout="edge-to-edge">{listContent}</Tab>
          <Tab name="ActionRequired" label="Pendientes" count={actionRequiredCount} countTone="accent" contentLayout="edge-to-edge">{listContent}</Tab>
          <Tab name="Archived" label="Archivados" count={archivedCount} contentLayout="edge-to-edge">{listContent}</Tab>
        </Tabs>
        <div className="flex flex-wrap items-center justify-between gap-2 border-t border-soft px-4 py-3">
          <div className="flex min-w-0 flex-wrap items-center gap-1.5">
            {actions.pending ? (
              <Button
                variant="ghost"
                size="sm"
                disabled={actions.busy}
                onClick={() => {
                  void actions.resumePending().then(ok => {
                    if (ok) clearSelection();
                  });
                }}
                className="text-primary-color"
              >
                Reanudar operación
              </Button>
            ) : hasSelected ? <>
                <Button
                  variant="ghost"
                  size="sm"
                  disabled={actions.busy}
                  onClick={() => {
                    const targetIds = [...selectedVisibleIds];
                    setOptimisticHiddenIds(current => {
                      const next = new Set(current);
                      targetIds.forEach(id => next.add(id));
                      return next;
                    });
                    clearSelection();
                    void runBulkSelection(filter.archived ? 'Restore' : 'Archive').then(ok => {
                      if (!ok) {
                        setOptimisticHiddenIds(current => {
                          const next = new Set(current);
                          targetIds.forEach(id => next.delete(id));
                          return next;
                        });
                      }
                    });
                  }}
                  className="gap-1.5 text-primary-color"
                >
                  {filter.archived ? <ArchiveRestore className="size-4" /> : <Archive className="size-4" />}
                  {filter.archived ? 'Recuperar' : 'Archivar'}
                </Button>
                <Button
                  variant="ghost"
                  size="sm"
                  disabled={actions.busy}
                  onClick={() => {
                    const actionType = allSelectedAreRead ? 'Unread' : 'Read';
                    const targetIds = [...selectedVisibleIds];
                    if (actionType === 'Unread') {
                      setManualUnreadIds(current => {
                        const next = new Set(current);
                        targetIds.forEach(id => next.add(id));
                        return next;
                      });
                      setOptimisticReadIds(current => {
                        const next = new Set(current);
                        targetIds.forEach(id => next.delete(id));
                        return next;
                      });
                    } else {
                      setOptimisticReadIds(current => {
                        const next = new Set(current);
                        targetIds.forEach(id => next.add(id));
                        return next;
                      });
                      setManualUnreadIds(current => {
                        const next = new Set(current);
                        targetIds.forEach(id => next.delete(id));
                        return next;
                      });
                    }
                    void runBulkSelection(actionType).then(ok => {
                      if (ok) {
                        clearSelection();
                      } else {
                        if (actionType === 'Unread') {
                          setManualUnreadIds(current => {
                            const next = new Set(current);
                            targetIds.forEach(id => next.delete(id));
                            return next;
                          });
                        } else {
                          setOptimisticReadIds(current => {
                            const next = new Set(current);
                            targetIds.forEach(id => next.delete(id));
                            return next;
                          });
                        }
                      }
                    });
                  }}
                  className="gap-1.5 text-primary-color"
                >
                  {allSelectedAreRead ? <Mail className="size-4" /> : <MailOpen className="size-4" />}
                  {allSelectedAreRead ? 'Marcar no leído' : 'Marcar leído'}
                </Button>
                <Button
                  variant="ghost"
                  size="xs"
                  onClick={() => {
                    if (selection.mode === 'allMatching' || selectedCount >= matchingTotal) clearSelection();
                    else setSelection(selectAllMatchingNotifications(filter));
                  }}
                  className="ml-1 text-secondary-color hover:text-primary-color"
                >
                  {selection.mode === 'allMatching' || selectedCount >= matchingTotal
                    ? `Deseleccionar (${selectedCount})`
                    : `Seleccionar todo (${matchingTotal})`}
                </Button>
            </> : null}
          </div>
          <Link
            to="/notifications"
            replace={false}
            className="ml-auto flex shrink-0 items-center gap-2 text-sm font-medium text-primary-color no-underline hover:underline"
          >
            Ver historial completo
            <ArrowUpRight className="size-4" aria-hidden="true" />
          </Link>
        </div>
      </TableSelectionProvider>}
    </DrawerContent>
  </Drawer>;
}
