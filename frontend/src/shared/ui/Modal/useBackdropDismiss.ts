import { useRef, type MouseEvent, type PointerEvent } from 'react';

/** Un clic exterior requiere que la pulsación y la liberación pertenezcan al fondo. */
export function useBackdropDismiss(onDismiss: () => void | Promise<void>) {
  const gesture = useRef<{ pointerId: number; startedOnBackdrop: boolean; endedOnBackdrop: boolean } | null>(null);

  return {
    onPointerDownCapture(event: PointerEvent<HTMLDivElement>) {
      gesture.current = {
        pointerId: event.pointerId,
        startedOnBackdrop: event.button === 0 && event.isPrimary !== false && event.target === event.currentTarget,
        endedOnBackdrop: false,
      };
    },
    onPointerUpCapture(event: PointerEvent<HTMLDivElement>) {
      if (!gesture.current || gesture.current.pointerId !== event.pointerId) return;
      // La captura implícita táctil puede mantener event.target en el punto de inicio.
      const ownerDocument = event.currentTarget.ownerDocument;
      const releasedOn = typeof ownerDocument.elementFromPoint === 'function'
        ? ownerDocument.elementFromPoint(event.clientX, event.clientY) : event.target;
      gesture.current.endedOnBackdrop = event.button === 0 && releasedOn === event.currentTarget;
    },
    onPointerCancelCapture() {
      gesture.current = null;
    },
    onClick(event: MouseEvent<HTMLDivElement>) {
      const completed = gesture.current;
      gesture.current = null;
      if (event.defaultPrevented || event.button !== 0 || event.target !== event.currentTarget) return;
      // Teclado y tecnología de asistencia pueden activar un clic sin secuencia de puntero.
      if (event.detail !== 0 && (!completed?.startedOnBackdrop || !completed.endedOnBackdrop)) return;
      void onDismiss();
    },
  };
}
