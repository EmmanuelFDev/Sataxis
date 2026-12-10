import { useEffect, useMemo, useState } from 'react';
import { Archive, ArchiveRestore, Bell, Gauge, ListChecks, Mail, MailOpen, Tags } from 'lucide-react';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { RememberedViewStateScope, useRememberedViewState } from '@/shared/hooks/useRememberedViewState';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { useNotificationCenter } from './NotificationCenterProvider';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import { NotificationDetail } from './NotificationDetail';
import { createNotificationHistoryColumns } from './notificationHistoryColumns';
import { notificationDisplayTitle, notificationKindLabel } from './notificationPresentation';
import { notificationSeverityLabel } from './NotificationSeverity';
import type { NotificationKind, NotificationReadFilter, NotificationSeverity, UserNotification } from './notificationTypes';
import { notificationKinds } from './notificationTypes';
import { useNotificationActions } from './useNotificationActions';
import { useNotificationDetail, useNotificationHistory } from './useNotifications';
import './notificationCenter.css';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { useNavigate } from 'react-router-dom';

type NotificationHistoryTab = 'inbox' | 'archived';

const READ_FILTER_OPTIONS = [
  { value: 'All', label: 'Todos' },
  { value: 'Unread', label: 'Sin leer' },
  { value: 'Read', label: 'Leídos' },
] as const;

const NOTIFICATION_KIND_OPTIONS: readonly { value: NotificationKind; label: string }[] =
  notificationKinds.map(value => ({ value, label: notificationKindLabel(value) }));

const NOTIFICATION_SEVERITY_OPTIONS: readonly { value: NotificationSeverity; label: string }[] = [
  'Information', 'Attention', 'Success', 'Warning', 'Error',
].map(value => ({ value: value as NotificationSeverity, label: notificationSeverityLabel(value) }));

const DEFAULT_NOTIFICATION_SORT: ColumnSort = { field: 'date', direction: 'desc' };

