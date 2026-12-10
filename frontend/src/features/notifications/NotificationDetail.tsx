import { ApprovalObligationSelect, approvalDecisionTarget } from '@/shared/governed-operations/ApprovalObligationSelect';
import { useContext, useEffect, useRef, useState, type ReactNode } from 'react';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Link, useNavigate } from 'react-router-dom';
import { ArrowLeft, ArrowUpRight, Loader2, X } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Textarea } from '@/components/ui/textarea';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { RelativeDateTime } from '@/shared/ui/DateCell';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { accessModelChangeTaskNavigation, accessRemediationTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { workerOperationNavigation } from '@/features/worker-operations/domain/workerOperationsNavigation';
import { connectorNavigation } from '@/features/connectors/domain/connectorsNavigation';
import { accessDeviationNavigation } from '@/features/access-deviations/domain/accessDeviationsNavigation';
import { notificationsApi } from './notificationsApi';
import { notificationResourceNavigation } from './notificationResourceNavigation';
import { useNotificationDetail, useRefreshNotifications } from './useNotifications';
import { notificationReasonVersion, type NotificationReasonDraft, type UserNotification } from './notificationTypes';
import { NotificationContextSection } from './NotificationContextSection';
import { NotificationEventInformation } from './NotificationEventInformation';
import { notificationDisplayTitle } from './notificationPresentation';
import { NotificationReceiptReason } from './NotificationReceiptExplanation';
import { NotificationResultSection } from './NotificationResultSection';
import { NotificationProcessDetails } from './NotificationProcessDetails';
import { NotificationReferences } from './NotificationReferences';
import { ExpandableText } from '@/shared/ui/ExpandableContent/ExpandableContent';
import { NotificationResourcesSection } from './NotificationResourcesSection';
import { NotificationState } from './NotificationState';
import { NotificationReasonForm } from './NotificationReasonForm';
import { useNotificationActions } from './useNotificationActions';
import { ApprovalReviewContent } from '@/shared/governed-operations/ApprovalReviewContent';
import { ApprovalDecisionControls } from '@/shared/governed-operations/ApprovalDecisionControls';
import { ApprovalProgress } from '@/shared/governed-operations/ApprovalProgress';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import type { ChangeReviewDisplayField } from '@/shared/governed-operations/ChangeReviewSection';
import { LogicalAccountRequirementNavigationAction } from './LogicalAccountRequirementNavigationAction';

function sameInstant(left: string, right: string): boolean {
  const leftTime = Date.parse(left);
  const rightTime = Date.parse(right);
  return Number.isFinite(leftTime) && Number.isFinite(rightTime) && leftTime === rightTime;
}

export function notificationOrigin(notice: UserNotification) {
  if (notice.sourceType === 'RegisteredRun' && notice.resourceId) {
    if (notice.resourceType === 'ReportRun') return notificationResourceNavigation({kind: 'reportRun', id: notice.resourceId, label: 'Ejecución del reporte', parentId: null});
    if (notice.resourceType === 'CertificationCampaignRun') return notificationResourceNavigation({kind: 'certificationRun', id: notice.resourceId, label: 'Ejecución de Certificación', parentId: null});
  }
  if (notice.sourceType === 'LogicalAccountRequirement' && notice.resourceType === 'AccessDeviation' && notice.resourceId)
    return accessDeviationNavigation(notice.resourceId);
  if (notice.sourceType === 'ConnectorProcess' && notice.resourceType === 'Connector' && notice.resourceId)
    return connectorNavigation(notice.resourceId);
  if (notice.sourceType === 'Connector') return connectorNavigation(notice.sourceId);
  if (notice.sourceType === 'Access') return accessRemediationTaskNavigation(notice.sourceId);
  if (notice.sourceType === 'Model' || notice.sourceType === 'Organization' || notice.sourceType === 'Catalog') return accessModelChangeTaskNavigation(notice.sourceId);
  if (notice.sourceType === 'Execution') return workerOperationNavigation(notice.sourceId);
  return null;
}

export function NotificationDetail({ id, onClose, onDismiss, registerClose, embedded = false }: {
  id: string;
  onClose: () => void;
  onDismiss?: () => void;
  registerClose?: (handler: (() => Promise<boolean>) | null) => void;
  embedded?: boolean;
}) {
  const navigate = useNavigate();
  const query = useNotificationDetail(id);
  const refresh = useRefreshNotifications();
  const [obligationId, setObligationId] = useState('');
  const [comment, setComment] = useState('');
  const [reasonDraft, setReasonDraft] = useState<NotificationReasonDraft | null>(null);
  const [refreshing, setRefreshing] = useState(false);
  const actions = useNotificationActions();
  const busy = actions.busy;
  const layout = useContext(SplitLayoutContext);
  const registerBeforeClose = registerClose ?? layout?.registerBeforeClose;
  const guard = useUnsavedChangesGuard(comment.length > 0 || reasonDraft !== null, busy, { blockSearchChanges: true, blockStateChanges: true, preventExitWhileSaving: true, registerBeforeClose: false });
  const guardRef = useRef(guard); guardRef.current = guard;
  const { notifyError } = useToastNotification();
  const readId = useRef<string | null>(null);
  useEffect(() => { registerBeforeClose?.(async () => { const confirmed = await guardRef.current.confirmDiscard(); if (confirmed) guardRef.current.markSaved(); return confirmed; }); return () => registerBeforeClose?.(null); }, [registerBeforeClose]);
  useEffect(() => {
    if (!query.data || readId.current === id) return;
    readId.current = id;
    if (!query.data.notification.isRead) void notificationsApi.state(id, true, false).then(refresh).catch(() => notifyError('No se pudo marcar la notificación como leída.'));
  }, [id, query.data, refresh, notifyError]);
  const drawerHeader = (title: string, subtitle?: ReactNode) => !embedded && <header className="flex min-w-0 items-start justify-between gap-3 border-b border-soft px-5 py-4">
    <div className="flex min-w-0 items-start gap-2">
      <Button variant="ghost" size="icon" className="-ml-2 size-8 shrink-0" aria-label="Volver a notificaciones" title="Volver a notificaciones" disabled={busy} onClick={() => { void guard.discardThen(onClose); }}>
        <ArrowLeft className="size-4" aria-hidden="true" />
      </Button>
      <div className="flex min-w-0 flex-col gap-1 pt-1">
        <h2 className="m-0 min-w-0 text-base font-semibold leading-snug text-primary-color"><ExpandableText text={title} maxLines={3} label="título del evento" /></h2>
        {subtitle}
      </div>
    </div>
    <div className="flex shrink-0 items-center gap-1">
    <RefreshButton label="Actualizar notificación" loading={refreshing} disabled={busy}
      onRefresh={() => { if (!refreshing) { setRefreshing(true); void query.refetch().finally(() => setRefreshing(false)); } }} />
    <TooltipIconButton tooltipText="Cerrar notificaciones" onClick={() => { void guard.discardThen(onDismiss ?? onClose); }} className="!size-8 !shrink-0 !p-0">
      <X className="size-4" />
    </TooltipIconButton>
    </div>
  </header>;
  if (query.isPending) return <>{drawerHeader('Cargando notificación…')}<div className="flex min-h-48 flex-1 items-center justify-center p-5" role="status" aria-label="Cargando notificación">
    <Loader2 className="size-5 animate-spin text-secondary-color" aria-hidden="true" />
  </div></>;
  const unsentReason = reasonDraft && <Textarea aria-label="Motivo sin enviar" readOnly value={reasonDraft.text} />;
  if (!query.data) return <>{drawerHeader('Notificación no disponible')}<div className="p-5 flex flex-col gap-3"><p role="alert" className="text-secondary-color">La notificación no está disponible o ya no tiene permiso para consultarla.</p>{comment && <><p className="text-sm text-secondary-color">Se conserva el comentario sin enviar.</p><Textarea aria-label="Comentario sin enviar" readOnly value={comment} /></>}{unsentReason}</div></>;
  const detail = query.data;
  const notice = detail.notification;
  const origin = detail.canOpenOrigin === false ? null : notificationOrigin(notice);
  const isApprovalNotice = notice.kind === 'ApprovalPending' || notice.kind === 'ApprovalResolved';
  const reasonVersion = notificationReasonVersion(detail);
  const approvalFlowIsPending = notice.kind === 'ApprovalPending'
    && detail.approvalFlow?.status === 'Pending'
    && notice.state?.code === 'Pending'
    && !notice.resourceDeleted;
  const showDecisionControls = approvalFlowIsPending || notice.canApprove || notice.canReject || comment.length > 0;
  const decisionBlockReason = detail.approvalFlow?.decisionBlockReason
    || (approvalFlowIsPending && !notice.canApprove && !notice.canReject
      ? 'En espera de un aprobador elegible.'
      : undefined);
  const eventSummary = notice.state?.changedAt ? notice.summary : detail.context?.eventSummary ?? notice.summary;
  const reference = detail.businessReference && detail.businessReference !== detail.context?.resource
    ? <div className="text-sm text-secondary-color"><span className="font-medium">Referencia: </span><ExpandableText text={detail.businessReference} label="referencia del evento" /></div>
    : null;
  const stateDescription = notice.state?.description && notice.state.description !== eventSummary
    ? <ExpandableText text={notice.state.description} label="estado de la aprobación" /> : null;
  const stateShowsApprovalLevel = stateDescription && ['Pending', 'Approved', 'Rejected'].includes(notice.state?.code ?? '');
  const approvalLevel = notice.approvalLevel && !stateShowsApprovalLevel
    ? <p className="m-0 text-sm text-secondary-color">Aviso del nivel {notice.approvalLevel} de aprobación.</p> : null;
  const approvalContextNotice = (notice.kind === 'ApprovalResolved' || notice.resourceDeleted || reference || stateDescription || approvalLevel)
    ? <section className="flex flex-col gap-2 border-t border-soft py-4" aria-label="Resultado de la aprobación">
      {notice.kind === 'ApprovalResolved' && <>
        <h3 className="m-0 text-sm font-semibold text-primary-color">Resultado de la aprobación</h3>
        <ExpandableText text={eventSummary} label="resultado de la aprobación" />
        {detail.approvalFlow?.status === 'Approved' && <p className="m-0 text-sm text-secondary-color">
          La ejecución del cambio se informa por separado.
        </p>}
      </>}
      {stateDescription}
      {approvalLevel}
      {reference}
      {notice.resourceDeleted && <p className="m-0 text-sm text-secondary-color">El recurso ya no está disponible para consulta o decisión.</p>}
    </section>
    : undefined;
  const target = approvalDecisionTarget(detail.approvalFlow, obligationId);
  const needsObligation = Boolean(detail.approvalFlow?.eligibleObligationIds?.length) && !target;
  async function decide(approve: boolean) {
    if (needsObligation) return;
    if (busy || query.isError || (approve ? !notice.canApprove : !notice.canReject)) return;
    const accepted = approve ? await actions.approve(notice, comment, target) : await actions.reject(notice, comment, target);
    if (accepted) { setComment(''); guard.markSaved(); }
  }

  const decisionControls = showDecisionControls && <section className="border-t border-soft py-4" aria-label="Comentario de decisión">
    <ApprovalObligationSelect flow={detail.approvalFlow} value={obligationId} onChange={setObligationId} disabled={busy} />
    <ApprovalDecisionControls idPrefix="notification-detail" comment={comment}
      canApprove={!needsObligation && !query.isError && notice.canApprove} canReject={!needsObligation && !query.isError && notice.canReject} busy={busy}
      canEditComment={notice.canApprove || notice.canReject || comment.length > 0}
      decisionBlockReason={decisionBlockReason} showApprove={approvalFlowIsPending || notice.canApprove}
      showReject={approvalFlowIsPending || notice.canReject} onCommentChange={setComment}
      onApprove={() => void decide(true)} onReject={() => void decide(false)} />
  </section>;
  const logicalAccountAction = notice.sourceType === 'LogicalAccountRequirement'
    && notice.resourceType === 'AccessDeviation'
    && notice.resourceId
    && notice.requiresAction
    && !notice.resourceDeleted
    ? <LogicalAccountRequirementNavigationAction
        deviationId={notice.resourceId}
        disabled={busy || query.isFetching}
      />
    : null;
  const navigateToResource: Parameters<typeof NotificationResourcesSection>[0]['onNavigate'] = target => {
    void guard.discardThen(() => navigate(target.to, { state: target.state, replace: false }));
  };
  const originLink = !notice.resourceDeleted && origin && <Link to={origin.to} state={origin.state} replace={false}
    className="inline-flex items-center gap-2 text-sm font-medium text-primary-color no-underline hover:underline"
    onClick={event => { event.preventDefault(); void guard.discardThen(() => navigate(origin.to, { state: origin.state, replace: false })); }}>
    {notice.sourceType === 'LogicalAccountRequirement' ? 'Abrir Requisito de Cuenta'
      : notice.sourceType === 'ConnectorProcess' ? 'Abrir Conector'
      : notice.sourceType === 'RegisteredRun' ? 'Abrir ejecución registrada' : 'Abrir trabajo de origen'}<ArrowUpRight className="size-4" aria-hidden="true" />
  </Link>;
  const embeddedOriginLink = embedded && originLink && <div className="border-t border-soft py-4">{originLink}</div>;

  async function registerReason(draft: NotificationReasonDraft) {
    if (await actions.registerReason(notice, draft)) {
      setReasonDraft(null);
      guard.markSaved();
    }
  }

  const headerDate = <RelativeDateTime value={notice.occurredAt} />;
  const eventDate = <OperationalDateCell value={notice.occurredAt} />;
  const eventDateLabel = notice.eventDateLabel ?? 'Fecha del evento';
  const eventState = notice.state ? <NotificationState state={notice.state} showDate={false} /> : undefined;
  const event = detail.context?.event;
  const changes = detail.context?.changePresentation === 'Removal' ? [] : detail.context?.changes ?? [];
  const destination = changes.find(change => change.field === 'Unidad/Posición' && change.afterHasValue !== false)?.after;
  const eventFacts = (event?.facts ?? []).filter(fact => {
    if (fact.valueType === 'DateTime') {
      return !changes.some(change => change.valueType === 'DateTime' && change.afterHasValue !== false
        && (change.field === fact.label || (fact.label === 'Fecha solicitada' && change.field === 'Fecha efectiva del traslado'))
        && sameInstant(change.after, fact.value));
    }
    return fact.label !== 'Destino' || !destination
      || (destination !== fact.value && !destination.startsWith(fact.value + ' / '));
  });
  const context = detail.context && event
    ? { ...detail.context, event: { ...event, facts: eventFacts } }
    : detail.context;
  const temporalFields: ChangeReviewDisplayField[] = eventFacts
    .filter(fact => fact.valueType === 'DateTime' && !sameInstant(fact.value, notice.occurredAt))
    .map(fact => ({
      label: fact.label === 'Fecha solicitada' ? 'Solicitada' : fact.label,
      value: <DateCell value={fact.value} className="!whitespace-normal !break-words !overflow-visible" />,
    }));

  return <>{drawerHeader(notificationDisplayTitle(notice), headerDate)}<div className="flex min-h-0 flex-1 flex-col gap-0 overflow-y-auto px-5 pb-5 pt-4 sataxis-custom-scrollbar [&>*]:shrink-0">
    {query.isError && <p role="alert" className="text-sm text-secondary-color">No se pudo actualizar la notificación. Se conserva la última información disponible.</p>}
    {!detail.context && isApprovalNotice && <section className="flex items-start justify-between gap-3 pb-4" aria-label="Información de la notificación">
      <div className="flex flex-wrap items-center gap-2 text-sm text-secondary-color"><span>{eventDateLabel}</span>{eventDate}</div>
      {eventState}
    </section>}
    {!detail.context && (notice.sourceType === 'Model' || notice.sourceType === 'Access') &&
      <p className="m-0 pb-4 text-sm text-secondary-color">La comparación del cambio no está disponible. Podés consultar los datos registrados en este aviso.</p>}
    {isApprovalNotice ? <ApprovalReviewContent context={detail.context}
      flows={detail.approvalFlow ? [{ ...detail.approvalFlow, steps: detail.approvalSteps }] : []}
      eventDate={eventDate}
      eventDateLabel={eventDateLabel}
      additionalFields={temporalFields}
      status={eventState}
      afterContext={approvalContextNotice}
      error={query.isError} showDecisionBlockReason={!showDecisionControls}
      rejectionSourceType={notice.canReject ? notice.sourceType : undefined}
      resources={detail.resources ?? []} onNavigate={navigateToResource}>
      {!detail.approvalFlow && <ApprovalProgress key={notice.id} steps={detail.approvalSteps} />}
      {embeddedOriginLink}
      {decisionControls}
    </ApprovalReviewContent> : <>
      <NotificationResultSection detail={detail} onNavigateResource={navigateToResource} />
      {context && <NotificationContextSection context={context} eventTitle={notificationDisplayTitle(notice)}
        eventDateLabel={eventDateLabel} temporalFields={temporalFields}
        executionResult={notice.kind === 'ProcessResult' && notice.sourceType === 'Execution'} />}
      {!context && notice.event && <NotificationEventInformation event={notice.event} showOperation={false} showOutcome={false} stacked />}
      <NotificationProcessDetails detail={detail} />
      <NotificationResourcesSection resources={detail.resources ?? []} onNavigate={navigateToResource} />
      {notice.resourceDeleted && <p className="m-0 border-t border-soft py-4 text-sm text-secondary-color">El recurso ya no está disponible.</p>}
      {notice.receiptReason && <NotificationReceiptReason reason={notice.receiptReason} />}
      {embeddedOriginLink}
      <ApprovalProgress key={notice.id} steps={detail.approvalSteps} />
      {(reasonVersion || reasonDraft) && <div className="border-t border-soft py-4">
        <NotificationReasonForm draft={reasonDraft} version={reasonVersion} busy={busy} blocked={query.isError || query.isFetching}
          onDraftChange={setReasonDraft} onRegister={draft => void registerReason(draft)} />
      </div>}
      {logicalAccountAction}
      {decisionControls}
  </>}
    <NotificationReferences key={id} detail={detail}
      onNavigate={url => { void guard.discardThen(() => navigate(url, { state: { notificationCenter: undefined } })); }}
      onCopyError={() => notifyError('No se pudo copiar el enlace del aviso.')} />
  </div>
    {!embedded && originLink && <footer className="flex shrink-0 justify-end border-t border-soft px-5 py-3">
      {originLink}
    </footer>}
  </>;
}
