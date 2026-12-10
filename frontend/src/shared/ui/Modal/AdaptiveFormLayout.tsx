import { X } from "lucide-react";
import { useEffect, useRef, type FormEvent, type ReactNode } from "react";
import { PageHeader } from "../PageHeader/PageHeader";

export interface AdaptiveFormLayoutProps {
  /**
   * Modo de renderizado:
   * - "modal": contenedor modalPanel con header compacto de diálogo y botón 'X'
   * - "page": contenedor enterpriseCard de página completa con PageHeader
   */
  variant?: "modal" | "page";
  title: ReactNode;
  eyebrow?: ReactNode;
  subtleEyebrow?: string;
  onClose?: () => void;
  onSubmit?: (e: FormEvent) => void;
  children: ReactNode;
  footer?: ReactNode;
  className?: string;
}

export function AdaptiveFormLayout({
  variant = "modal",
  title,
  eyebrow,
  subtleEyebrow,
  onClose,
  onSubmit,
  children,
  footer,
  className = "",
}: AdaptiveFormLayoutProps) {
  const formRef = useRef<HTMLFormElement>(null);
  const isPage = variant === "page";

  useEffect(() => {
    if (variant === "modal") {
      // Focus the form container immediately when the form actually mounts
      formRef.current?.focus();
    }
  }, [variant]);

  const containerClass = isPage
    ? `enterpriseCard w-full max-w-full sm:min-w-1/3 rounded-xl bg-transparent ${className}`.trim()
    : `modalPanel w-1/4 enterpriseModalForm enterpriseForm compactDetailModal ${className}`.trim();

  return (
    <form
      ref={formRef}
      className={containerClass}
      onSubmit={onSubmit}
      tabIndex={variant === "modal" ? -1 : undefined}
      style={variant === "modal" ? { outline: "none" } : undefined}
    >
      {isPage ? (
        <PageHeader eyebrow={eyebrow} title={typeof title === "string" ? title : title} />
      ) : (
        <div className="modalHeader px-[var(--modal-padding-x,1.5rem)] py-[var(--modal-padding-y,1rem)]">
          <div>
            {subtleEyebrow && (
              <span className="eyebrow subtleEyebrow">{subtleEyebrow}</span>
            )}
            {typeof title === "string" ? (
              <h2 className="text-xl font-bold text-primary-color">{title}</h2>
            ) : (
              title
            )}
          </div>
          {onClose && (
            <button
              type="button"
              className="iconButton p-0 "
              onClick={onClose}
              title="Cerrar"
              aria-label="Cerrar"
            >
              <X size={16} />
            </button>
          )}
        </div>
      )}

      <div className="pt-4 pb-4 flex-1 px-[var(--modal-padding-x,1.5rem)]">
        {children}
      </div>

      {footer && (
        <div className="modalFooter px-[var(--modal-padding-x,1.5rem)] py-[var(--modal-padding-y,1rem)]">
          <div className="flex items-center justify-end gap-4 ">
            {footer}
          </div>
        </div>
      )}
    </form>
  );
}

export default AdaptiveFormLayout;
