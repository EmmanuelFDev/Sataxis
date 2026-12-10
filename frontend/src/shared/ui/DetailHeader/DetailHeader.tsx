import React from 'react';
import { cn } from '@/lib/utils';
import { KpiStripBorderContext } from '@/shared/ui/KpiStrip/KpiStrip';

export interface DetailHeaderProps {
  children: React.ReactNode;
  className?: string;
}

/**
 * Componente componible DetailHeader para drawers y paneles de detalle:
 * - Fila superior: acento degradado, títulos (principal + subtítulo) y badges.
 * - Fila intermedia: Acciones rápidas (ej. 'Fix resolución').
 * - Fila inferior: Tira de KPIs compactos.
 */
export function DetailHeader({ children, className }: DetailHeaderProps) {
  return (
    <header className={cn("shrink-0 space-y-3 border-b border-soft bg-background-muted/20 px-4 py-4", className)}>
      {children}
    </header>
  );
}

// Subcomponente Top: fila superior que alinea identidad a la izquierda y badges/acciones a la derecha
DetailHeader.Top = function DetailHeaderTop({
  children,
  className,
}: {
  children: React.ReactNode;
  className?: string;
}) {
  return (
    <div className={cn("flex items-start justify-between gap-4", className)}>
      {children}
    </div>
  );
};

// Subcomponente Identity: agrupa el acento degradado + Headings a la izquierda
DetailHeader.Identity = function DetailHeaderIdentity({
  children,
  className,
}: {
  children: React.ReactNode;
  className?: string;
}) {
  return (
    <div className={cn("flex items-center gap-3.5 min-w-0 flex-1", className)}>
      {children}
    </div>
  );
};

// Subcomponente Avatar: acento degradado decorativo con esquinas redondeadas.
export interface DetailHeaderAvatarProps {
  gradient?: string;
  className?: string;
}

DetailHeader.Avatar = function DetailHeaderAvatar({
  gradient = "from-indigo-500 via-indigo-600 to-purple-600",
  className,
}: DetailHeaderAvatarProps) {
  const isGradientClass = gradient.startsWith("from-");
  return (
    <div
      aria-hidden="true"
      className={cn(
        "size-12 shrink-0 select-none rounded-2xl shadow-xs",
        isGradientClass ? cn("bg-gradient-to-br", gradient) : gradient,
        className
      )}
    />
  );
};

// Subcomponente Headings: contenedor vertical para título y subtítulo
DetailHeader.Headings = function DetailHeaderHeadings({
  children,
  className,
}: {
  children: React.ReactNode;
  className?: string;
}) {
  return (
    <div className={cn("flex flex-col min-w-0 justify-center space-y-0.5", className)}>
      {children}
    </div>
  );
};

// Subcomponente Title: título principal en negrita
DetailHeader.Title = function DetailHeaderTitle({
  children,
  className,
}: {
  children: React.ReactNode;
  className?: string;
}) {
  return (
    <h3 className={cn("text-base font-bold text-primary-color truncate leading-tight tracking-tight", className)}>
      {children}
    </h3>
  );
};

// Subcomponente Subtitle: subtítulo secundario con icono opcional
DetailHeader.Subtitle = function DetailHeaderSubtitle({
  icon,
  children,
  className,
}: {
  icon?: React.ReactNode;
  children: React.ReactNode;
  className?: string;
}) {
  return (
    <div className={cn("flex min-w-0 max-w-full items-center gap-1.5 overflow-hidden text-ellipsis whitespace-nowrap text-sm font-normal text-secondary-color", className)}>
      {icon && <span className="shrink-0 text-placeholder-color [&>svg]:size-3.5">{icon}</span>}
      <div className="flex min-w-0 max-w-full flex-1 items-center gap-1.5 overflow-hidden text-ellipsis whitespace-nowrap">{children}</div>
    </div>
  );
};

// Subcomponente Badges: contenedor para pastillas o estados a la derecha
DetailHeader.Badges = function DetailHeaderBadges({
  children,
  className,
}: {
  children: React.ReactNode;
  className?: string;
}) {
  return (
    <div className={cn("flex items-center gap-2 shrink-0 self-center", className)}>
      {children}
    </div>
  );
};

// Subcomponente Actions: fila para botones de acción rápida
DetailHeader.Actions = function DetailHeaderActions({
  children,
  className,
}: {
  children: React.ReactNode;
  className?: string;
}) {
  return (
    <div className={cn("flex items-center gap-2 flex-wrap pt-0.5", className)}>
      {children}
    </div>
  );
};

// Subcomponente Kpis: contenedor para tira de KPIs
DetailHeader.Kpis = function DetailHeaderKpis({
  children,
  className,
  bordered = true,
}: {
  children: React.ReactNode;
  className?: string;
  /** Los KPI de headers de drawers usan tarjetas con borde por defecto. */
  bordered?: boolean;
}) {
  return (
    <KpiStripBorderContext.Provider value={bordered}>
      <div className={cn("pt-0.5", className)}>
        {children}
      </div>
    </KpiStripBorderContext.Provider>
  );
};
