import { useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';

export function BulkDispatchReasonModal({ count, mode, localRetry, onClose, onSubmit, title = 'Enviar operaciones al Worker', submitLabel = 'Enviar al Worker' }: {
  count: number;
  localRetry?: boolean;
  mode?: OperationReasonMode;
  onClose: () => void;
  onSubmit: (reason: string | null) => Promise<void>;
  title?: string;
  submitLabel?: string;
}) {
  const [reason, setReason] = useState('');
  const [saving, setSaving] = useState(false);
  const submitting = useRef(false);
  const guard = useUnsavedChangesGuard(reason !== '', saving, {
    registerBeforeClose: false, blockStateChanges: true, blockSearchChanges: true, preventExitWhileSaving: true,
  });
  const close = () => { void guard.discardThen(onClose); };
  const submit = async () => {
    if (submitting.current || !mode || (mode === 'Required' && !reason.trim()) || reason.length > 4000) return;
    submitting.current = true;
    setSaving(true);
    try { await onSubmit(reason.trim() || null); guard.markSaved(); onClose(); }
    catch { /* La mutación informa el error y conserva el borrador. */ }
    finally { submitting.current = false; setSaving(false); }
  };
  return <ActionModalLayout open title={title} onClose={close} isSubmitting={saving}
    footer={<><Button type="button" variant="ghost" onClick={close} disabled={saving}>Cancelar</Button>
      <Button type="button" onClick={() => void submit()} disabled={saving || !mode || (mode === 'Required' && !reason.trim()) || reason.length > 4000}>
        {submitLabel}
      </Button></>}>
    <p className="text-sm text-primary-color">{localRetry
      ? `¿Confirmás reintentar la aplicación de ${count} ${count === 1 ? 'cambio local' : 'cambios locales'}? Cada cambio se aplicará por separado.`
      : `¿Confirmás enviar ${count} ${count === 1 ? 'operación' : 'operaciones'} al Worker?`}</p>
    {mode ? <OperationReasonField id="bulk-dispatch-reason" mode={mode} requiredByApproval={false} value={reason} onChange={setReason} disabled={saving} />
      : <p className="text-sm text-secondary-color">No se pudo consultar la regla de Motivo.</p>}
  </ActionModalLayout>;
}
