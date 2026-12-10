import { useRef, useState } from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { LabeledCheckbox } from '@/components/ui/checkbox';
import { Textarea } from '@/components/ui/textarea';
import { FormLayout } from '@/shared/ui/FormLayout';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import type { WorkerQueueItem } from '../../domain/workerOperation.types';
import { useResolveExternalOutcome } from '../../hooks/useResolveExternalOutcome';

export function ResolveExternalOutcomeDialog({ item, onClose }: { item: WorkerQueueItem; onClose: () => void }) {
  // Conservar la versión elegida aunque la cola se refresque mientras se escribe.
  const initial = useRef(item);
  const [reason, setReason] = useState('');
  const [evidence, setEvidence] = useState('');
  const [acknowledged, setAcknowledged] = useState(false);
  const [error, setError] = useState('');
  const submitting = useRef(false);
  const recovery = useResolveExternalOutcome();
  const guard = useUnsavedChangesGuard(reason !== '' || evidence !== '' || acknowledged, recovery.isPending, {
    blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false, preventExitWhileSaving: true,
  });
  const close = () => { if (!submitting.current) void guard.discardThen(onClose); };
  const confirm = async () => {
    if (submitting.current) return;
    if (!reason.trim() || reason.trim().length > 4000 || !evidence.trim() || !acknowledged) {
      setError('Indique el motivo, la evidencia de finalización externa y confirme que la llamada anterior terminó.');
      return;
    }
    submitting.current = true;
    try {
      await recovery.mutateAsync({ id: initial.current.id, request: {
        rowVersion: initial.current.rowVersion ?? '', reason: reason.trim(), evidenceReference: evidence.trim(), remoteExecutionFinished: acknowledged,
      } });
      guard.markSaved();
      onClose();
    } catch (err) { setError(err instanceof Error ? err.message : 'No se pudo solicitar la resolución de la reserva.'); }
    finally { submitting.current = false; }
  };
  return <ActionModalLayout open onClose={close} title="Resolver reserva externa" isSubmitting={recovery.isPending}
    modalWidth="standard" footer={<div className="flex w-full justify-end gap-2">
      <Button variant="ghost" onClick={close} disabled={recovery.isPending}>Cancelar</Button>
      <Button variant="primary" onClick={() => void confirm()} disabled={recovery.isPending || !initial.current.rowVersion}>Consultar y resolver</Button>
    </div>}>
    <FormLayout>
      <p className="text-sm text-secondary-color">El Worker consultará el destino sin modificarlo. Si la consulta es válida, liberará la reserva del intento fallido. El fallo histórico se conserva; cualquier escritura requiere una operación gobernada nueva. Una lectura o el tiempo transcurrido no prueban que la llamada anterior haya terminado.</p>
      <FormLayout.Item label="Motivo" required error={error}>
        <Textarea value={reason} onChange={event => setReason(event.target.value)} rows={3} maxLength={4000}
          disabled={recovery.isPending} />
      </FormLayout.Item>
      <FormLayout.Item label="Evidencia de finalización externa" required>
        <Textarea value={evidence} onChange={event => setEvidence(event.target.value)} rows={2} maxLength={1000}
          disabled={recovery.isPending} />
      </FormLayout.Item>
      <LabeledCheckbox label="Comprobé que la llamada externa anterior terminó y no puede seguir modificando el destino"
        checked={acknowledged} onCheckedChange={checked => setAcknowledged(checked)} disabled={recovery.isPending} />
    </FormLayout>
  </ActionModalLayout>;
}
