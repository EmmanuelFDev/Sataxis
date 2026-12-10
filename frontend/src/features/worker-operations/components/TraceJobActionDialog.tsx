import { useRef, useState } from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useGeneralOperationReasonMode } from '@/features/access-approval-policy/hooks/useGeneralOperationReasonMode';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import type { EntityId } from '@/shared/entityId';
import type { TraceQueueAction } from '../hooks/useTraceJobSelection';

export function TraceJobActionDialog({ action, ids, onConfirm, onClose }: {
  action: TraceQueueAction;
  ids: EntityId[];
  onConfirm: (reason: string) => Promise<void>;
  onClose: () => void;
}) {
  const [reason, setReason] = useState('');
  const reasonMode = useGeneralOperationReasonMode();
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const submitting = useRef(false);
  const guard = useUnsavedChangesGuard(reason !== '', saving, {
    blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false, preventExitWhileSaving: true,
  });
  const label = { retry: 'Reintentar', pause: 'Pausar', resume: 'Reanudar', cancel: 'Cancelar' }[action];
  const close = () => { if (!submitting.current) void guard.discardThen(onClose); };
  const submit = async () => {
    if (submitting.current) return;
    if (!reasonMode.isReady) return;
    if (reasonMode.mode === 'Required' && !reason.trim()) { setError('Indique un motivo.'); return; }
    submitting.current = true; setSaving(true);
    try { await onConfirm(reason.trim()); guard.markSaved(); onClose(); }
    catch (failure) { setError(failure instanceof Error ? failure.message : 'No se pudo aplicar la acción.'); }
    finally { submitting.current = false; setSaving(false); }
  };
  return <ActionModalLayout open title={`${label} trabajos`} subtitle={`${ids.length} trabajos seleccionados`}
    onClose={close} isSubmitting={saving} modalWidth="compact" footer={<div className="flex justify-end gap-2">
      <Button variant="ghost" onClick={close} disabled={saving}>Volver</Button>
      <Button variant="primary" onClick={() => void submit()} disabled={saving || !reasonMode.isReady}>{label}</Button>
    </div>}>
    <p className="text-sm text-secondary-color">{action === 'cancel'
      ? 'Cancelar no revierte cambios ya aplicados. En los trabajos activos se solicita la cancelación.'
      : action === 'pause' ? 'Los trabajos activos se pausan cuando alcanzan un punto seguro.'
      : action === 'resume' ? 'Se retiran las pausas operativas. Se conservan fechas y aprobaciones.'
      : 'Se reintentan sólo los trabajos seleccionados. Se conservan el historial y los controles de ejecución.'}</p>
    <OperationReasonField id="trace-job-action-reason" mode={reasonMode.mode ?? 'Hidden'}
      requiredByApproval={false} value={reason} onChange={value => { setReason(value); setError(''); }}
      error={error} disabled={saving} />
  </ActionModalLayout>;
}
