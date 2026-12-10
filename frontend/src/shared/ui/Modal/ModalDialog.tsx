import { useEscapeKey } from '@/shared/hooks/useEscapeKey';
import { useCallback, useEffect, useRef, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { setCloseModal$, setModalInProgress$, setModalLoading$ } from './modalSignals';
import { useBackdropDismiss } from './useBackdropDismiss';

export interface ModalDialogProps<TId = string> {
  open: boolean;
  id?: TId | null;
  onClose?: () => void;
  children: ReactNode | ((id: NonNullable<TId>) => ReactNode);
  backdropClassName?: string;
  blockCloseOnLoading?: boolean;
  ariaLabel?: string;
}

export function ModalDialog<TId = string>({
  open,
  id,
  onClose,
  children,
  backdropClassName = 'modalBackdrop',
  blockCloseOnLoading = true,
  ariaLabel,
}: ModalDialogProps<TId>) {
  const containerRef = useRef<HTMLDivElement>(null);
  const modalInProgressRef = useRef(false);
  const modalLoadingRef = useRef(false);

  // Escuchar estado reactivo inProgress y loading del formulario
  useEffect(() => {
    const subProgress = setModalInProgress$.getSubject.subscribe((val) => {
      modalInProgressRef.current = Boolean(val);
    });
    const subLoading = setModalLoading$.getSubject.subscribe((val) => {
      modalLoadingRef.current = Boolean(val);
    });
    return () => {
      subProgress.unsubscribe();
      subLoading.unsubscribe();
    };
  }, []);

  const handleClose = useCallback(async (force = false) => {
    // Si está guardando en background, bloquear el cierre
    if (modalLoadingRef.current && blockCloseOnLoading && !force) return;

    onClose?.();
  }, [blockCloseOnLoading, onClose]);
  const backdropDismiss = useBackdropDismiss(handleClose);

  // Interceptar tecla Escape
  useEscapeKey(() => {
    void handleClose();
  }, open);

  useEffect(() => {
    if (open) {
      // Preserve autofocus from an interactive child; otherwise focus the dialog.
      const activeElement = document.activeElement;
      if (!containerRef.current?.contains(activeElement)) {
        containerRef.current?.focus();
      }
    }
  }, [open]);

  // Suscripción al bus de cierre reactivo global
  useEffect(() => {
    if (!open) return;
    const sub = setCloseModal$.getSubject.subscribe((force) => {
      void handleClose(Boolean(force));
    });
    return () => {
      sub.unsubscribe();
    };
  }, [open, handleClose]);

  const hasIdProp = id !== undefined;
  if (!open || (hasIdProp && !id)) return null;

  const content = typeof children === 'function' ? children(id as NonNullable<TId>) : children;

  const modalContent = (
    <div
      ref={containerRef}
      className={backdropClassName}
      role="dialog"
      aria-modal="true"
      aria-label={ariaLabel}
      tabIndex={-1}
      {...backdropDismiss}
      style={{ outline: 'none' }}
    >
      {content}
    </div>
  );

  return typeof document !== 'undefined'
    ? createPortal(modalContent, document.body)
    : modalContent;
}

export default ModalDialog;
