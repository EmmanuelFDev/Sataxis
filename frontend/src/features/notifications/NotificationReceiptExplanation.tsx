import { ExpandableContent } from '@/shared/ui/ExpandableContent/ExpandableContent';
import { notificationReceiptReasonPresentation } from './notificationReceiptReason';

export function NotificationReceiptReason({ reason }: { reason: string }) {
  const value = notificationReceiptReasonPresentation(reason);
  if (!value.text && value.functions.length === 0) return null;
  return <section className="border-t border-soft py-4 text-sm text-secondary-color" aria-label="Por qué recibió el aviso">
    <ExpandableContent resetKey={reason} label="funciones del destinatario">
      {value.functions.length > 0 ? <>
        <p className="m-0">Recibió esta notificación por estas funciones:</p>
        <ul className="my-1 list-disc space-y-1 pl-5">{value.functions.map((item,index) => <li key={index}>{item}</li>)}</ul>
        {value.abbreviated && <p className="m-0"><span className="font-medium">Detalle adicional abreviado: </span>{value.abbreviated}</p>}
      </> : value.text}
    </ExpandableContent>
  </section>;
}
