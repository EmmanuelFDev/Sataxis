import type { GridColDef } from '@mui/x-data-grid';
import { Archive, ArchiveRestore, Mail, MailOpen } from 'lucide-react';
import { ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { UserNotification } from './notificationTypes';
import { notificationDisplayTitle, notificationKindLabel, showsNotificationOperation } from './notificationPresentation';
import { NotificationSeverity } from './NotificationSeverity';
import { NotificationOutcomeState } from './NotificationOutcomeState';
import { ExpandableText } from '@/shared/ui/ExpandableContent/ExpandableContent';
import { NotificationEventInformation } from './NotificationEventInformation';
import { NotificationProcessSummary } from './NotificationProcessSummary';
import { notificationResourceNavigation } from './notificationResourceNavigation';

interface NotificationHistoryColumnsOptions {
  sort: ColumnSort | null;
  onSort: (field: string) => void;
  busy: boolean;
  onView: (notice: UserNotification) => void;
  onToggleRead: (notice: UserNotification) => void;
  onToggleArchive: (notice: UserNotification) => void;
  onNavigateResource: (target: NonNullable<ReturnType<typeof notificationResourceNavigation>>) => void;
}

const sortableHeader = (
  label: string,
  field: string,
  options: NotificationHistoryColumnsOptions,
) => <SortableColumnButton label={label} field={field} sort={options.sort} onSort={options.onSort} />;

export function createNotificationHistoryColumns(
  options: NotificationHistoryColumnsOptions,
): GridColDef<UserNotification>[] {
  return [
    {
      field: 'title',
      headerName: 'Notificación',
      renderHeader: () => sortableHeader('Notificación', 'title', options),
      minWidth: 300,
      flex: 1.6,
      renderCell: ({ row }) => (
        <CellTextStack
          primary={<span className="inline-flex min-w-0 items-center gap-2">
            <ExpandableText text={notificationDisplayTitle(row)} maxLines={3} label="título del evento" />
            {!row.isRead && <span className="size-2 shrink-0 rounded-full bg-blue-500" aria-label="No leído" title="No leído" />}
          </span>}
          secondary={row.processSummary
            ? <NotificationProcessSummary summary={row.processSummary} resource={row.event?.resource}
                resourceKind={row.event?.primaryResource?.kind}
                target={row.event?.primaryResource ? notificationResourceNavigation(row.event.primaryResource) : null}
                onNavigate={options.onNavigateResource} maxLines={3} label="resumen del evento" />
            : row.event
              ? <NotificationEventInformation event={row.event} compact title={notificationDisplayTitle(row)}
                  maxCollapsedLines={3} showOperation={showsNotificationOperation(row.kind)}
                  showOutcome={!row.state && row.kind !== 'ApprovalPending'} onNavigate={options.onNavigateResource} />
              : <span>Información del evento no disponible.</span>}
          wrap
          className="py-2"
          secondaryClassName={row.event
            ? '!whitespace-normal !overflow-visible text-xs font-normal leading-relaxed text-secondary-color'
            : '!whitespace-normal line-clamp-2 text-xs font-normal leading-relaxed text-secondary-color'}
          primaryClassName="text-sm font-semibold leading-snug text-primary-color"
        />
      ),
    },
    {
      field: 'date',
      headerName: 'Fecha del evento',
      flex: 0,
      width: 180,
      minWidth: 180,

      renderHeader: () => sortableHeader('Fecha del evento', 'date', options),
      renderCell: ({ row }) => <TableDateCell value={row.occurredAt} fallback="-" />,
    },
    {
      field: 'kind',
      headerName: 'Tipo',
      minWidth: 130,
      width: 140,
      sortable: false,
      renderCell: ({ row }) => <span className="truncate text-sm text-secondary-color">{notificationKindLabel(row.kind)}</span>,
    },
    {
      field: 'state',
      headerName: 'Resultado / seguimiento',
      sortable: false,
      minWidth: 165,
      width: 180,
      renderCell: ({ row }) => <NotificationOutcomeState notice={row} />,
    },
    {
      field: 'severity',
      headerName: 'Severidad',
      renderHeader: () => sortableHeader('Severidad', 'severity', options),
      minWidth: 100,
      flex: 0,
      maxWidth: 115,
      renderCell: ({ row }) => <NotificationSeverity value={row.severity} minimal />,
    },
    {
      field: 'actions',
      headerName: '',
      width: 64,
      minWidth: 64,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      renderCell: ({ row }) => (
        <TableButtonDropdown
          headerMode="none"
          buttons={[
            <ViewDetailButton
              key="detail"
              label="Ver detalle"
              onClick={() => options.onView(row)}
            />,
            <DropdownListItem
              key="read"
              icon={row.isRead ? <Mail className="size-4" /> : <MailOpen className="size-4" />}
              label={row.isRead ? 'Marcar como no leída' : 'Marcar como leída'}
              isDisabled={options.busy}
              onClick={() => options.onToggleRead(row)}
            />,
            <DropdownListItem
              key="archive"
              icon={row.isArchived ? <ArchiveRestore className="size-4" /> : <Archive className="size-4" />}
              label={row.isArchived ? 'Recuperar' : 'Archivar'}
              isDisabled={options.busy}
              onClick={() => options.onToggleArchive(row)}
            />,
          ]}
        />
      ),
    },
  ];
}
