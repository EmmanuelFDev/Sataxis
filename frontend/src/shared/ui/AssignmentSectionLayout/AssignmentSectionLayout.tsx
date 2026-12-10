import type { ReactNode } from 'react';
import { cn } from '@/lib/utils';
import { FormHeader } from '@/shared/ui/FormHeader';

export interface AssignmentSectionLayoutProps {
  title: string;
  subtitle?: string;
  isBusy?: boolean;
  busyMessage?: string;
  headerRight?: ReactNode;
  controls?: ReactNode;
  extraControls?: ReactNode;
  children: ReactNode;
  className?: string;
}

/**
 * Layout agnóstico para secciones de asignación y administración de relaciones.
 * Centraliza la estructura de cabecera, indicadores de estado, controles de selección y listado.
 */
export function AssignmentSectionLayout({
  title,
  subtitle,
  isBusy = false,
  busyMessage = '',
  headerRight,
  controls,
  extraControls,
  children,
  className = '',
}: AssignmentSectionLayoutProps) {
  return (
    <section className={cn('flex min-w-0 flex-col gap-3 rounded-lg p-0', className)}>
      {/* Cabecera unificada */}
      <FormHeader
        title={title}
        subtitle={subtitle}
        className="shrink-0"
        actions={(isBusy || headerRight) ? <div className="flex items-center gap-2">
          {isBusy && (
            <span className="text-[11px] text-muted-foreground animate-pulse">{busyMessage}</span>
          )}
          {headerRight}
        </div> : undefined}
      />

      {/* Controles de selección y acción */}
      {(controls || extraControls) && (
        <div className="flex shrink-0 flex-col gap-3">
          {controls && <div className="flex items-center gap-2">{controls}</div>}
          {extraControls}
        </div>
      )}

      {/* Listado o contenido principal */}
      {children}
    </section>
  );
}

export default AssignmentSectionLayout;