function NotificationHistoryCatalog({ archived, initialPageSize }: { archived: boolean; initialPageSize: number }) {
  const navigate = useNavigate();
  const viewStateScope = archived ? 'notifications:archived' : 'notifications:inbox';
  const [search, setSearch] = useRememberedViewState(`${viewStateScope}:search`, '');
  const [readFilter, setReadFilter] = useRememberedViewState<NotificationReadFilter>(`${viewStateScope}:read`, 'All');
  const [kindFilter, setKindFilter] = useRememberedViewState<NotificationKind | ''>(`${viewStateScope}:kind`, '');
  const [severityFilter, setSeverityFilter] = useRememberedViewState<NotificationSeverity | ''>(`${viewStateScope}:severity`, '');
  const [requiresAction, setRequiresAction] = useRememberedViewState(`${viewStateScope}:requires-action`, false);
  const [page, setPage] = useRememberedViewState(`${viewStateScope}:page`, 1);
  const [pageSize, setPageSize] = useRememberedViewState(`${viewStateScope}:page-size`, initialPageSize);
  const [sort, setSort] = useRememberedViewState<ColumnSort | null>(`${viewStateScope}:sort`, DEFAULT_NOTIFICATION_SORT);
  const [selectedIds, setSelectedIds] = useRememberedViewState<(string | number)[]>(`${viewStateScope}:selection`, []);
  const [selectedReadState, setSelectedReadState] = useRememberedViewState<Map<string, boolean>>(
    `${viewStateScope}:selection-read-state`,
    () => new Map(),
  );
  const modal = useModalManager<UserNotification>();
  const center = useNotificationCenter();
  const selectedDetail = useNotificationDetail(center.historyDetailId);
  const actions = useNotificationActions();
  const filter = useMemo(() => ({ search, read: readFilter, kind: kindFilter, severity: severityFilter, archived, requiresAction }),
    [archived, kindFilter, readFilter, requiresAction, search, severityFilter]);
  const query = useNotificationHistory({
    ...filter,
    page,
    pageSize,
    sortBy: sort?.field ?? 'date',
    sortDir: sort?.direction ?? 'desc',
  });
  const rows = query.isError ? [] : query.data?.items ?? [];
  const total = query.data?.total ?? 0;
  // La entrada del router conserva el detalle al abrir un recurso y volver.
  // La ficha conserva la presentación del catálogo; las salidas pasan por la
  // guarda de navegación real antes de desmontar el comentario sin guardar.
  const manager: typeof modal = {
    ...modal,
    selectedId: center.historyDetailId,
    selectedItem: selectedDetail.data?.notification ?? rows.find(row => row.id === center.historyDetailId) ?? null,
    activeContent: center.historyDetailId ? 'view' : 'none',
    isOpen: center.historyDetailId !== null,
    isViewing: center.historyDetailId !== null,
    openView: async row => { center.openHistoryDetail(row.id); return true; },
    openViewById: async id => { center.openHistoryDetail(String(id)); return true; },
    closeModal: async () => { center.closeHistoryDetail(); return true; },
  };

  useEffect(() => {
    const visibleReadState = new Map(rows.map(row => [row.id, row.isRead] as const));
    const selectedKeys = new Set(selectedIds.map(String));
    setSelectedReadState(current => {
      let changed = current.size !== selectedKeys.size;
      const next = new Map<string, boolean>();
      selectedKeys.forEach(id => {
        const read = visibleReadState.get(id) ?? current.get(id);
        if (read === undefined) return;
        next.set(id, read);
        if (current.get(id) !== read) changed = true;
      });
      return changed ? next : current;
    });
  }, [rows, selectedIds, setSelectedReadState]);

  const changeSort = (field: string) => {
    setSort(current => {
      if (current?.field !== field) return { field, direction: 'asc' };
      return current.direction === 'asc' ? { field, direction: 'desc' } : null;
    });
    setPage(1);
  };

  const columns = useMemo(() => createNotificationHistoryColumns({
    sort,
    onSort: changeSort,
    busy: actions.busy,
    onView: notice => { void manager.openView(notice); },
    onToggleRead: notice => { void actions.state(notice.id, !notice.isRead, false); },
    onToggleArchive: notice => { void actions.state(notice.id, !notice.isArchived, true); },
    onNavigateResource: target => navigate(target.to, { state: target.state }),
  }), [actions.busy, manager.openView, navigate, sort]);

  const rememberSelection = (ids: (string | number)[]) => {
    const visibleReadState = new Map(rows.map(row => [row.id, row.isRead] as const));
    setSelectedReadState(current => {
      const next = new Map<string, boolean>();
      ids.map(String).forEach(id => {
        const read = visibleReadState.get(id) ?? current.get(id);
        if (read !== undefined) next.set(id, read);
      });
      return next;
    });
    setSelectedIds(ids);
  };
  const clearSelection = () => {
    setSelectedIds([]);
    setSelectedReadState(new Map());
  };
  const bulkActions = useMemo<SelectionActionOption[]>(() => {
    const selectedNotificationIds = selectedIds.map(String);

    const selectedReadStates = selectedNotificationIds.map(id => selectedReadState.get(id));
    const selectionStateIsKnown = selectedReadStates.length === selectedNotificationIds.length
      && selectedReadStates.every((state): state is boolean => state !== undefined);
    const allSelectedAreRead = selectionStateIsKnown && selectedReadStates.every(Boolean);
    const allSelectedAreUnread = selectionStateIsKnown && selectedReadStates.every(state => !state);
    const readToggleAction: SelectionActionOption[] = allSelectedAreRead
      ? [{
        id: 'mark-unread',
        label: 'Marcar como no leída',
        icon: <Mail className="size-4" />,
        minSelections: 1,
        disabled: actions.busy,
        onClick: () => {
          void actions.bulk('Unread', selectedNotificationIds)
            .then(completed => { if (completed) clearSelection(); });
        },
      }]
      : allSelectedAreUnread
        ? [{
          id: 'mark-read',
          label: 'Marcar como leída',
          icon: <MailOpen className="size-4" />,
          minSelections: 1,
          disabled: actions.busy,
          onClick: () => {
            void actions.bulk('Read', selectedNotificationIds)
              .then(completed => { if (completed) clearSelection(); });
          },
        }]
        : [];

    return [
      ...readToggleAction,
      {
        id: archived ? 'restore' : 'archive',
        label: archived ? 'Recuperar selección' : 'Archivar selección',
        icon: archived ? <ArchiveRestore className="size-4" /> : <Archive className="size-4" />,
        minSelections: 1,
        disabled: actions.busy || selectedNotificationIds.length === 0,
        onClick: () => {
          void actions.bulk(archived ? 'Restore' : 'Archive', selectedNotificationIds)
            .then(completed => { if (completed) clearSelection(); });
        },
      },
    ];
  }, [actions.busy, archived, selectedIds, selectedReadState]);

  const clearFilters = () => {
    setSearch('');
    setReadFilter('All');
    setKindFilter('');
    setSeverityFilter('');
    setRequiresAction(false);
    setPage(1);
    clearSelection();
  };

  const tableFilters: TableFilterDefinition[] = [{
    kind: 'single-select',
    id: 'notification-kind',
    label: 'Tipo',
    icon: <Tags />,
    value: kindFilter,
    emptyValue: '',
    options: NOTIFICATION_KIND_OPTIONS,
    onValueChange: value => {
      setKindFilter(value as NotificationKind | '');
      setPage(1);
      clearSelection();
    },
  }, {
    kind: 'single-select',
    id: 'notification-severity',
    label: 'Severidad del evento',
    icon: <Gauge />,
    value: severityFilter,
    emptyValue: '',
    options: NOTIFICATION_SEVERITY_OPTIONS,
    onValueChange: value => {
      setSeverityFilter(value as NotificationSeverity | '');
      setPage(1);
      clearSelection();
    },
  }, {
    kind: 'single-select',
    id: 'notification-requires-action',
    label: 'Acción',
    icon: <ListChecks />,
    value: requiresAction ? 'required' : '',
    emptyValue: '',
    options: [{ value: 'required', label: 'Requiere acción' }],
    onValueChange: value => {
      setRequiresAction(value === 'required');
      setPage(1);
      clearSelection();
    },
  }];

  return (
    <div className="flex h-full min-h-0 flex-col">
      <SplitLayout<UserNotification>
        rows={rows}
        columns={columns}
        getRowId={row => row.id}
        getItemTitle={notificationDisplayTitle}
        total={total}
        page={page}
        pageSize={pageSize}
        pageSizeOptions={[10, 20, 50, 100]}
        onPageChange={(nextPage, nextPageSize) => {
          setPage(nextPage);
          setPageSize(nextPageSize);
        }}
        manager={manager}
        layoutMode="drawer"
        drawerWidth="wide"
        loading={query.isPending || query.isPlaceholderData}
        rowHeight="auto"
        animated={false}
        paginationMode="normal"
        showListHeader={false}
        showColumnHeaders
        entitySingular="notificación"
        entityPlural="notificaciones"
        search={search}
        onSearchChange={value => {
          setSearch(value);
          setPage(1);
          clearSelection();
        }}
        searchPlaceholder="Buscar notificación, referencia o contenido..."
        hasActiveFilters={Boolean(search || readFilter !== 'All' || kindFilter || severityFilter || requiresAction)}
        onClearFilters={clearFilters}
        enableMultiSelection
        showSelectionColumn
        selectedBatchIds={selectedIds}
        onSelectedBatchIdsChange={rememberSelection}
        selectionBehavior="accumulative"
        getRowClassName={({ row }) => row.isRead ? '' : 'notification-history--unread'}
        onRowClick={row => { void manager.openView(row); }}
        filterSlot={(
          <div className="flex flex-nowrap items-center gap-2">
            <PillGroup
              maxVisible={3}
              wrap={false}
              groups={{
                id: 'notification-read-status',
                options: READ_FILTER_OPTIONS,
                value: readFilter,
                onChange: value => {
                  setReadFilter(value as NotificationReadFilter);
                  setPage(1);
                  clearSelection();
                },
              }}
            />
            <TableFilters filters={tableFilters} />
          </div>
        )}
        actionsSlot={(
          <div className="flex items-center gap-1.5">
            <ActionContextMenu
              actions={bulkActions}
              selectedIds={selectedIds}
              selectedCount={selectedIds.length}
              onClearSelection={clearSelection}
              showSelectionHeader
              showWhenEmpty={false}
              icon={<ListChecks className="size-4 shrink-0" />}
              title="Acciones múltiples"
              align="end"
              side="bottom"
              confirmationMode="dialog"
              className="dashboard-action-btn"
            />
            <RefreshButton
              onRefresh={() => void query.refetch()}
              loading={query.isFetching && !query.isPending}
            />
          </div>
        )}
        editTitle={manager.selectedItem ? notificationDisplayTitle(manager.selectedItem) : 'Detalle de la notificación'}
        editSlot={() => center.historyDetailId && (
          <NotificationDetail
            key={center.historyDetailId}
            id={center.historyDetailId}
            embedded
            onClose={() => { void manager.closeModal(); }}
          />
        )}
      />
    </div>
  );
}

