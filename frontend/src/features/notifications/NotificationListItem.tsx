import type { ReactNode } from 'react';
import {
  Archive,
  ArchiveRestore,
  Bell,
  CheckCircle2,
  Eye,
  KeyRound,
  Layers,
  MessageSquareText,
  PlugZap,
  ShieldCheck,
  Unplug,
  UserCheck,
} from 'lucide-react';
// import { ActionMenuPopover } from '@/components/ui/ActionMenuPopover';
// import { Eye, Mail, MailOpen } from 'lucide-react';
import { DrawerListItem } from '@/shared/ui/DrawerListItem';
import { RelativeDateTime } from '@/shared/ui/DateCell';
import { useTableSelectionSelector, useTableSelectionStore } from '@/shared/ui/TableSelection';
import type { UserNotification } from './notificationTypes';
import { notificationDisplayTitle, showsNotificationOperation } from './notificationPresentation';
import { NotificationEventInformation } from './NotificationEventInformation';
import { getCanonicalSeverity } from './NotificationSeverity';
import { hasNotificationFollowUp, historicalNotificationState } from './NotificationOutcomeState';
import { ExpandableText } from '@/shared/ui/ExpandableContent/ExpandableContent';
import { notificationResourceNavigation } from './notificationResourceNavigation';
import { NotificationProcessSummary } from './NotificationProcessSummary';
import { LogicalAccountRequirementQuickAction } from './LogicalAccountRequirementNavigationAction';

export interface NotificationListItemProps {
  inlineAction?: ReactNode;
  headerMeta?: ReactNode;
  subtitle?: ReactNode;
  notice: UserNotification;
  busy: boolean;
  onOpen: () => void;
  onRead: () => void;
  onArchive: () => void;
  onNavigateResource?: (target: NonNullable<ReturnType<typeof notificationResourceNavigation>>) => void;
}

function NotificationKindIcon({ kind }: { kind: string }) {
  const iconClass = 'size-4 text-zinc-600';
  const icon = (() => {
    switch (kind) {
      case 'ApprovalPending': return <UserCheck className={iconClass} />;
      case 'ApprovalResolved': return <CheckCircle2 className={iconClass} />;
      case 'ProcessResult': return <Layers className={iconClass} />;
      case 'ConnectorFailure': return <Unplug className={iconClass} />;
      case 'ConnectorRecovery': return <PlugZap className={iconClass} />;
      case 'AccessExecutionResult': return <KeyRound className={iconClass} />;
      case 'AccessVerificationResult': return <ShieldCheck className={iconClass} />;
      case 'AccessReasonPending': return <MessageSquareText className={iconClass} />;
      default: return <Bell className={iconClass} />;
    }
  })();

  return (
    <span
      aria-hidden="true"
      className="flex size-8 shrink-0 items-center justify-center rounded-lg border border-zinc-200/70 bg-[#f4f4f6]"
    >
      {icon}
    </span>
  );
}

function NotificationSummary({ text, emphasis }: { text: string; emphasis: string[] }) {
  const values = [...new Set(emphasis.map(value => value.trim()).filter(Boolean))]
    .sort((left, right) => right.length - left.length);
  if (values.length === 0) return <>{text}</>;

  const parts: ReactNode[] = [];
  let cursor = 0;
  while (cursor < text.length) {
    const matches = values.map(value => ({ value, index: text.indexOf(value, cursor) }))
      .filter(match => match.index >= 0)
      .sort((left, right) => left.index - right.index || right.value.length - left.value.length);
    const match = matches[0];
    if (!match) {
      parts.push(text.slice(cursor));
      break;
    }
    if (match.index > cursor) parts.push(text.slice(cursor, match.index));
    parts.push(<strong key={`${match.index}-${match.value}`} className="font-semibold text-primary-color">{match.value}</strong>);
    cursor = match.index + match.value.length;
  }
  return <>{parts}</>;
}

