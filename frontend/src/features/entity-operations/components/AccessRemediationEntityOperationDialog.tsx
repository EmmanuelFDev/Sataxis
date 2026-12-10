import { useRef } from 'react';
import { Link } from 'react-router-dom';
import { ArrowLeft, ExternalLink } from 'lucide-react';
import Button from '@/components/ui/AxisButton/Button';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import { OperationalDrawerLayout } from '@/shared/ui/Drawer';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { DetailPanelLoading } from '@/shared/ui/SplitLayout/DetailPanelLoading';
import type { EntityOperationSelection } from '@/shared/governed-operations/EntityOperationContext';
import type { EntityOperationView } from '@/shared/governed-operations/entityOperationNavigation';
import { accessRemediationTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { AccessRemediationActionDialog } from '@/features/access-change-tasks/components/controls/AccessRemediationActionDialog';
import { useAccessRemediationTaskActions } from '@/features/access-change-tasks/hooks/useAccessRemediationTaskActions';
import { useAccessRemediationTaskDetailQuery } from '@/features/access-change-tasks/hooks/useAccessRemediationTaskDetailQuery';
import { accessRemediationActionItems } from '@/features/access-change-tasks/components/remediation/accessRemediationActionItems';
import type { AccessRemediationActionKind } from '@/features/access-change-tasks/domain/accessRemediationTask.types';
import { remediationQueuePresentation } from '@/features/access-change-tasks/domain/accessRemediationTask.presentation';
import { EntityOperationMenu } from './EntityOperationMenu';
import { EntityOperationActionsDropdown } from './EntityOperationActionsDropdown';
import { AccessRemediationStatusContent } from './AccessRemediationStatusContent';
import { RetryRootOperationInline } from './RetryRootOperationInline';
import type { RetryEntityOperationInlineHandle } from './RetryEntityOperationInline';

/** Estado simplificado: usa el contrato de acceso y conserva su autoridad y acciones. */
export function AccessRemediationEntityOperationDialog({ taskId, view, onViewChange, onClose, onBack, onOpenTask,
  beforeNavigate, anchor, readOnly = false }: {
  taskId: string;
  readOnly?: boolean;
  view: EntityOperationView;
  onViewChange: (view: EntityOperationView) => void;
  onClose: () => void;
  onBack: () => void;
  onOpenTask: () => void;
} & Pick<EntityOperationSelection, 'beforeNavigate' | 'anchor'>) {
  const query = useAccessRemediationTaskDetailQuery(taskId);
  const actions = useAccessRemediationTaskActions();
  const queueInlineRef = useRef<RetryEntityOperationInlineHandle>(null);
  const { data: timeZone } = useSystemTimeZone();
  const task = query.task;
  const queuePresentation = task ? remediationQueuePresentation(task) : null;
  const inlineQueueOpen = view === 'actions' && actions.actionDialog?.action === 'queue';
  const childOpen = Boolean(actions.actionDialog) && !inlineQueueOpen;
  const close = () => { if (!childOpen && !actions.isBusy) onClose(); };
  const available = !readOnly && task ? accessRemediationActionItems(task) : [];
  const menuActions = available.map(item => ({ view: item.action, label: item.label, Icon: item.Icon,
    disabled: item.disabled || actions.isBusy || query.isError, tooltip: item.tooltip }));
  const select = (selected: AccessRemediationActionKind | 'status') => {
    if (selected === 'status') { onViewChange('status'); return; }
    if (readOnly || !task || query.isError || actions.isBusy || !available.some(item => item.action === selected && !item.disabled)) return;
    if (view === 'actions') onViewChange('status');
    void actions.openAction(selected, task);
  };
  const target = accessRemediationTaskNavigation(taskId);
  const taskLink = <Link to={target.to} state={target.state} replace={target.replace}
    title="Abrir el detalle de la tarea" className="inline-flex items-center gap-1.5 text-xs font-medium text-secondary-color no-underline hover:text-primary-color"
    onClick={async event => {
      event.stopPropagation();
      if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || event.button !== 0) return;
      event.preventDefault();
      if (childOpen || actions.isBusy) return;
      if (beforeNavigate && !await beforeNavigate()) { if (view === 'actions') onClose(); return; }
      onOpenTask();
    }}><ExternalLink className="size-4 shrink-0" aria-hidden="true" /><span>Ver tarea</span></Link>;
  const refresh = () => { void query.refetch(); };
  if (view === 'actions' && !childOpen) return <EntityOperationMenu taskId={taskId} anchor={anchor} actions={menuActions}
    loading={query.isPending} error={query.isError} taskLink={taskLink} onSelect={select} onClose={close} onRefresh={refresh}
    inlineViews={['queue']}
    onInlineOpen={() => { if (task) void actions.openAction('queue', task); }}
    inlineContent={(_inlineView, { cancel, close: closeMenu }) => task ? <RetryRootOperationInline
      ref={queueInlineRef}
      onConfirm={async reason => {
        actions.updateActionForm({ comment: reason });
        return actions.submitAction();
      }}
      onCancel={() => { void actions.closeAction(cancel); }}
      onClose={() => actions.dismissSubmittedAction(closeMenu)}
      onCompleted={closeMenu}
      allowed={!query.isError && !actions.isBusy && !task.retryBlockReason}
      title={queuePresentation?.title}
      description={queuePresentation?.description}
      submitLabel={queuePresentation?.label}
      pendingLabel={queuePresentation?.pendingLabel}
      feedback={false}
      dismissOnSubmit
    /> : null}
    onInlineDismiss={() => queueInlineRef.current?.requestCancel()} />;
  return <>
    <OperationalDrawerLayout open={!childOpen} onClose={close} title={readOnly ? 'Estado de la tarea' : 'Estado y acciones'}
      heading={task?.operationLabel ?? 'Operación de acceso'} contentTabLabel="Resumen"
      headerBadges={!readOnly && <EntityOperationActionsDropdown actions={menuActions} loading={query.isPending}
        error={query.isError} disabled={actions.isBusy || childOpen} onSelect={select} onRefresh={refresh} />}
      headerActions={<>
        <TooltipIconButton tooltipText="Volver" onClick={onBack} disabled={actions.isBusy}><ArrowLeft className="size-4" /></TooltipIconButton>
        <RefreshButton onRefresh={refresh} loading={query.isFetching} disabled={actions.isBusy || childOpen} label="Actualizar estado" />
      </>}
      footer={<div className="flex w-full justify-between gap-3">{taskLink}
        <Button variant="ghost" onClick={close} disabled={childOpen || actions.isBusy}>Cerrar</Button>
      </div>}>
      {query.isPending && !task && <DetailPanelLoading message="Cargando estado de la operación…" className="min-h-64" />}
      {query.isError && <div role="alert" className="flex flex-col gap-3 text-sm text-secondary-color">
        <p>{task ? 'No se pudo actualizar el estado. Se conserva la última información disponible; actualice antes de operar.' : 'No se pudo consultar el estado de la operación.'}</p>
        <Button variant="outline" onClick={refresh} disabled={query.isFetching}>Volver a intentar</Button>
      </div>}
      {task && <AccessRemediationStatusContent task={task} beforeNavigate={beforeNavigate} />}
    </OperationalDrawerLayout>
    <AccessRemediationActionDialog dialog={inlineQueueOpen ? null : actions.actionDialog} form={actions.actionForm}
      dispatchReasonMode={actions.dispatchReasonMode}
      responsibleUsers={actions.responsibleUsers} businessTimeZone={timeZone?.ianaId ?? 'UTC'}
      isProcessing={actions.isProcessing} onChange={actions.updateActionForm}
      onCancel={() => { void actions.closeAction(onClose); }} onSubmit={actions.submitAction} />
  </>;
}
