import { useState } from 'react';
import type { ApprovalDecisionTarget } from '@/shared/governed-operations/approvalFlow';
import { ApprovalObligationSelect, approvalDecisionTarget } from '@/shared/governed-operations/ApprovalObligationSelect';
import { useAccessRemediationTaskDetailQuery } from '../../hooks/useAccessRemediationTaskDetailQuery';
import { ChangeReviewSection } from '@/shared/governed-operations/ChangeReviewSection';
import { ApprovalFlowSummary } from '@/shared/governed-operations/ApprovalFlowSummary';
import { ApprovalRejectionNotice } from '@/shared/governed-operations/ApprovalRejectionNotice';
import { ApprovalDecisionButtons } from '@/shared/governed-operations/ApprovalDecisionButtons';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import React, { useEffect } from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { Label } from '@/components/ui/label';
import { Input } from '@/components/ui/input';
import { LabeledCheckbox } from '@/components/ui/checkbox';
import { Textarea } from '@/components/ui/textarea';
import { DateTimePicker } from '@/components/ui/DatePicker';
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select';
import type {
  AccessRemediationActionDialogState,
  AccessRemediationActionForm,
  AccessRemediationActionKind,
} from '../../domain/accessRemediationTask.types';
import type { ResponsibleUserOption } from '../../hooks/useAccessRemediationTaskActions';
import { remediationQueuePresentation } from '../../domain/accessRemediationTask.presentation';

export interface AccessRemediationActionDialogProps {
  dialog: AccessRemediationActionDialogState | null;
  form: AccessRemediationActionForm;
  responsibleUsers: ResponsibleUserOption[];
  businessTimeZone?: string;
  dispatchReasonMode?: OperationReasonMode;
  isProcessing?: boolean;
  onChange: (patch: Partial<AccessRemediationActionForm>) => void;
  onCancel: () => void;
  onSubmit: (workflowId?: string, expectedLevel?: number, target?: ApprovalDecisionTarget) =>
    void | boolean | Promise<void | boolean | undefined>;
}

const ACTION_TITLES: Partial<Record<AccessRemediationActionKind, string>> = {
  assign: 'Asignar responsable',
  'provide-reason': 'Registrar Motivo',
  approve: 'Aprobar operación',
  reject: 'Rechazar operación',
  queue: 'Enviar operación al Worker',
  observe: 'Consultar acceso sin modificar',
  'resolve-manual': 'Resolver fallo manual',
  'recover-sap': 'Resolver resultado SAP',
  manual: 'Registrar ejecución manual',
  exception: 'Registrar excepción temporal',
  'verify-success': 'Registrar verificación manual correcta',
  'verify-failure': 'Registrar verificación manual fallida',
  reopen: 'Reabrir operación',
  recalculate: 'Recalcular operación',
};

const ACTION_SUBMIT_LABELS: Partial<Record<AccessRemediationActionKind, string>> = {
  assign: 'Asignar',
  'provide-reason': 'Guardar',
  approve: 'Aprobar',
  reject: 'Rechazar',
  queue: 'Enviar al Worker',
  observe: 'Solicitar consulta',
  'resolve-manual': 'Resolver',
  'recover-sap': 'Resolver',
  manual: 'Registrar ejecución',
  exception: 'Registrar excepción',
  'verify-success': 'Registrar verificación',
  'verify-failure': 'Registrar fallo',
  reopen: 'Reabrir',
  recalculate: 'Recalcular',
};

function parseDateTime(val?: string): { date?: Date; time: string } {
  if (!val || !val.trim()) {
    return { date: undefined, time: '23:59' };
  }
  const d = new Date(val);
  if (isNaN(d.getTime())) {
    return { date: undefined, time: '23:59' };
  }
  const hours = String(d.getHours()).padStart(2, '0');
  const minutes = String(d.getMinutes()).padStart(2, '0');
  return { date: d, time: `${hours}:${minutes}` };
}

function formatDateTime(date?: Date, timeStr: string = '23:59'): string {
  if (!date) return '';
  const year = date.getFullYear();
  const month = String(date.getMonth() + 1).padStart(2, '0');
  const day = String(date.getDate()).padStart(2, '0');
  const [hours = '23', minutes = '59'] = timeStr.split(':');
  return `${year}-${month}-${day}T${hours.padStart(2, '0')}:${minutes.padStart(2, '0')}:00`;
}

