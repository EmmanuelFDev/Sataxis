import type { AriaRole, ReactNode } from 'react';
import { cn } from '@/lib/utils';

export interface CertificationTableMessageProps {
  children: ReactNode;
  role?: AriaRole;
  className?: string;
}

/** Mensaje canónico para estados vacíos, informativos o de error asociados a tablas de certificación. */
export function CertificationTableMessage({ children, role, className }: CertificationTableMessageProps) {
  return (
    <div
      role={role}
      className={cn(
        'm-0 w-full rounded-lg background-muted p-4 text-sm font-normal leading-relaxed text-secondary-color',
        className,
      )}
    >
      {children}
    </div>
  );
}

/** Estado vacío canónico para DataTable, sensible a búsquedas activas. */
export function CertificationTableNoRowsOverlay({ search }: { search?: string }) {
  return (
    <div className="flex h-full w-full items-start p-4">
      <CertificationTableMessage>
        {search?.trim()
          ? 'No hay resultados que coincidan con la búsqueda o los filtros aplicados.'
          : 'No hay datos disponibles para esta tabla.'}
      </CertificationTableMessage>
    </div>
  );
}

/** Adaptador del mismo estado vacío para las tablas basadas en MUI DataGrid. */
export function CertificationGridNoRowsOverlay() {
  return <CertificationTableNoRowsOverlay />;
}
