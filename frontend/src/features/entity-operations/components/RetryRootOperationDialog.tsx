import { useRef, useState } from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { OperationalDrawerLayout } from '@/shared/ui/Drawer';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useGeneralOperationReasonMode } from '@/shared/governed-operations/useGeneralOperationReasonMode';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';

export function RetryRootOperationDialog({ onConfirm, onCancel, onCompleted, allowed, action = 'retry' }: {
  onConfirm: (reason: string) => Promise<unknown>;
  onCancel: () => void;
  onCompleted: () => void;
  allowed: boolean;
  action?: 'retry' | 'pause' | 'resume' | 'cancel';
}) {
  const label = { retry: 'Reintentar', pause: 'Pausar', resume: 'Reanudar', cancel: 'Cancelar tarea' }[action];
  const [reason, setReason] = useState('');
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const submitting = useRef(false);
  const { notifyPromise } = useToastNotification();
  const reasonMode = useGeneralOperationReasonMode();
  const guard = useUnsavedChangesGuard(reason !== '', saving, {
    blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false, preventExitWhileSaving: true,
  });
  const close = () => { if (!submitting.current) void guard.discardThen(onCancel); };
  const submit = async () => {
    if (submitting.current || !allowed || !reasonMode
      || (reasonMode === 'Required' && !reason.trim()) || reason.length > 4000) return;
    submitting.current = true; setSaving(true); setError('');
    try {
      await notifyPromise(onConfirm(reasonMode === 'Hidden' ? '' : reason.trim()), {
        loading: action === 'retry' ? 'Solicitando el reintento…' : 'Solicitando la acción sobre la tarea…',
        success: action === 'retry' ? 'Se solicitó el reintento.' : 'Se solicitó la acción sobre la tarea.',
        errorMessage: action === 'retry' ? 'No se pudo solicitar el reintento' : 'No se pudo solicitar la acción sobre la tarea',
      }, { presentation: 'toast' });
      guard.markSaved(); onCompleted();
    }
    catch (err) { setError(err instanceof Error ? err.message : 'No se pudo solicitar la acción sobre la tarea.'); }
    finally { submitting.current = false; setSaving(false); }
  };
  const title = { retry: 'Reintentar operación', pause: 'Pausar tarea', resume: 'Reanudar tarea', cancel: 'Cancelar tarea' }[action];
  return <OperationalDrawerLayout open title={title} onClose={close} width="compact" isSubmitting={saving}
    subtitle={action === 'retry' ? 'Nueva ejecución de la operación principal' : 'Control de la operación principal'}
    contentTabLabel={action === 'retry' ? 'Reintento' : 'Confirmación'}
    footer={<><Button variant="ghost" onClick={close} disabled={saving}>Cancelar</Button>
      <Button onClick={() => void submit()} disabled={saving || !allowed || !reasonMode
        || (reasonMode === 'Required' && !reason.trim()) || reason.length > 4000}>{label}</Button></>}>
    {!allowed && <p role="status" className="text-sm text-secondary-color">La acción ya no está disponible. Revise el estado de la operación.</p>}
    {reasonMode ? <OperationReasonField id="retry-root-operation-reason" mode={reasonMode}
      requiredByApproval={false} value={reason} onChange={setReason} error={error} disabled={saving} />
      : <p className="text-sm text-secondary-color">No se pudo consultar la regla de Motivo.</p>}
    {reasonMode === 'Hidden' && error && <p role="alert" className="m-0 text-sm text-destructive">{error}</p>}
  </OperationalDrawerLayout>;
}