export const AccessRemediationActionDialog: React.FC<AccessRemediationActionDialogProps> = ({
  dialog,
  form,
  responsibleUsers,
  businessTimeZone = 'UTC',
  dispatchReasonMode,
  isProcessing = false,
  onChange,
  onCancel,
  onSubmit,
}) => {
  const isDecision = dialog?.action === 'approve' || dialog?.action === 'reject';
  const detail = useAccessRemediationTaskDetailQuery(dialog?.task.id ?? null, isDecision);
  const flow = detail.data?.approvalFlow;
  const [obligationId, setObligationId] = useState('');
  const target = approvalDecisionTarget(flow, obligationId);
  const decisionReady = Boolean(detail.data && !detail.isError && !detail.isFetching && flow?.workflowId
    && (dialog?.action === 'approve' ? flow.canApprove : flow.canReject));
  useEffect(() => {
    if (!dialog || dialog.action === 'detail') return;
    const handleKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); onCancel(); }
    };
    window.addEventListener('keydown', handleKey);
    return () => window.removeEventListener('keydown', handleKey);
  }, [dialog, onCancel]);
  if (!dialog || dialog.action === 'detail') return null;

  const { action, task } = dialog;
  const queuePresentation = action === 'queue' ? remediationQueuePresentation(task) : null;
  const title = queuePresentation?.title ?? ACTION_TITLES[action] ?? 'Acción de remediación';
  const submitLabel = queuePresentation?.label ?? ACTION_SUBMIT_LABELS[action] ?? 'Confirmar';

  const isDestructive = action === 'reject' || action === 'verify-failure';

  const showComment = [
    'approve',
    'reject',
    'observe',
    'resolve-manual',
    'recover-sap',
    'manual',
    'exception',
    'verify-success',
    'verify-failure',
    'reopen',
  ].includes(action);

  const isCommentRequired = action !== 'approve';

  const commentLabel =
    action === 'approve'
      ? 'Observaciones (opcional)'
      : action === 'reject' ? 'Motivo'
        : action === 'exception'
          ? 'Justificación de la excepción'
          : action === 'queue'
            ? 'Justificación para la ejecución'
            : 'Comentario o motivo';

  // Validación de formulario
  let isSubmitDisabled = (isDecision && Boolean(flow?.eligibleObligationIds?.length) && !target) || isProcessing || (isDecision && !decisionReady);
  if ((action === 'queue' || action === 'recalculate') && (!dispatchReasonMode || (dispatchReasonMode === 'Required' && !form.comment.trim()) || form.comment.length > 4000)) {
    isSubmitDisabled = true;
  }
  if (action === 'provide-reason' && (!task.canSupplyOperationReason || !task.rowVersion || !form.comment.trim() || form.comment.length > 4000)) {
    isSubmitDisabled = true;
  }
  if (action === 'assign' && (!form.responsibleSysUserId || !dispatchReasonMode
    || (dispatchReasonMode === 'Required' && !form.comment.trim()) || form.comment.length > 4000)) {
    isSubmitDisabled = true;
  }
  if (showComment && isCommentRequired && !form.comment.trim()) {
    isSubmitDisabled = true;
  }
  if (action === 'manual' && task.requiresEvidence && !form.evidenceReference.trim()) {
    isSubmitDisabled = true;
  }
  if (action === 'manual' && !form.resultSummary.trim()) {
    isSubmitDisabled = true;
  }
  if (action === 'exception' && form.comment.trim().length < 10) {
    isSubmitDisabled = true;
  }
  if (action === 'exception' && !form.expiresAt) {
    isSubmitDisabled = true;
  }
  if (action === 'queue' && Boolean(task.retryBlockReason)) {
    isSubmitDisabled = true;
  }
  if ((action === 'recover-sap' || action === 'resolve-manual') && (!form.remoteExecutionFinished || !form.evidenceReference.trim()
    || form.evidenceReference.length > 1000 || !form.comment.trim() || form.comment.length > 4000)) {
    isSubmitDisabled = true;
  }

  return (
    <div
      className="fixed inset-0 z-[1000] flex items-center justify-center bg-black/60 backdrop-blur-xs p-4 animate-in fade-in duration-150"
      onClick={onCancel}
    >
      <div
        className={`w-full ${action === 'approve' || action === 'reject' ? 'max-w-3xl max-h-[90vh] overflow-y-auto' : 'max-w-lg'} rounded-xl border border-soft bg-background p-6 shadow-2xl flex flex-col gap-4 animate-in zoom-in-95 duration-150`}
        onClick={(e) => e.stopPropagation()}
        role="dialog"
        aria-modal="true"
        aria-label={title}
      >
        <div className="space-y-1">
          <span className="text-xs font-bold uppercase tracking-wider text-secondary-color">
            Operación #{task.taskNumber}
          </span>
          <h3 className="text-base font-bold text-primary-color">{title}</h3>
          <p className="text-xs text-secondary-color break-words">
            {task.operationLabel} · {task.person || 'Sin identidad'} (
            {task.account || 'Sin cuenta'}) · {task.application || 'Sin aplicación'}
          </p>
        </div>

        {isDecision && <>
          <ChangeReviewSection context={detail.data?.changeContext} loading={detail.isPending} error={detail.isError} />
          {flow && <ApprovalFlowSummary flow={flow} />}
          {action === 'reject' && <ApprovalRejectionNotice sourceType="Access" />}
        </>}

        {action === 'recalculate' && (
          <p className="text-sm text-secondary-color">
            Actualiza el plan de esta operación con la configuración vigente. Conserva el destino
            y aplica las aprobaciones y el modo de despacho correspondientes antes de ejecutarla.
          </p>
        )}

        {action === 'observe' && (
          <div className="rounded-lg border border-soft bg-background-muted/40 p-3 text-xs text-secondary-color leading-relaxed">
            Consulta el estado actual mediante el Conector y guarda evidencia nueva. No otorga,
            revoca ni genera modificaciones. El fallo histórico se conserva. Cualquier cambio
            posterior requiere una operación gobernada con el modelo, las fuentes y las
            aprobaciones vigentes.
          </div>
        )}

        {action === 'resolve-manual' && (
          <p className="text-sm text-secondary-color">
            Confirme que la ejecución manual terminó y aporte su evidencia. El Worker consultará
            el acceso y cerrará la tarea si confirma el destino. Conserva el resultado negativo;
            no modifica accesos ni marca el hallazgo como remediado.
          </p>
        )}

        {(action === 'verify-success' || action === 'verify-failure') && (
          <div className="rounded-lg border border-soft bg-background-muted/40 p-3 text-xs text-secondary-color leading-relaxed">
            Esta acción registra su verificación manual; no consulta el Conector ni modifica el
            acceso externo. Indique en el comentario qué comprobó y la evidencia utilizada.
          </div>
        )}

        {action === 'recover-sap' && (
          <p className="text-xs text-secondary-color">
            Confirme con el administrador SAP que la llamada anterior terminó. Un tiempo de espera
            agotado o una lectura de roles no bastan. El Worker hará una consulta nueva y resolverá
            el bloqueo si conserva el mismo destino. No repetirá la asignación ni cambiará el fallo histórico.
          </p>
        )}

        {action === 'queue' && task.retryBlockReason && (
          <InlineCallout tone="danger" size="sm">
            <strong>Bloqueo de reintento:</strong> {task.retryBlockReason}
          </InlineCallout>
        )}

        <div className="space-y-3">
          {action === 'recover-sap' && (
            <LabeledCheckbox label="Confirmé que la llamada SAP anterior terminó"
              labelClassName="text-primary-color" checked={form.remoteExecutionFinished}
              onCheckedChange={(checked) => onChange({ remoteExecutionFinished: checked })}
              disabled={isProcessing} />
          )}
          {action === 'resolve-manual' && (
            <LabeledCheckbox label="Confirmé que la ejecución manual terminó y no quedan acciones externas en curso"
              labelClassName="text-primary-color" checked={form.remoteExecutionFinished}
              onCheckedChange={(checked) => onChange({ remoteExecutionFinished: checked })}
              disabled={isProcessing} />
          )}
          {action === 'assign' && (
            <div className="space-y-1.5">
              <Label required>Usuario del Sistema responsable</Label>
              <Select
                value={form.responsibleSysUserId}
                onValueChange={(val) => onChange({ responsibleSysUserId: val })}
              >
                <SelectTrigger className="w-full">
                  <SelectValue placeholder="Seleccionar responsable" />
                </SelectTrigger>
                <SelectContent>
                  {responsibleUsers.map((user) => (
                    <SelectItem key={user.id} value={user.id}>
                      {user.displayName || user.username}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
          )}

          {action === 'manual' && (
            <div className="space-y-1.5">
              <Label required>Resultado de la ejecución</Label>
              <Textarea
                key={`${task.id}:${action}:resultSummary`}
                rows={2}
                defaultValue={form.resultSummary}
                onChange={(e) => onChange({ resultSummary: e.target.value })}
                placeholder="Detalle el resultado obtenido..."
                disabled={isProcessing}
                className="w-full"
              />
            </div>
          )}

          {(action === 'manual' || action === 'recover-sap' || action === 'resolve-manual') && (
            <div className="space-y-1.5">
              <Label htmlFor="remediation-evidence" required={task.requiresEvidence || action === 'recover-sap' || action === 'resolve-manual'}>
                Referencia de evidencia
              </Label>
              <Input
                key={`${task.id}:${action}:evidenceReference`}
                id="remediation-evidence"
                maxLength={action === 'recover-sap' || action === 'resolve-manual' ? 1000 : undefined}
                defaultValue={form.evidenceReference}
                onChange={(e) => onChange({ evidenceReference: e.target.value })}
                placeholder="Ticket, archivo, URL o identificador verificable"
                disabled={isProcessing}
                className="w-full"
              />
            </div>
          )}

          {action === 'exception' && (() => {
            const { date, time } = parseDateTime(form.expiresAt);
            return (
              <div className="space-y-2">
                <div className="flex items-center justify-between text-xs text-secondary-color">
                  <span className="font-medium text-primary-color">Vencimiento de la excepción</span>
                  <span className="text-[11px] text-secondary-color/80">Zona: {businessTimeZone}</span>
                </div>
                <DateTimePicker
                  date={date}
                  onDateChange={(newDate) => onChange({ expiresAt: formatDateTime(newDate, time) })}
                  time={time}
                  onTimeChange={(newTime) => onChange({ expiresAt: formatDateTime(date, newTime) })}
                  datePlaceholder="Seleccionar fecha"
                  fromDate={new Date()}
                  disabled={isProcessing}
                  required
                />
              </div>
            );
          })()}

          {(action === 'queue' || action === 'recalculate' || action === 'assign') && (dispatchReasonMode
            ? <OperationReasonField id="remediation-dispatch-reason" mode={dispatchReasonMode} requiredByApproval={false} value={form.comment}
              onChange={value => onChange({ comment: value })} disabled={isProcessing} />
            : <p className="text-sm text-secondary-color">No se pudo consultar la regla de Motivo.</p>)}
          {action === 'provide-reason' && <>
            <p className="text-sm text-secondary-color">La aprobación de esta operación derivada requiere un Motivo. El cambio de origen conservará su historial.</p>
            <OperationReasonField id="remediation-origin-reason" mode="Required" requiredByApproval value={form.comment}
              onChange={value => onChange({ comment: value })} disabled={isProcessing} />
          </>}
          {isDecision && <ApprovalObligationSelect flow={flow} value={obligationId} disabled={isProcessing} onChange={setObligationId} />}
          {showComment && (
            <div className="space-y-1.5">
              <Label htmlFor="remediation-comment" required={isCommentRequired}>
                {commentLabel}
              </Label>
              <Textarea
                key={`${task.id}:${action}:comment`}
                id="remediation-comment"
                maxLength={action === 'recover-sap' || action === 'resolve-manual' ? 4000 : undefined}
                rows={3}
                defaultValue={form.comment}
                onChange={(e) => onChange({ comment: e.target.value })}
                placeholder="Ingrese sus observaciones o motivo..."
                disabled={isProcessing}
                className="w-full"
              />
            </div>
          )}
        </div>

        <div className="flex justify-end gap-2 pt-2">
          <Button
            variant="ghost"
            onClick={onCancel}
            disabled={isProcessing}
          >
            Cancelar
          </Button>
          {isDecision ? <ApprovalDecisionButtons
            canApprove={action === 'approve' && !isSubmitDisabled}
            canReject={action === 'reject' && !isSubmitDisabled} busy={isProcessing}
            showApprove={action === 'approve'} showReject={action === 'reject'}
            onApprove={() => { if (!isSubmitDisabled) void onSubmit(flow?.workflowId ?? undefined, flow?.currentLevel ?? undefined, target); }}
            onReject={() => { if (!isSubmitDisabled) void onSubmit(flow?.workflowId ?? undefined, flow?.currentLevel ?? undefined, target); }}
          /> : <Button
            variant={isDestructive ? 'error' : 'primary'}
            onClick={() => { if (!isSubmitDisabled) void onSubmit(flow?.workflowId ?? undefined, flow?.currentLevel ?? undefined, target); }}
            disabled={isSubmitDisabled}
            loading={isProcessing}
          >
            {submitLabel}
          </Button>}
        </div>
      </div>
    </div>
  );
};
