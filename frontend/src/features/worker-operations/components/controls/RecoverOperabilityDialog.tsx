import { useResourcePermission } from '@/features/auth/AuthContext';
import { useId, useRef, useState } from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { LabeledCheckbox } from '@/components/ui/checkbox';
import { Textarea } from '@/components/ui/textarea';
import { FormLayout } from '@/shared/ui/FormLayout';
import { OperationalDrawerLayout } from '@/shared/ui/Drawer';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import type { WorkerQueueItem } from '../../domain/workerOperation.types';
import { useRecoverOperability } from '../../hooks/useRecoverOperability';

export function RecoverOperabilityDialog({ item, onClose, title = 'Permitir nuevos cambios', confirmLabel = 'Permitir nuevos cambios' }: {
  item: Pick<WorkerQueueItem, 'id' | 'rowVersion' | 'administrativeClosureScopeVersion'>; onClose: () => void; title?: string; confirmLabel?: string;
}) {
  // Conservar la versión elegida aunque la cola se refresque mientras se escribe.
  const initial = useRef(item);
  const reasonId = useId();
  const [reason, setReason] = useState('');
  const [acknowledged, setAcknowledged] = useState(false);
  const canCloseFollowUp = useResourcePermission('Worker.CloseAdministrative');
  const [closeFollowUp, setCloseFollowUp] = useState(false);
  const willCloseFollowUp = canCloseFollowUp && closeFollowUp;
  const [error, setError] = useState('');
  const submitting = useRef(false);
  const recovery = useRecoverOperability();
  const guard = useUnsavedChangesGuard(reason !== '' || acknowledged || closeFollowUp, recovery.isPending, {
    blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false, preventExitWhileSaving: true,
  });
  const close = () => { if (!submitting.current) void guard.discardThen(onClose); };
  const confirm = async () => {
    if (submitting.current) return;
    if (!reason.trim() || reason.trim().length > 4000 || !acknowledged) {
      setError('Indique un motivo (máximo 4000 caracteres) y confirme que se conserva el resultado técnico.');
      return;
    }
    submitting.current = true;
    try {
      await recovery.mutateAsync({
        id: initial.current.id, request: {
          rowVersion: initial.current.rowVersion ?? '', reason: reason.trim(), acknowledgeOpenIncidents: acknowledged,
          ...(willCloseFollowUp ? { closeFollowUp: true, scopeVersion: initial.current.administrativeClosureScopeVersion ?? '' } : {}),
        }
      });
      guard.markSaved();
      onClose();
    } catch (err) { setError(err instanceof Error ? err.message : 'No se pudo recuperar la operabilidad.'); }
    finally { submitting.current = false; }
  };
  return <OperationalDrawerLayout open onClose={close} title={title} isSubmitting={recovery.isPending}
    subtitle={willCloseFollowUp ? 'Habilitación y cierre administrativo del seguimiento' : 'Habilitación con seguimiento abierto'} contentTabLabel="Recuperación"
    width="standard" footer={<div className="flex w-full justify-end gap-2">
      <Button variant="ghost" onClick={close} disabled={recovery.isPending}>Cancelar</Button>
      <Button variant="primary" onClick={() => void confirm()} disabled={recovery.isPending || !initial.current.rowVersion}>{confirmLabel}</Button>
    </div>}>
    <FormLayout className='gap-2.5'>
      {/*       <p className="text-sm text-secondary-color">Permite nuevos cambios, cancela trabajos actuales sin iniciar.</p>*/}
      <FormLayout.Item label="Motivo" htmlFor={reasonId} required error={error}>
        <Textarea id={reasonId} aria-label="Motivo" value={reason} onChange={event => setReason(event.target.value)} rows={3} maxLength={4000}
          disabled={recovery.isPending} />
        <LabeledCheckbox label={willCloseFollowUp
          ? 'Entiendo que el cierre conserva los fallos y la evidencia y que esto no confirma el resultado en las plataformas'
          : 'Entiendo que las incidencias siguen abiertas y que esto no confirma el resultado en las plataformas'}
          checked={acknowledged} onCheckedChange={checked => setAcknowledged(checked)} disabled={recovery.isPending} />


      </FormLayout.Item>
      {canCloseFollowUp && <LabeledCheckbox label="Cerrar también el seguimiento de los fallos actuales"
        checked={closeFollowUp} onCheckedChange={setCloseFollowUp} disabled={recovery.isPending || !initial.current.administrativeClosureScopeVersion} />}
      {canCloseFollowUp && <p className="text-xs text-secondary-color">Cerrar el seguimiento conserva los fallos y la evidencia. Los accesos se mantienen como están.</p>}
    </FormLayout>
  </OperationalDrawerLayout>;
}