export function NotificationListItem({ inlineAction, headerMeta, subtitle, notice, busy, onOpen, onArchive, onNavigateResource }: NotificationListItemProps) {
  const displayTitle = notificationDisplayTitle(notice);
  const processTarget = notice.event?.primaryResource ? notificationResourceNavigation(notice.event.primaryResource) : null;
  const showOperation = showsNotificationOperation(notice.kind);
  const isLogicalAccountRequirement = notice.sourceType === 'LogicalAccountRequirement';
  const canonicalSeverity = getCanonicalSeverity(notice.severity);
  const statusLabel = notice.state ? historicalNotificationState(notice).label
    : (canonicalSeverity === 'Error' ? 'Error' : canonicalSeverity === 'Warning' ? 'Advertencia' : null);
  const selectionStore = useTableSelectionStore<UserNotification>();
  const selected = useTableSelectionSelector<UserNotification, boolean>(snapshot => snapshot.selectedSet.has(notice.id));
  const toggleSelection = (isShift = false) => {
    selectionStore.getSnapshot().toggleSelect(notice.id, { isShift, mode: 'accumulate' });
  };
  return <DrawerListItem
    title={<ExpandableText text={displayTitle} maxLines={3} label="título del evento" />}
    icon={<NotificationKindIcon kind={notice.kind} />}
    unread={!notice.isRead}
    busy={busy}
    headerMeta={headerMeta}
    footer={
      <div className="flex flex-wrap items-center gap-x-2 gap-y-0.5 text-xs text-secondary-color">
        <RelativeDateTime value={notice.occurredAt} compact />
        {statusLabel && (
          <>
            <span className="text-zinc-300" aria-hidden="true">·</span>
            <span aria-label="Resultado de este intento">{statusLabel}</span>
          </>
        )}
        {hasNotificationFollowUp(notice) && <span aria-label="Seguimiento actual">Seguimiento actual: <span>{notice.state?.label}</span></span>}
      </div>
    }
    footerAction={
      <div className="flex items-center gap-1.5 opacity-0 transition-opacity focus-within:opacity-100 group-hover/notice:opacity-100">
        {isLogicalAccountRequirement && notice.requiresAction && !notice.resourceDeleted && notice.resourceId && (
          <LogicalAccountRequirementQuickAction deviationId={notice.resourceId} disabled={busy} />
        )}
        <button
          type="button"
          disabled={busy}
          title={notice.isArchived ? 'Recuperar' : 'Archivar'}
          aria-label={notice.isArchived ? `Recuperar ${displayTitle}` : `Archivar ${displayTitle}`}
          className="inline-flex items-center gap-1 rounded-md border border-zinc-200/80 bg-[#f7f7f8] px-2 py-0.5 text-[11px] font-medium text-secondary-color transition-colors hover:border-zinc-300  hover:text-primary-color disabled:pointer-events-none disabled:opacity-40"
          onClick={event => { event.stopPropagation(); onArchive(); }}
          onDoubleClick={event => event.stopPropagation()}
        >
          {notice.isArchived ? <ArchiveRestore className="size-3" aria-hidden="true" /> : <Archive className="size-3" aria-hidden="true" />}
          <span>{notice.isArchived ? 'Recuperar' : 'Archivar'}</span>
        </button>
        <button
          type="button"
          disabled={busy}
          className="inline-flex items-center gap-1 rounded-md border border-zinc-200/80 bg-[#f7f7f8] px-2 py-0.5 text-[11px] font-medium text-secondary-color transition-colors hover:border-zinc-300 hover:text-primary-color disabled:pointer-events-none disabled:opacity-40"
          onClick={event => { event.stopPropagation(); onOpen(); }}
          onDoubleClick={event => event.stopPropagation()}
        >
          <Eye className="size-3" aria-hidden="true" />
          <span>Ver detalle</span>
        </button>
      </div>
    }
    /* Menú de tres puntos comentado temporalmente en favor del botón hover Archivar
    trailing={<ActionMenuPopover
      placement="bottom-right"
      triggerTitle="Acciones del aviso"
      items={[
        { icon: <Eye className="size-4" />, label: 'Ver detalle', disabled: busy, onClick: onOpen },
        {
          icon: notice.isRead ? <Mail className="size-4" /> : <MailOpen className="size-4" />,
          label: notice.isRead ? 'Marcar no leído' : 'Marcar leído',
          disabled: busy,
          onClick: onRead,
        },
        {
          icon: notice.isArchived ? <ArchiveRestore className="size-4" /> : <Archive className="size-4" />,
          label: notice.isArchived ? 'Recuperar' : 'Archivar',
          disabled: busy,
          onClick: onArchive,
        },
      ]}
    />}
    */
    role="listitem"
    aria-label={displayTitle}
    aria-selected={selected || undefined}
    tabIndex={busy ? -1 : 0}
    data-notification-id={notice.id}
    data-notification-unread={!notice.isRead || undefined}
    data-selected={selected || undefined}
    className={`group/notice notification-card${selected ? ' notification-card--selected' : ''}`}
    onClick={event => {
      if (busy) return;
      const target = event.target as HTMLElement | null;
      if (target?.closest('button, a, input, textarea, select, [role="button"]')) return;
      toggleSelection(event.shiftKey);
    }}
    onDoubleClick={() => { if (!busy) onOpen(); }}
    onKeyDown={event => {
      if (event.target !== event.currentTarget || busy) return;
      if (event.key === 'Enter') {
        event.preventDefault();
        onOpen();
      }
    }}
  >
    {subtitle && <div className="mt-0.5 text-xs font-normal leading-snug text-secondary-color">{subtitle}</div>}
    {notice.processSummary && <NotificationProcessSummary summary={notice.processSummary} resource={notice.event?.resource}
      resourceKind={notice.event?.primaryResource?.kind}
      target={processTarget} onNavigate={onNavigateResource} maxLines={3} />}
    {isLogicalAccountRequirement && notice.summary && (
      <p className="mb-0 mt-1.5 break-words text-sm font-normal leading-relaxed text-secondary-color">
        <NotificationSummary text={notice.summary} emphasis={notice.summaryEmphasis ?? []} />
      </p>
    )}
    {notice.event && !notice.processSummary && !isLogicalAccountRequirement && <NotificationEventInformation event={notice.event}
      title={displayTitle}
      natural maxCollapsedLines={4}
      subjectPrefix={notice.kind === 'ApprovalPending' || notice.kind === 'ApprovalResolved' ? 'Solicitud para' : undefined}
      showOperation={showOperation}
      showOutcome={!notice.state && notice.kind !== 'ApprovalPending'} onNavigate={busy ? undefined : onNavigateResource} />}
    {inlineAction ?? (!notice.event && !notice.processSummary && !isLogicalAccountRequirement && (
      <p className="mb-0 mt-1.5 break-words text-sm font-normal leading-relaxed text-secondary-color">Información del evento no disponible.</p>
    ))}
  </DrawerListItem>;
}
