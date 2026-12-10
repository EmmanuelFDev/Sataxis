import { UiTooltip } from '@/components/tooltip/tooltip';
import { cn } from '@/lib/utils';
import React, { useContext, useLayoutEffect, type ReactNode } from 'react';
import { SplitLayoutContext } from './SplitLayoutContext';
import { useProjectedContent } from '../useProjectedContent';

export interface SplitHeaderButtonProps extends React.ButtonHTMLAttributes<HTMLButtonElement> {
  icon?: ReactNode;
  title?: string;
  children?: ReactNode;
}
export function SplitHeaderButton({ icon, title, children, className = '', disabled, ...props }: SplitHeaderButtonProps) {
  const content = icon || children;
  const button = (
    <button
      type="button"
      disabled={disabled}
      aria-label={title}
      className={cn('splitHeaderButton disabled:opacity-40 disabled:cursor-not-allowed disabled:pointer-events-none', className)}
      {...props}
    >
      {content}
    </button>
  );

  if (title) {
    return (
      <UiTooltip text={title} side="bottom">
        {button}
      </UiTooltip>
    );
  }

  return button;
}

/**
 * Registra acciones en la barra superior del SplitLayout (Drawer o pantalla completa).
 *
 * useLayoutEffect garantiza que el registro y la limpieza ocurren sincrónicamente
 * antes de que el navegador pinte. Cuando el Drawer se desmonta y SplitInlineDetailView
 * monta en la misma pasada de React, BreadcrumbActions nunca ve detailActions=null.
 *
 * El registro conserva su identidad; el contenido proyectado sí actualiza
 * textos, permisos y callbacks sin realimentar el render del layout.
 */
export function DetailActions({ children }: { children: ReactNode }) {
  const context = useContext(SplitLayoutContext);
  const setDetailActions = context?.setDetailActions;
  const actions = useProjectedContent(children);

  useLayoutEffect(() => {
    setDetailActions?.(actions);
    return () => setDetailActions?.(null);
  }, [actions, setDetailActions]);

  if (!context) {
    return <>{children}</>;
  }

  return null;
}
