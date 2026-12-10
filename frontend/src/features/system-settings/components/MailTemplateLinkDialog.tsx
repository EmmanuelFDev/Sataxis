import { useId, useState } from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { Input } from '@/components/ui/input';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { isNoticeDetailHref, normalizeMailTemplateHref, NOTICE_DETAIL_HREF } from '../domain/mailTemplateLinks';

export interface MailLinkDraft { text: string; href: string }
interface Props {
  initial: MailLinkDraft;
  allowNoticeDetail: boolean;
  existing: boolean;
  imageLink?: boolean;
  onApply: (value: MailLinkDraft) => void;
  onRemove: () => void;
  onClose: () => void;
}

export function MailTemplateLinkDialog({ initial, allowNoticeDetail, existing, imageLink, onApply, onRemove, onClose }: Props) {
  const id = useId();
  const initialKind = allowNoticeDetail && isNoticeDetailHref(initial.href) ? 'notice' : 'url';
  const [kind, setKind] = useState(initialKind);
  const [text, setText] = useState(initial.text);
  const [url, setUrl] = useState(initialKind === 'url' ? initial.href : '');
  const [error, setError] = useState('');
  const dirty = text !== initial.text || kind !== initialKind || url !== (initialKind === 'url' ? initial.href : '');
  const guard = useUnsavedChangesGuard(dirty, false, { registerBeforeClose: false });
  const close = () => { void guard.discardThen(onClose); };
  function apply() {
    const href = kind === 'notice' ? NOTICE_DETAIL_HREF : normalizeMailTemplateHref(url);
    if (!text.trim()) { setError(imageLink ? 'Ingresá una descripción de la imagen.' : 'Ingresá el texto visible del enlace.'); return; }
    if (!href || kind === 'url' && isNoticeDetailHref(href)) { setError('Ingresá una dirección HTTP o HTTPS válida, sin credenciales.'); return; }
    guard.markSaved(); onApply({ text: text.trim(), href });
  }
  return <ActionModalLayout open onClose={close} title={existing ? 'Editar enlace' : 'Insertar enlace'} modalWidth="md" modalHeight="auto"
    onKeyDown={event => { if (event.key === 'Enter' && event.target instanceof HTMLInputElement) { event.preventDefault(); apply(); } }}
    footer={<>
      {existing && <Button variant="ghost" onClick={() => { guard.markSaved(); onRemove(); }}>Quitar enlace</Button>}
      <Button variant="ghost" onClick={close}>Cancelar</Button>
      <Button variant="primary" onClick={apply}>Aplicar</Button>
    </>}>
    <label htmlFor={`${id}-text`} className="text-sm text-primary-color">{imageLink ? 'Descripción de la imagen' : 'Texto visible'}</label>
    <Input id={`${id}-text`} autoFocus value={text} maxLength={2000} onChange={event => setText(event.target.value)} />
    {imageLink && <p className="text-sm text-secondary-color">La imagen se conserva como contenido visible del enlace.</p>}
    <label htmlFor={`${id}-destination`} className="text-sm text-primary-color">Destino del enlace</label>
    <CustomSelect id={`${id}-destination`} name="mail-link-destination" ariaLabel="Destino del enlace" value={kind}
      onChange={event => { setKind(event.target.value); setError(''); }}
      options={[...(allowNoticeDetail ? [{ value: 'notice', label: 'Detalle del aviso en SATAxis' }] : []), { value: 'url', label: 'Dirección web' }]} />
    {kind === 'notice'
      ? <p className="text-sm text-secondary-color">SATAxis completa el destino de cada aviso al preparar el correo. El destinatario accede con su sesión y permisos.</p>
      : <><label htmlFor={`${id}-url`} className="text-sm text-primary-color">Dirección web</label>
        <Input id={`${id}-url`} value={url} onChange={event => setUrl(event.target.value)} placeholder="https://ejemplo.com" /></>}
    {error && <p role="alert" className="text-sm text-danger-color">{error}</p>}
  </ActionModalLayout>;
}
