import { useState } from 'react';
import { api } from '@/services/api';
import Button from '@/components/ui/AxisButton/Button';
import { Loader2 } from 'lucide-react';
import { cn } from '@/lib/utils';

export interface MailTemplatePreviewValue { subject: string; body: string }
export interface MailTemplatePreviewRequest { templateKey: string; subject: string; body: string; footer: string; publicBaseUrl: string }

export function useMailTemplatePreview(props: MailTemplatePreviewRequest) {
  const [preview, setPreview] = useState<MailTemplatePreviewValue | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [visible, setVisible] = useState(false);
  async function show() {
    setVisible(true);
    setBusy(true); setError(''); setPreview(null);
    try { setPreview(await api.raw<MailTemplatePreviewValue>('/api/configuration/mail/preview', { method: 'POST', body: JSON.stringify(props) })); }
    catch (failure) { setError(failure instanceof Error ? failure.message : 'No se pudo preparar la vista previa.'); }
    finally { setBusy(false); }
  }
  async function toggle() {
    if (visible) { setVisible(false); return; }
    await show();
  }
  return { preview, busy, error, visible, show, toggle };
}

export function MailTemplatePreviewResult({ preview, error, busy = false, visible = true, className }: {
  preview: MailTemplatePreviewValue | null;
  error: string;
  busy?: boolean;
  visible?: boolean;
  className?: string;
}) {
  if (!visible) return null;
  return <section className={cn('flex min-h-0 flex-col overflow-hidden rounded-2xl border border-zinc-200/80 bg-white text-primary-color shadow-[0_1px_2px_rgba(0,0,0,0.03)]', className)}>
    {busy && <div className="flex flex-1 items-center justify-center gap-2 text-sm text-secondary-color">
      <Loader2 className="size-4 animate-spin" aria-hidden="true" />
      Preparando vista previa…
    </div>}
    {!busy && error && <div className="flex flex-1 items-center justify-center px-6 text-center">
      <p role="alert" className="text-sm text-danger-color">{error}</p>
    </div>}
    {!busy && preview && <div aria-label="Vista previa del correo" className="flex min-h-0 flex-1 flex-col">
      <div className="shrink-0 border-b border-zinc-200/70 px-5 py-3.5">
        <p className="text-sm font-semibold">{preview.subject}</p>
        <p className="mt-0.5 text-xs text-secondary-color">Datos de ejemplo. No se envía ningún correo.</p>
      </div>
      <iframe title="Contenido del correo" sandbox="" srcDoc={preview.body} className="min-h-0 w-full flex-1 border-0 bg-white" />
    </div>}
  </section>;
}

export function MailTemplatePreview(props: MailTemplatePreviewRequest) {
  const state = useMailTemplatePreview(props);
  return <section className="mt-3 text-primary-color">
    <Button type="button" variant="ghost" size="md" disabled={state.busy} aria-pressed={state.visible} onClick={() => void state.toggle()}>Vista previa</Button>
    <MailTemplatePreviewResult preview={state.preview} error={state.error} visible={state.visible} />
  </section>;
}
