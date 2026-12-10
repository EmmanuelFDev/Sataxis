import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Copy, Check } from 'lucide-react';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import { Button } from '@/components/ui/button';
import { notificationDetailUrl } from './notificationLinks';
import type { NotificationDetail } from './notificationTypes';

export function NotificationReferences({ detail, onNavigate, onCopyError }: {
  detail: NotificationDetail; onNavigate: (url: string) => void; onCopyError: () => void;
}) {
  const [copied, setCopied] = useState(false);
  const id = detail.notification.id;
  return <section className="flex min-w-0 flex-col gap-3 border-t border-soft py-4" aria-label="Referencia del aviso">
    <details key={id} className="min-w-0 text-sm text-secondary-color">
    <summary className="w-fit cursor-pointer font-medium text-primary-color">Avisos</summary>
    <div className="mt-3 flex min-w-0 flex-col gap-3">
    <div className="flex min-w-0 flex-wrap items-start justify-between gap-2">
      <div className="min-w-0"><p className="m-0 text-sm font-medium text-secondary-color">Identificador del aviso</p>
        <span className="break-all text-xs text-primary-color">{id}</span></div>
      <Button type="button" variant="ghost" size="sm" onClick={() => {
        void navigator.clipboard.writeText(new URL(notificationDetailUrl(id), window.location.origin).href)
          .then(() => setCopied(true)).catch(onCopyError);
      }}><span className="mr-1">{copied ? <Check className="size-3" /> : <Copy className="size-3" />}</span>{copied ? 'Enlace copiado' : 'Copiar enlace'}</Button>
    </div>
    {(detail.relatedNotifications?.length ?? 0) > 0 && <nav aria-label="Avisos de la misma operación" className="flex min-w-0 flex-col gap-2">
      <h3 className="m-0 text-sm font-medium text-secondary-color">Avisos relacionados</h3>
      {detail.relatedNotifications?.map(related => <div key={related.id} className="flex min-w-0 flex-col gap-1">
        <Link className="text-sm text-primary-color hover:underline" to={notificationDetailUrl(related.id)}
          onClick={event => { event.preventDefault(); onNavigate(notificationDetailUrl(related.id)); }}>
          <span className="whitespace-pre-wrap break-words">{related.title}</span>
        </Link><OperationalDateCell value={related.occurredAt} />
      </div>)}
    </nav>}
    </div>
    </details>
  </section>;
}