export function NotificationsPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps) {
  const [activeTab, setActiveTab] = useState<NotificationHistoryTab>('inbox');

  return (
    <RememberedViewStateScope>
      <PageContainer className="flex h-full min-h-0 flex-col gap-2 overflow-hidden">
        <PageHeader
          BorderBottom={false}
          title="Historial de notificaciones"
          description="Consultá tus avisos, revisá su contexto y administrá su estado de lectura o archivo."
          icon={(
            <IconBadge
              icon={<Bell size={20} />}
              textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
              bgColor="bg-[#e4eafd]"
              className="shrink-0 rounded-lg"
            />
          )}
        />

        <Tabs<NotificationHistoryTab>
          value={activeTab}
          onValueChange={setActiveTab}
          ariaLabel="Ubicación de las notificaciones"
          headerClassName="mx-0 mb-0 px-2"
          tabClassName="mb-0"
          contentClassName="flex-1 min-h-0 overflow-hidden pt-2"
        >
          <Tab name="inbox" label="Bandeja">
            <NotificationHistoryCatalog key="inbox" archived={false} initialPageSize={pageSize} />
          </Tab>
          <Tab name="archived" label="Archivados">
            <NotificationHistoryCatalog key="archived" archived initialPageSize={pageSize} />
          </Tab>
        </Tabs>
      </PageContainer>
    </RememberedViewStateScope>
  );
}
