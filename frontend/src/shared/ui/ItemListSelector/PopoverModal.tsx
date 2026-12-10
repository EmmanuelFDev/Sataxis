import React, { useState } from "react";
import { createPortal } from "react-dom";
import Button from "@/components/ui/AxisButton/Button";
import { cn } from "@/lib/utils";
import { useBackdropDismiss } from '@/shared/ui/Modal/useBackdropDismiss';

// Standalone SVG Icons
const CrossIcon = ({ className = "w-4 h-4" }: { className?: string }) => (
  <svg className={className} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
    <path d="M18 6 6 18" />
    <path d="m6 6 12 12" />
  </svg>
);

const CopyIcon = ({ className = "w-3.5 h-3.5" }: { className?: string }) => (
  <svg className={className} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
    <rect width="14" height="14" x="8" y="8" rx="2" ry="2" />
    <path d="M4 16c-1.1 0-2-.9-2-2V4c0-1.1.9-2 2-2h10c1.1 0 2 .9 2 2" />
  </svg>
);

const CheckIcon = ({ className = "w-3.5 h-3.5" }: { className?: string }) => (
  <svg className={className} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
    <path d="M20 6 9 17l-5-5" />
  </svg>
);



export interface PopoverModalProps {
  isOpen?: boolean;
  onOpenChange?: (open: boolean) => void;
  trigger?: React.ReactNode;
  title?: string;
  subtitle?: React.ReactNode;
  groupByCategory?: boolean;
  shareLink?: string;
  children?: React.ReactNode;
  onConfirm?: () => void;
  closeOnConfirm?: boolean;
  confirmDisabled?: boolean;
  compact?: boolean;
  trapFocus?: boolean;
  confirmLabel?: string;
  cancelLabel?: string;
  leftFooterAction?: React.ReactNode;
  maxWidthClass?: string;
  headerClassName?: string;
  bodyClassName?: string;
  showFooterDivider?: boolean;
  disabled?: boolean;
}

/**
 * Pure Modal / Popover Container Component.
 * Responsible ONLY for modal backdrop, layout, header, footer actions, and open/close state.
 * Contains no domain-specific item logic.
 */
