import { useEffect, useRef, useState } from 'react';
import { getDerivedFailureCounts } from '@/features/worker-operations/domain/workerOperationStatus';
import { AnimatePresence, motion } from 'framer-motion';
import { Link } from 'react-router-dom';
import { ArrowLeft, Check, ExternalLink, Pause, Play, RotateCw, Send, Unlock, X } from 'lucide-react';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import Button from '@/components/ui/AxisButton/Button';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { OperationalDrawerLayout } from '@/shared/ui/Drawer';
import { DetailPanelLoading } from '@/shared/ui/SplitLayout/DetailPanelLoading';
import { useWatchGovernedOperationFeedback } from '@/shared/governed-operations/GovernedOperationFeedbackContext';
import type { ApprovalDecisionTarget } from '@/shared/governed-operations/approvalFlow';
import type { EntityOperationSelection, EntityOperationTarget } from '@/shared/governed-operations/EntityOperationContext';
import { useEntityOperationContext } from '@/shared/governed-operations/EntityOperationContext';
import type { EntityOperationView } from '@/shared/governed-operations/entityOperationNavigation';
import { accessModelChangeTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { operationTaskNavigation } from '@/shared/governed-operations/operationTaskNavigation';
import { evaluateModelTaskCapabilities } from '@/features/access-change-tasks/domain/accessChangeTask.capabilities';
import { useAccessChangeTaskActions } from '@/features/access-change-tasks/hooks/useAccessChangeTaskActions';
import { useAccessChangeTaskGovernanceQuery } from '@/features/access-change-tasks/hooks/useAccessChangeTaskGovernanceQuery';
import { AccessChangeTaskActionDialog, type ModelDialogAction } from '@/features/access-change-tasks/components/controls/AccessChangeTaskActionDialog';
import { AccessChangeTaskStats } from '@/features/access-change-tasks/components/detail/model/AccessChangeTaskStats';
import { AccessChangeTaskSummaryTab } from '@/features/access-change-tasks/components/detail/model/AccessChangeTaskSummaryTab';
import { CloseAdministrativeDialog } from '@/features/worker-operations/components/controls/CloseAdministrativeDialog';
import { RecoverOperabilityDialog } from '@/features/worker-operations/components/controls/RecoverOperabilityDialog';
import type { ExecutionQueueRetryResult } from '@/features/worker-operations/api/workerOperations.dto';
import { useEntityOperation } from '../hooks/useEntityOperation';
import { RetryEntityOperationInline, type RetryEntityOperationInlineHandle } from './RetryEntityOperationInline';
import { RetryRootOperationInline } from './RetryRootOperationInline';
import { RetryRootOperationDialog } from './RetryRootOperationDialog';
import { EntityOperationMenu, type EntityOperationMenuAction } from './EntityOperationMenu';
import { EntityOperationStatusContent } from './EntityOperationStatusContent';
import { EntityOperationActionsDropdown } from './EntityOperationActionsDropdown';

export function EntityOperationDialog({ target, beforeNavigate, anchor, onClose, onOpenTask, view: requestedView, onViewChange, onBack }: Pick<EntityOperationSelection, 'beforeNavigate' | 'anchor'> & {
  target: EntityOperationTarget;
  onClose: () => void;
  onOpenTask: () => void;
  view: EntityOperationView;
  onViewChange: (view: EntityOperationView, replace?: boolean) => void;
  onBack: () => void;
}) {
  const operation = 'operation' in target ? target.operation : undefined;
  const operationContext = useEntityOperationContext();
  const canManage = 'operation' in target ? target.operation.canManageFromContext !== false : target.canManageFromContext !== false;
  const view = !canManage && requestedView !== 'actions' && requestedView !== 'status' ? 'status' : requestedView;
  const taskId = 'taskId' in target ? target.taskId : target.operation.taskId;
  const query = useEntityOperation(target);
  const actions = useAccessChangeTaskActions();
  const governance = useAccessChangeTaskGovernanceQuery(canManage && operation?.taskKind !== 'WorkerTask');
  const decision: ModelDialogAction | null = ['approve', 'reject', 'retryDispatch', 'apply'].includes(view) ? view as ModelDialogAction : null;
  const workerAction = view === 'pause' || view === 'resume' || view === 'cancel' ? view : null;
  const [comment, setComment] = useState('');
  const [refreshing, setRefreshing] = useState(false);
  const retryInlineRef = useRef<RetryEntityOperationInlineHandle>(null);
  const retryRootInlineRef = useRef<RetryEntityOperationInlineHandle>(null);
  useEffect(() => { setComment(''); }, [view]);
  useWatchGovernedOperationFeedback(operation && operation.taskKind !== 'WorkerTask' ? [operation] : []);
  const root = query.root.data;
  const task = operation?.taskKind === 'WorkerTask' ? null : query.model.task;
  const statusQuery = query.isModelChangeRequest ? query.model : query.root;
  const hasDetails = query.isModelChangeRequest ? Boolean(task) : Boolean(root);
  const loadingActions = statusQuery.isPending || query.model.isLoading || governance.isLoading;
  const change = task?.changeContext ?? root?.changeContext;
  const caps = task ? evaluateModelTaskCapabilities(task, governance.data?.currentSysUserCanApprove === true) : null;
  const busy = actions.isBusy || query.retryRoot.isPending || query.retryChildren.isPending || query.controlRoot.isPending;
  const retryInline = view === 'retryChildren';
  const childOpen = view !== 'actions' && view !== 'status' && !retryInline;
  const close = () => {
    if (busy || childOpen) return;
    if (retryInline) { retryInlineRef.current?.requestClose(); return; }
    onClose();
  };
  const navigation = operation ? operationTaskNavigation(operation) : accessModelChangeTaskNavigation(taskId);
  const failed = root ? getDerivedFailureCounts(root.childSummary).attention : operation?.childSummary.failed ?? 0;
  const completed = onClose;
  const retried = (value?: ExecutionQueueRetryResult) => {
    if (!value) { onClose(); return; }
    completed();
  };
  const refresh = async () => {
    if (refreshing) return;
    setRefreshing(true);
    try { await query.refresh(); } finally { setRefreshing(false); }
  };
  const confirmDecision = async (workflowId?: string, expectedLevel?: number, decisionComment = comment, decisionTarget?: ApprovalDecisionTarget) => {
    if (!canManage || !decision || !task) return false;
    try {
      if (decision === 'approve') {
        await actions.approveTask(task.id, decisionComment.trim(), workflowId, expectedLevel, decisionTarget);
        void query.refresh(); return true;
      }
      if (decision === 'reject') {
        await actions.rejectTask(task.id, decisionComment.trim(), workflowId, expectedLevel, decisionTarget);
        void query.refresh(); return true;
      }
      else if (decision === 'retryDispatch') await actions.retryDispatchTask(task, decisionComment.trim() || null);
      else if (decision === 'apply') await actions.applyNowTask(task.id, decisionComment.trim() || null);
      await query.refresh(); return true;
    } catch { return false; }
  };
  const menuActions: EntityOperationMenuAction[] = [];
  const addAction = (view: EntityOperationView, label: string, Icon: EntityOperationMenuAction['Icon'], disabled: boolean, tooltip: string) => {
    if (!canManage) return;
    menuActions.push({ view, label, Icon, disabled: busy || disabled, tooltip });
  };
  if (caps?.canApprove.allowed) addAction('approve', 'Aprobar', Check, query.model.isError, 'Revisar y aprobar el nivel actual');
  if (caps?.canReject.allowed) addAction('reject', 'Rechazar', X, query.model.isError, 'Rechazar la propuesta completa');
  if (caps?.canApply.allowed) addAction('apply', 'Aplicar ahora', Play, query.model.isError, 'Aplicar el cambio aprobado');
  if (caps?.canRetryDispatch.allowed) addAction('retryDispatch', task?.executor === 'Api' ? 'Reintentar aplicación' : 'Reintentar despacho',
    Send, query.model.isError, task?.executor === 'Api' ? 'Reintentar la aplicación ahora' : 'Reintentar el envío al Worker');
  if (root?.actionCapabilities?.canRetry.visible) addAction('retryRoot', 'Reintentar', RotateCw,
    query.root.isError || !root.actionCapabilities.canRetry.allowed,
    root.actionCapabilities.canRetry.blockReason || 'Reintentar la operación principal');
  if (operation?.taskKind === 'WorkerTask') {
    for (const control of [
      { view: 'pause' as const, label: 'Pausar', Icon: Pause, capability: root?.actionCapabilities?.canPause },
      { view: 'resume' as const, label: 'Reanudar', Icon: Play, capability: root?.actionCapabilities?.canResume },
      { view: 'cancel' as const, label: 'Cancelar tarea', Icon: X, capability: root?.actionCapabilities?.canCancel },
    ]) if (control.capability?.visible) addAction(control.view, control.label, control.Icon,
      !control.capability.allowed || query.root.isError, control.capability.blockReason || control.label);
  }
  const retryCount = query.plan.data?.targets.length ?? 0;
  if (failed > 0 && retryCount > 0) addAction('retryChildren', `Reintentar (${retryCount} ${retryCount === 1 ? 'trabajo fallido' : 'trabajos fallidos'})`, RotateCw,
    query.plan.isError, 'Reintentar sólo los fallidos elegibles');
  else if (failed > 0 && query.plan.data?.blockedCount) addAction('retryChildren', 'Reintentar trabajos fallidos', RotateCw,
    true, query.plan.data.blockReasons.join(' ') || 'No hay trabajos fallidos que puedan reintentarse.');
  if (root?.actionCapabilities?.canRecoverOperability?.visible) addAction('recover', 'Permitir nuevos cambios', Unlock,
    query.root.isError || !root.actionCapabilities.canRecoverOperability.allowed,
    root.actionCapabilities.canRecoverOperability.allowed ? 'Habilitar la entidad sin cerrar sus incidencias'
      : root.actionCapabilities.canRecoverOperability.blockReason || 'Acción no disponible');
  if (root?.actionCapabilities?.canCloseAdministrative?.visible && !root.actionCapabilities.canRecoverOperability?.visible) addAction('closeAdministrative', 'Cerrar seguimiento', Check,
    query.root.isError || !root.actionCapabilities.canCloseAdministrative.allowed,
    root.actionCapabilities.canCloseAdministrative.blockReason || 'Cerrar el seguimiento conservando el resultado técnico y la evidencia');
  const taskLink = <Link to={navigation.to} state={navigation.state} replace={navigation.replace}
    title="Abrir el detalle de la tarea" className="inline-flex items-center gap-1.5 text-xs font-medium text-secondary-color no-underline hover:text-primary-color"
    onClick={async event => {
      event.stopPropagation();
      if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || event.button !== 0) return;
      event.preventDefault();
      if (childOpen || busy) return;
      const allowed = !beforeNavigate || await beforeNavigate();
      if (!allowed) { if (view === 'actions') onClose(); return; }
      onOpenTask();
    }}><ExternalLink className="size-4 shrink-0" aria-hidden="true" /><span>Ver tarea</span></Link>;
  if (view === 'actions') return <EntityOperationMenu<EntityOperationView> taskId={taskId} anchor={anchor} actions={menuActions}
    loading={loadingActions}
    error={query.root.isError || query.model.isError || query.plan.isError || governance.isError}
    taskLink={taskLink} onSelect={onViewChange} onClose={close} onRefresh={() => void refresh()}
    inlineViews={['retryRoot', 'retryChildren', 'retryDispatch']}
    inlineContent={(inlineView, { cancel, close: closeMenu }) => inlineView === 'retryRoot'
      ? <RetryRootOperationInline ref={retryRootInlineRef}
        onConfirm={query.retryRoot.mutateAsync}
        onCancel={cancel}
        onClose={closeMenu}
        onCompleted={completed}
        dismissOnSubmit
        allowed={!query.root.isError && root?.actionCapabilities?.canRetry.allowed === true}
      />
      : inlineView === 'retryDispatch' && task ? <RetryRootOperationInline ref={retryRootInlineRef}
        onConfirm={async reason => {
          try {
            await actions.retryDispatchTask(task, reason.trim() || null);
            void query.refresh();
            return true;
          } catch {
            return false;
          }
        }}
        onCancel={cancel}
        onClose={closeMenu}
        onCompleted={completed}
        allowed={!query.model.isError && caps?.canRetryDispatch.allowed === true}
        title={task.executor === 'Api' ? 'Reintentar aplicación' : 'Enviar al Worker'}
        description={task.executor === 'Api' ? 'Se validará la propuesta y se intentará aplicar ahora.' : 'Se reintentará la comunicación y entrega de la operación al Worker.'}
        submitLabel={task.executor === 'Api' ? 'Reintentar' : 'Enviar al Worker'}
        pendingLabel={task.executor === 'Api' ? 'Aplicando…' : 'Enviando…'}
        feedback={false}
      />
        : query.plan.data ? <RetryEntityOperationInline
          ref={retryInlineRef}
          plan={query.plan.data}
          presentation="menu"
          onConfirm={query.retryChildren.mutateAsync}
          onPendingChange={pending => operationContext?.setTaskPending?.(taskId, pending)}
          onCancel={cancel}
          onClose={closeMenu}
          onCompleted={retried}
          dismissOnSubmit
        /> : null}
    onInlineDismiss={inlineView => inlineView === 'retryRoot' || inlineView === 'retryDispatch'
      ? retryRootInlineRef.current?.requestCancel()
      : retryInlineRef.current?.requestCancel()} />;
  return <>
    <OperationalDrawerLayout open={!childOpen} onClose={close} title={canManage ? 'Estado y acciones' : 'Estado de la tarea'}
      heading={task?.displayTitle ?? operation?.operationLabel ?? 'Operación de la entidad'}
      subtitle={task?.operationTranslated ?? operation?.operationLabel ?? 'Operación gobernada'}
      headerBadges={view === 'status' && canManage && <EntityOperationActionsDropdown
        actions={menuActions}
        loading={loadingActions}
        error={query.root.isError || query.model.isError || query.plan.isError || governance.isError}
        disabled={busy || childOpen}
        onSelect={onViewChange}
        onRefresh={() => void refresh()}
      />}
      headerActions={<>
        {(view === 'status' || retryInline) && <TooltipIconButton tooltipText="Volver"
          onClick={retryInline ? () => retryInlineRef.current?.requestCancel() : onBack}
          disabled={busy}><ArrowLeft className="size-4" /></TooltipIconButton>}
        {!retryInline && <RefreshButton onRefresh={() => void refresh()} loading={refreshing}
          disabled={busy || childOpen} label="Actualizar estado" />}
      </>}
      width={retryInline ? 'expanded' : 'standard'} contentTabLabel={retryInline ? 'Reintento' : canManage ? 'Resumen y acciones' : 'Resumen'}
      isSubmitting={busy} footer={!retryInline && <div className="flex w-full flex-wrap items-center justify-between gap-3">
        <Button variant="ghost">
          {taskLink}
        </Button>
        <Button variant="ghost" onClick={close} disabled={busy || childOpen}>Cerrar</Button>
      </div>}>
      <AnimatePresence initial={false} mode="wait">
        {view === 'status' && <motion.div key="status"
          initial={{ opacity: 0, x: -16 }} animate={{ opacity: 1, x: 0 }} exit={{ opacity: 0, x: -16 }}
          transition={{ duration: 0.2, ease: [0.16, 1, 0.3, 1] }}>
          {!hasDetails && (statusQuery.isPending || statusQuery.isFetching) && <DetailPanelLoading
            message="Cargando estado de la operación…" className="min-h-64" />}
          {statusQuery.isError && !hasDetails && <div role="alert" className="flex min-h-48 flex-col items-center justify-center gap-3 text-center">
            <p className="m-0 text-sm text-secondary-color">No se pudo consultar el estado de la operación.</p>
            <Button variant="outline" onClick={() => void refresh()} disabled={refreshing}>Volver a intentar</Button>
          </div>}
          {!query.isModelChangeRequest && query.model.isError && <p role="alert" className="text-sm text-secondary-color">No se pudieron actualizar las acciones. Actualice el estado o abra la tarea.</p>}
          {query.plan.isError && <p role="alert" className="text-sm text-secondary-color">No se pudo actualizar la selección de reintentos. Actualice el estado o abra la tarea.</p>}
          {root && <EntityOperationStatusContent item={root} task={task} resource={change?.resource}
            requestedAt={operation?.requestedAt} retryPlan={query.plan.data}
            blockReason={task?.workerDispatch?.blockReason} />}
          {query.isModelChangeRequest && task && <div className="flex flex-col gap-4">
            <AccessChangeTaskStats task={task} />
            <AccessChangeTaskSummaryTab task={task} />
          </div>}
        </motion.div>}
        {retryInline && query.plan.data && <RetryEntityOperationInline ref={retryInlineRef} plan={query.plan.data}
          onConfirm={query.retryChildren.mutateAsync}
          onPendingChange={pending => operationContext?.setTaskPending?.(taskId, pending)}
          onCancel={() => onViewChange('status', true)} onClose={onClose} onCompleted={retried} />}
      </AnimatePresence>
    </OperationalDrawerLayout>
    {decision && task && <AccessChangeTaskActionDialog isOpen action={decision} task={task} comment={comment}
      dispatchReasonMode={actions.dispatchReasonMode}
      onCommentChange={setComment} onCancel={onClose} onConfirm={confirmDecision} onCompleted={completed} isProcessing={actions.isBusy}
      operationAllowed={!query.model.isError && (decision === 'apply' ? caps?.canApply.allowed
        : decision === 'retryDispatch' ? caps?.canRetryDispatch.allowed : true)}
      beforeNavigate={beforeNavigate} />}
    {view === 'closeAdministrative' && root && <CloseAdministrativeDialog item={root} onClose={onClose} />}
    {view === 'recover' && root && <RecoverOperabilityDialog item={root} title="Permitir nuevos cambios" confirmLabel="Permitir"
      onClose={onClose} />}
    {view === 'retryRoot' && <RetryRootOperationDialog onConfirm={query.retryRoot.mutateAsync} onCancel={onClose}
      onCompleted={completed}
      allowed={!query.root.isError && root?.actionCapabilities?.canRetry.allowed === true} />}
    {workerAction && <RetryRootOperationDialog action={workerAction} onCancel={onClose}
      onConfirm={reason => query.controlRoot.mutateAsync({ action: workerAction, reason })}
      onCompleted={completed}
      allowed={operation?.taskKind === 'WorkerTask' && !query.root.isError && root?.actionCapabilities?.[
        workerAction === 'pause' ? 'canPause' : workerAction === 'resume' ? 'canResume' : 'canCancel'].allowed === true} />}
  </>;
}
