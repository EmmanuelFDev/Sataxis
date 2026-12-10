import { useId, useRef, useState, type ReactNode } from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { useToastNotification } from '@/shared/hooks/useToastNotification';

interface ApplicationDefinitionDialogProps {
  title: string;
  subtitle?: string;
  children: ReactNode;
  onCancel: () => void;
  onSave: () => void | Promise<void>;
  saveLabel?: string;
  feedback?: ReactNode;
}

export function ApplicationDefinitionDialog({ title, subtitle, children, onCancel, onSave, saveLabel = 'Guardar', feedback }: ApplicationDefinitionDialogProps) {
  const formId = useId();
  const submitting = useRef(false);
  const [busy, setBusy] = useState(false);
  const { notifyError } = useToastNotification();
  const [submitted, setSubmitted] = useState(false);
  const close = () => { if (!submitting.current) onCancel(); };
  async function save() {
    if (submitting.current) return;
    submitting.current = true;
    setBusy(true);
    setSubmitted(false);
    try { await onSave(); }
    catch (reason) { notifyError(reason instanceof Error ? reason.message : 'No se pudo guardar el cambio.'); }
    finally { submitting.current = false; setBusy(false); setSubmitted(true); }
  }
  return <ActionModalLayout open onClose={close} title={title} subtitle={subtitle}
    modalWidth="medium" isSubmitting={busy}
    footer={<><Button type="button" variant="noStyle" size="md" className="text-xs font-semibold text-secondary-color hover:text-primary-color px-2" onClick={close} disabled={busy}>Cancelar</Button>
      <Button type="submit" variant="primary" size="md" form={formId} disabled={busy}>{saveLabel}</Button></>}>
    <form id={formId} onSubmit={event => { event.preventDefault(); void save(); }}>
      <fieldset disabled={busy} className="min-w-0">{children}</fieldset>
      {submitted && feedback}
    </form>
  </ActionModalLayout>;
}