export function PopoverModal({
  isOpen: externalOpen,
  onOpenChange: externalOnOpenChange,
  trigger,
  title,
  subtitle,
  shareLink = "",
  children,
  onConfirm,
  closeOnConfirm = true,
  confirmDisabled = false,
  compact = false,
  trapFocus = false,
  confirmLabel = "Guardar Cambios",
  cancelLabel = "Cancelar",
  leftFooterAction,
  maxWidthClass = "max-w-2xl",
  headerClassName,
  bodyClassName,
  showFooterDivider = true,
  disabled = false,
}: PopoverModalProps) {
  const [internalOpen, setInternalOpen] = useState(false);
  const [copied, setCopied] = useState(false);
  const panelRef = React.useRef<HTMLDivElement>(null);

  const isControlled = externalOpen !== undefined;
  const open = isControlled ? externalOpen : internalOpen;

  const handleOpenChange = (newOpen: boolean) => {
    if (disabled && newOpen) return;
    if (!isControlled) {
      setInternalOpen(newOpen);
    }
    externalOnOpenChange?.(newOpen);
  };
  const backdropDismiss = useBackdropDismiss(() => handleOpenChange(false));

  React.useEffect(() => {
    if (!open || !trapFocus || disabled) return;
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    const panel = panelRef.current;
    const focusable = () => Array.from(panel?.querySelectorAll<HTMLElement>(
      'button:not(:disabled), input:not(:disabled), select:not(:disabled), textarea:not(:disabled), a[href], [tabindex="0"]') ?? [])
      .filter(element => element.getAttribute('aria-hidden') !== 'true');
    (panel?.querySelector<HTMLElement>('input:not(:disabled)') ?? focusable()[0])?.focus();
    const trap = (event: KeyboardEvent) => {
      if (event.key !== 'Tab' || document.querySelector('.sataxisGlobalDialog')) return;
      const items = focusable();
      const first = items[0]; const last = items.at(-1);
      if (event.shiftKey && (document.activeElement === first || !panel?.contains(document.activeElement))) {
        event.preventDefault(); last?.focus();
      } else if (!event.shiftKey && (document.activeElement === last || !panel?.contains(document.activeElement))) {
        event.preventDefault(); first?.focus();
      }
    };
    window.addEventListener('keydown', trap, true);
    return () => { window.removeEventListener('keydown', trap, true); if (previous?.isConnected) previous.focus(); };
  }, [open, trapFocus, disabled]);

  // Interceptar tecla Escape en fase de captura para cerrar solo este modal
  // y evitar que eventos de teclado se propaguen al formulario principal.
  React.useEffect(() => {
    if (!open) return;

    function handleKeyDown(event: KeyboardEvent) {
      if (event.key === "Escape") {
        // La confirmación global tiene prioridad sobre el selector que la abrió.
        if (document.querySelector(".sataxisGlobalDialog")) return;
        event.preventDefault();
        event.stopPropagation();
        event.stopImmediatePropagation();
        handleOpenChange(false);
      }
    }

    window.addEventListener("keydown", handleKeyDown, true);
    return () => window.removeEventListener("keydown", handleKeyDown, true);
  }, [open, isControlled, externalOnOpenChange]);

  const handleCopyLink = () => {
    if (!shareLink) return;
    navigator.clipboard.writeText(shareLink);
    setCopied(true);
    setTimeout(() => setCopied(false), 2000);
  };

  const modalNode = open && !disabled ? (
    <div
      className="fixed inset-0 z-[9998] flex items-center justify-center p-4 modalBackdrop backdrop-blur-xs animate-in fade-in-0 duration-200"
      {...backdropDismiss}
    >
      <div
        ref={panelRef}
        role="dialog"
        aria-modal="true"
        aria-label={title}
        className={cn(
          "modalPanel relative w-full rounded-3xl bg-white border border-slate-200 text-slate-900 shadow-2xl overflow-hidden flex flex-col max-h-[90vh] shrink-0",
          compact ? "" : "min-h-[500px]",
          maxWidthClass,
          "animate-in zoom-in-95 duration-200"
        )}
        onClick={(e) => e.stopPropagation()}
      >
        {/* ── Header ── */}
        {(title || subtitle) && (
          <div className={cn("flex items-start justify-between px-6 pt-6 pb-2 shrink-0", headerClassName)}>
            <div className="flex flex-col min-w-0 pr-4 gap-2">
              {title && <h2 className="text-base font-bold text-slate-900 leading-snug my-0">{title}</h2>}
              {subtitle && <div className="text-xs text-slate-500 mt-0.5 mb-0">{subtitle}</div>}
            </div>

            <button
              type="button"
              aria-label="Cerrar selección"
              onClick={() => handleOpenChange(false)}
              className="p-1.5 rounded-full text-placeholder-color hover:text-slate-700 hover:bg-muted transition-colors shrink-0 cursor-pointer"
            >
              <CrossIcon className="w-4 h-4" />
            </button>
          </div>
        )}

        {/* ── Optional Compact Share Link Box ── */}
        {shareLink && (
          <div className="px-6 pt-1 pb-2 shrink-0">
            <div className="px-3 py-2 rounded-xl bg-slate-50 border border-slate-200/80 flex items-center justify-between gap-3 text-xs">
              <div className="flex items-center gap-2 min-w-0">
                <span className="text-xs font-medium text-placeholder-color shrink-0">Enlace:</span>
                <span className="font-semibold text-slate-800 truncate">{shareLink}</span>
              </div>
              <button
                type="button"
                onClick={handleCopyLink}
                className="px-2.5 py-1 rounded-lg bg-white border border-slate-200 hover:bg-muted text-slate-700 transition-colors shrink-0 flex items-center gap-1.5 text-xs font-medium shadow-2xs cursor-pointer"
              >
                {copied ? <CheckIcon className="text-green-600" /> : <CopyIcon className="text-slate-500" />}
                <span>{copied ? "Copiado" : "Copiar"}</span>
              </button>
            </div>
          </div>
        )}

        {/* ── Modal Body Content (Children Slot) ── */}
        <div
          className={cn(
            "px-6 pt-2 pb-4 overflow-y-auto sataxis-custom-scrollbar flex-1 flex flex-col min-h-0",
            bodyClassName,
          )}
        >
          {children}
        </div>

        {/* ── Modal Footer ── */}
        <div className={cn(
          "flex shrink-0 items-center justify-between px-6 py-4",
          showFooterDivider && "border-t border-soft",
        )}>
          <div>
            {leftFooterAction ?? (
              <>
              </>
            )}
          </div>

          <div className="flex items-center gap-3">
            <Button
              variant="noStyle"
              size="md"
              onClick={() => handleOpenChange(false)}
              className="text-xs font-semibold text-slate-600 hover:text-slate-900 transition-colors px-2 cursor-pointer"
            >
              {cancelLabel}
            </Button>
            {onConfirm && (
              <Button
                variant="primary"
                size="md"
                disabled={confirmDisabled}
                onClick={() => {
                  onConfirm();
                  if (closeOnConfirm) handleOpenChange(false);
                }}
              >
                {confirmLabel}
              </Button>
            )}
          </div>
        </div>
      </div>
    </div>
  ) : null;

  return (
    <>
      {/* ── Trigger Slot ── */}
      {trigger && (
        <span
          onClick={() => {
            if (disabled) return;
            handleOpenChange(true);
          }}
          className={cn("w-full block", disabled ? "cursor-not-allowed pointer-events-none opacity-60" : "cursor-pointer")}
        >
          {trigger}
        </span>
      )}

      {/* ── Modal Shell & Portal ── */}
      {modalNode && createPortal(modalNode, document.body)}
    </>
  );
}
