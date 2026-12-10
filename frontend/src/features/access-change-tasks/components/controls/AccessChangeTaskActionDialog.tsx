import { ApprovalObligationSelect, approvalDecisionTarget } from '@/shared/governed-operations/ApprovalObligationSelect';
import type { ApprovalDecisionTarget, ApprovalFlow } from '@/shared/governed-operations/approvalFlow';
import React, { useEffect, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import Button from '@/components/ui/AxisButton/Button';
import { ApprovalDecisionButtons } from '@/shared/governed-operations/ApprovalDecisionButtons';
import { OperationalDrawerLayout } from '@/shared/ui/Drawer';
import { FormLayout } from '@/shared/ui/FormLayout';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { useAccessChangeTaskDetailQuery } from '../../hooks/useAccessChangeTaskDetailQuery';
import { ApprovalReviewContent } from '@/shared/governed-operations/ApprovalReviewContent';
import { ApprovalDecisionControls } from '@/shared/governed-operations/ApprovalDecisionControls';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import type { AccessChangeTask } from '../../domain/accessChangeTask.types';
import { approvalDecisionAvailability } from '@/shared/governed-operations/approvalFlow';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';

export type ModelDialogAction = 'approve' | 'reject' | 'revert' | 'retryDispatch' | 'apply';

export interface AccessChangeTaskActionDialogProps {
  isOpen: boolean;
  action: ModelDialogAction | null;
  task: AccessChangeTask | null;
  comment: string;
  onCommentChange: (val: string) => void;
  onCancel: () => void;
  onConfirm: (workflowId?: string, expectedLevel?: number, decisionComment?: string, target?: ApprovalDecisionTarget) => boolean | Promise<boolean>;
  onCompleted?: () => void;
  operationAllowed?: boolean;
  isProcessing?: boolean;
  dispatchReasonMode?: OperationReasonMode;
  beforeNavigate?: () => boolean | Promise<boolean>;
}

const ACTION_METAS: Record<
  ModelDialogAction,
  {
    title: string;
    label: string;
    isDestructive: boolean;
    requireComment: boolean;
    helperText?: string;
  }
> = {
  apply: {
    title: 'Aplicar cambio de modelo', label: 'Aplicar ahora', isDestructive: false, requireComment: false,
    helperText: 'Se aplicará la propuesta aprobada.',
  },
  approve: {
    title: 'Aprobar cambio de modelo',
    label: 'Aprobar',
    isDestructive: false,
    requireComment: false,
    helperText: '',
  },
  reject: {
    title: 'Rechazar propuesta completa',
    label: 'Rechazar',
    isDestructive: true,
    requireComment: true,
    helperText: 'Al rechazar la propuesta, no se aplicarán los cambios en el modelo de acceso.',
  },
  revert: {
    title: 'Revertir propuesta de cambio',
    label: 'Revertir',
    isDestructive: true,
    requireComment: false,
    helperText: 'Esta acción cancela la propuesta pendiente antes de su ejecución. No restaura entidades eliminadas con anterioridad.',
  },
  retryDispatch: {
    title: 'Reintentar despacho al Worker',
    label: 'Reintentar',
    isDestructive: false,
    requireComment: false,
    helperText: 'Se reintentará la comunicación y entrega del trabajo al Worker.',
  },
};

export const AccessChangeTaskActionDialog: React.FC<AccessChangeTaskActionDialogProps> = ({
  isOpen,
  action,
  task,
  comment,
  onCommentChange,
  onCancel,
  onConfirm,
  onCompleted,
  operationAllowed = true,
  isProcessing = false,
  dispatchReasonMode,
  beforeNavigate,
}) => {
  const navigate = useNavigate();
  const isApprovalDecision = action === 'approve' || action === 'reject';
  const detail = useAccessChangeTaskDetailQuery(task?.id ?? null, isOpen && isApprovalDecision);
  const freshTask = detail.data ?? task;
  const submitting = useRef(false);
  const closeResult = useRef<'cancel' | 'completed' | null>(null);
  const [drawerOpen, setDrawerOpen] = useState(isOpen);
  const [saving, setSaving] = useState(false);
  const [refreshing, setRefreshing] = useState(false);
  const [obligations, setObligations] = useState<Record<string, string>>({});
  const [flowComments, setFlowComments] = useState<Record<string, string>>({});
  const busy = isProcessing || saving;
  const hasFlowComments = Object.values(flowComments).some(value => value.length > 0);
  const needsGeneralReason = action === 'apply' || action === 'retryDispatch' || action === 'revert';
  const guard = useUnsavedChangesGuard(isOpen && (isApprovalDecision || needsGeneralReason) && (comment.length > 0 || hasFlowComments || Object.values(obligations).some(Boolean)), busy,
    { blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false, preventExitWhileSaving: true });
  useEffect(() => {
    if (!isOpen) return;
    closeResult.current = null;
    setFlowComments({});
    setObligations({});
    setDrawerOpen(true);
  }, [action, isOpen, task?.id]);
  if (!isOpen || !action || !freshTask) return null;

  const direct = freshTask.executor === 'Api';
  const meta = direct && action === 'retryDispatch'
    ? { ...ACTION_METAS.retryDispatch, title: 'Reintentar aplicación', helperText: 'Se validará la propuesta y se intentará aplicar el cambio ahora.' }
    : direct && action === 'revert'
    ? { ...ACTION_METAS.revert, title: 'Retirar propuesta', label: 'Retirar', helperText: 'La propuesta quedará en el historial sin aplicar el cambio.' }
    : ACTION_METAS[action];
  const requiresComment = meta.requireComment;
  const flows = freshTask.approvalRequirements;
  const eligible = flows.filter(flow => flow.workflowId && (action === 'approve' ? flow.canApprove : flow.canReject));
  const ready = !isApprovalDecision || Boolean(detail.data && !detail.isError);
  const multipleApprovals = eligible.length > 1 && (action === 'approve' || eligible.some(flow => flow.eligibleObligationIds?.length));
  const canSubmit = operationAllowed && ready && !busy
    && (!needsGeneralReason || Boolean(dispatchReasonMode && (dispatchReasonMode !== 'Required' || comment.trim()) && comment.length <= 4000))
    && (!isApprovalDecision || eligible.length > 0);
  const targetFor = (flow?: ApprovalFlow) => approvalDecisionTarget(flow, obligations[flow?.workflowId ?? ''] ?? '');
  const canDecideFlow = (flow?: ApprovalFlow, decisionComment = comment) =>
    (!requiresComment || Boolean(decisionComment.trim())) && (!flow?.eligibleObligationIds?.length || Boolean(targetFor(flow)));
  const decisionAvailability = approvalDecisionAvailability(flows, {
    canApprove: freshTask.decisionCapability.canApprove,
    canReject: freshTask.decisionCapability.canReject,
    blockReason: freshTask.decisionCapability.blockReason || undefined,
  });
  const decisionBlockReason = decisionAvailability.blockReason || 'En espera de un aprobador elegible.';
  const close = () => { if (!busy) void guard.discardThen(() => {
    closeResult.current = 'cancel';
    setDrawerOpen(false);
  }); };
  const completeClose = () => {
    const result = closeResult.current;
    closeResult.current = null;
    if (result === 'completed') onCompleted?.();
    else if (result === 'cancel') onCancel();
  };
  const submit = async (workflowId?: string, decisionComment = comment) => {
    if (!canSubmit || submitting.current) return;
    if (action === 'approve' && !eligible.some(flow => flow.workflowId === workflowId)) return;
    const flow = eligible.find(item => item.workflowId === workflowId);
    if (!canDecideFlow(flow, decisionComment)) return;
    submitting.current = true; setSaving(true);
    try {
      if (await onConfirm(workflowId, eligible.find(flow => flow.workflowId === workflowId)?.currentLevel ?? undefined, decisionComment.trim(), targetFor(flow))) {
        guard.markSaved();
        closeResult.current = 'completed';
        setDrawerOpen(false);
      }
    }
    finally { submitting.current = false; setSaving(false); }
  };

  return (
    <OperationalDrawerLayout open={drawerOpen} onClose={close} onCloseComplete={completeClose} title={meta.title}
      headerActions={isApprovalDecision && <RefreshButton label="Actualizar solicitud" disabled={busy} loading={refreshing}
        onRefresh={() => { if (!refreshing) { setRefreshing(true); void detail.refetch().finally(() => setRefreshing(false)); } }} />}
      heading={freshTask.displayTitle}
      subtitle={freshTask.operationTranslated}
      width={isApprovalDecision ? 'standard' : 'compact'}
      contentTabLabel={isApprovalDecision ? 'Solicitud y decisión' : 'Confirmación'}
      isSubmitting={busy}
      footer={<>
          <Button
            variant="ghost"
            onClick={close}
            disabled={busy}
          >
            Cancelar
          </Button>
          {isApprovalDecision && !multipleApprovals && eligible.length > 0 && <ApprovalDecisionButtons
            canApprove={action === 'approve' && canSubmit && canDecideFlow(eligible[0])} canReject={action === 'reject' && canSubmit && canDecideFlow(eligible[0])} busy={busy}
            showApprove={action === 'approve'} showReject={action === 'reject'}
            onApprove={() => void submit(eligible[0]?.workflowId ?? undefined)}
            onReject={() => void submit(eligible[0]?.eligibleObligationIds?.length ? eligible[0].workflowId ?? undefined : undefined)} />}
          {!isApprovalDecision && <Button
            variant={meta.isDestructive ? 'error' : 'primary'}
            onClick={() => void submit()}
            disabled={!canSubmit}
            loading={busy}
          >
            {busy && (action === 'apply' || action === 'retryDispatch') ? 'Enviando…' : meta.label}
          </Button>}
      </>}>
      <FormLayout>
        {meta.helperText && <p className="text-sm text-secondary-color">{meta.helperText}</p>}
        {needsGeneralReason && (dispatchReasonMode
          ? <OperationReasonField id="model-dispatch-reason" mode={dispatchReasonMode} requiredByApproval={false}
              value={comment} onChange={onCommentChange} disabled={busy} />
          : <p className="text-sm text-secondary-color">No se pudo consultar la regla de Motivo.</p>)}
        {isApprovalDecision && <>
          <ApprovalReviewContent context={detail.data?.changeContext} flows={flows}
            loading={detail.isPending} error={detail.isError} showDecisionBlockReason={eligible.length > 0}
            showPolicyNames={false}
            rejectionSourceType={action === 'reject' ? 'Model' : undefined}
            renderFlowAction={flow => multipleApprovals && (action === 'approve' ? flow.canApprove : flow.canReject) && flow.workflowId
              ? <><ApprovalObligationSelect flow={flow} value={obligations[flow.workflowId] ?? ''} disabled={busy}
                  onChange={id => setObligations(current => ({ ...current, [flow.workflowId!]: id }))} />
                <ApprovalDecisionControls
                  idPrefix={`model-change-${flow.workflowId}`}
                  comment={flowComments[flow.workflowId] ?? ''}
                  onCommentChange={value => setFlowComments(current => ({ ...current, [flow.workflowId!]: value }))}
                  commentLabel={requiresComment ? 'Motivo' : 'Observaciones (opcional)'}
                  commentAriaLabel={`${requiresComment ? 'Motivo' : 'Observaciones'} para ${flow.operationLabel}`}
                  commentRequired={requiresComment}
                  canApprove={action === 'approve' && canSubmit && canDecideFlow(flow)}
                  canReject={action === 'reject' && canSubmit && canDecideFlow(flow, flowComments[flow.workflowId] ?? '')}
                  busy={busy}
                  canEditComment
                  showApprove={action === 'approve'} showReject={action === 'reject'}
                  commentRows={2}
                  buttonsClassName="justify-end"
                  onApprove={() => void submit(flow.workflowId!, flowComments[flow.workflowId!] ?? '')}
                  onReject={() => void submit(flow.workflowId!, flowComments[flow.workflowId!] ?? '')}
                /></>
              : null}
            resources={detail.data?.resources ?? []} onNavigate={target => {
          if (busy) return;
          void guard.discardThen(async () => {
            if (beforeNavigate && !await beforeNavigate()) return;
            onCommentChange('');
            setFlowComments({});
            navigate(target.to, { state: target.state, replace: false });
          });
        }}>
            {!multipleApprovals && <><ApprovalObligationSelect flow={eligible[0]} value={obligations[eligible[0]?.workflowId ?? ''] ?? ''} disabled={busy}
              onChange={id => setObligations(current => ({ ...current, [eligible[0]?.workflowId ?? '']: id }))} />
              <ApprovalDecisionControls idPrefix="model-change" comment={comment} onCommentChange={onCommentChange}
              commentLabel={action === 'approve' ? 'Observaciones (opcional)' : 'Motivo'}
              commentAriaLabel={action === 'approve' ? 'Observaciones (opcional)' : 'Motivo'} commentRequired={requiresComment}
              canApprove={ready && action === 'approve' && eligible.length > 0}
              canReject={ready && action === 'reject' && eligible.length > 0} busy={busy}
              canEditComment={eligible.length > 0 || comment.length > 0}
              decisionBlockReason={!detail.isPending && eligible.length === 0 ? decisionBlockReason : undefined}
              showButtons={false} onApprove={() => {}} onReject={() => {}} /></>}
          </ApprovalReviewContent>
        </>}
      </FormLayout>
    </OperationalDrawerLayout>
  );
};
