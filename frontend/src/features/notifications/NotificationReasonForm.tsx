import { useId } from 'react';
import { Button } from '@/components/ui/button';
import { Textarea } from '@/components/ui/textarea';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import type { NotificationReasonDraft } from './notificationTypes';

export function NotificationReasonForm({ draft, version, busy, blocked, onDraftChange, onRegister }: {
  draft: NotificationReasonDraft | null;
  version: string | null;
  busy: boolean;
  blocked: boolean;
  onDraftChange: (draft: NotificationReasonDraft | null) => void;
  onRegister: (draft: NotificationReasonDraft) => void;
}) {
  const id = useId();
  if (!version) return draft && <Textarea aria-label="Motivo sin enviar" readOnly value={draft.text} />;
  const versionChanged = Boolean(draft && draft.rowVersion !== version);
  const canRegister = !busy && !blocked && !versionChanged && Boolean(draft?.text.trim());
  return <form className="flex flex-col gap-3" aria-label="Registrar Motivo" onSubmit={event => {
    event.preventDefault();
    if (canRegister && draft) onRegister(draft);
  }}>
    <OperationReasonField id={id} mode="Required" requiredByApproval value={draft?.text ?? ''} disabled={busy}
      onChange={text => onDraftChange(text ? { text, rowVersion: draft?.rowVersion ?? version } : null)} />
    {versionChanged && <div className="flex flex-wrap items-center gap-2">
      <p role="status" className="m-0 text-sm text-secondary-color">La tarea cambió. Revisá los datos actualizados antes de registrar el Motivo.</p>
      <Button type="button" variant="outline" size="sm" disabled={busy || blocked}
        onClick={() => draft && onDraftChange({ ...draft, rowVersion: version })}>Usar versión actual</Button>
    </div>}
    <Button type="submit" className="self-start" disabled={!canRegister}>Registrar Motivo</Button>
  </form>;
}
