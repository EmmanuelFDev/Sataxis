import { cn } from "@/lib/utils";
import { TrendingDown, TrendingUp } from "lucide-react";
import { type ReactNode } from "react";
import { Link } from "react-router-dom";

export interface KpiStatCardProps {
  /** Título descriptivo de la métrica */
  title: string | ReactNode;
  /** Valor numérico principal o formateado */
  value?: string | number;
  /** Icono minimalista */
  icon?: ReactNode;
  /** Indicador de tendencia/delta comparativo */
  trend?: {
    value: string;
    direction?: "up" | "down" | "neutral";
    label?: string;
  };
  /** Subtítulo o descripción (admite texto o ReactNode con estilos personalizados) */
  description?: ReactNode;
  /** Badge o píldora auxiliar */
  badge?: ReactNode;
  /**
   * Posición del badge/píldora:
   * - 'top': en la esquina superior derecha junto al icono (por defecto).
   * - 'bottom': al lado del subtítulo/descripción en la fila inferior.
   */
  badgePosition?: "top" | "bottom";
  /** Variante visual: 'bordered' (con borde sutil), 'open' (sin borde/bg, estilo abierto), 'feature' (estilo Vercel feature) */
  variant?: "bordered" | "open" | "feature";
  /** Contenido adicional inyectable */
  children?: ReactNode;
  /** Enlace de navegación opcional */
  to?: string;
  /** Manejador de click */
  onClick?: () => void;
  className?: string;
}

/**
 * KpiStatCard: Tarjeta métrica agnóstica inspirada en Vercel y Raycast.
 * Admite variantes abiertas ('open') sin fondo ni marcos pesados, o 'feature' con icono integrado al título.
 * Soporta posicionamiento flexible de badge ('top' o 'bottom' junto al subtítulo).
 */
export function KpiStatCard({
  title,
  value,
  icon,
  trend,
  description,
  badge,
  badgePosition = "top",
  variant = "bordered",
  children,
  to,
  onClick,
  className,
}: KpiStatCardProps) {
  const isInteractive = Boolean(to || onClick);
  const commonClasses = cn(
    isInteractive && "cursor-pointer no-underline text-inherit",
    className
  );

  // 1. Variante Vercel Feature (Icono junto al título + descripción fluida)
  if (variant === "feature") {
    const containerClasses = cn(
      "group flex flex-col justify-between p-5 rounded-lg border border-soft bg-transparent transition-all text-primary-color select-none",
      commonClasses
    );

    const content = (
      <>
        <div>
          <div className="flex items-center gap-2 mb-2">
            {icon && <span className="text-secondary-color [&_svg]:size-4 shrink-0">{icon}</span>}
            <h4 className="text-sm font-semibold tracking-tight text-primary-color m-0">
              {title}
            </h4>
            {badge && badgePosition !== "bottom" && <span className="ml-auto">{badge}</span>}
          </div>
          {(description || (badge && badgePosition === "bottom")) && (
            <div className="flex items-center gap-2 mt-1">
              {description && (
                <p className="text-xs text-secondary-color m-0 leading-relaxed font-normal">
                  {description}
                </p>
              )}
              {badge && badgePosition === "bottom" && (
                <span className="shrink-0 inline-flex items-center">{badge}</span>
              )}
            </div>
          )}
        </div>
        {value !== undefined && (
          <div className="mt-4 text-xl font-bold tracking-tight text-primary-color">
            {value}
          </div>
        )}
        {children && <div className="mt-3">{children}</div>}
      </>
    );

    if (to) {
      return (
        <Link to={to} className={containerClasses}>
          {content}
        </Link>
      );
    }
    return (
      <div onClick={onClick} className={containerClasses}>
        {content}
      </div>
    );
  }

  // 2. Variante Open / Abierta (Sin marco ni fondo, pura tipografía y espacio)
  if (variant === "open") {
    const containerClasses = cn(
      "group flex flex-col justify-between py-1 transition-all select-none text-primary-color",
      commonClasses
    );

    const content = (
      <>
        <div className="flex items-center justify-between pb-1">
          <div className="flex items-center gap-1.5 min-w-0">
            <span className="text-xs font-medium text-secondary-color">
              {title}
            </span>
            {badge && badgePosition !== "bottom" && (
              <span className="shrink-0 inline-flex items-center">{badge}</span>
            )}
          </div>
          {icon && (
            <div className="flex items-center text-secondary-color group-hover:text-primary-color transition-colors shrink-0">
              <span className="[&_svg]:size-3.5">{icon}</span>
            </div>
          )}
        </div>

        {value !== undefined && (
          <div className="text-2xl font-bold tracking-tight text-primary-color leading-tight">
            {value}
          </div>
        )}

        {(trend || description || (badge && badgePosition === "bottom")) && (
          <div className="mt-1.5 text-xs text-secondary-color flex items-center gap-1.5 leading-none m-0">
            {trend && (
              <span
                className={cn(
                  "font-medium inline-flex items-center gap-0.5",
                  trend.direction === "up" && "text-emerald-600 ",
                  trend.direction === "down" && "text-rose-600 ",
                  trend.direction === "neutral" && "text-secondary-color"
                )}
              >
                {trend.direction === "up" && <TrendingUp className="w-3 h-3" />}
                {trend.direction === "down" && <TrendingDown className="w-3 h-3" />}
                {trend.value}
              </span>
            )}
            {description && <span>{description}</span>}
            {badge && badgePosition === "bottom" && (
              <span className="inline-flex items-center shrink-0">{badge}</span>
            )}
          </div>
        )}

        {children && <div className="mt-0">{children}</div>}
      </>
    );

    if (to) {
      return (
        <Link to={to} className={containerClasses}>
          {content}
        </Link>
      );
    }
    return (
      <div onClick={onClick} className={containerClasses}>
        {content}
      </div>
    );
  }

  // 3. Variante Bordered (Minimal Bordered Card)
  const containerClasses = cn(
    "group relative flex gap-1.5 flex-col justify-between rounded-xl border border-soft bg-[var(--background-color)] p-3.5 text-primary-color shadow-xs transition-all select-none",
    commonClasses
  );

  const content = (
    <>
      <div className="flex items-center justify-between space-y-0 pb-0 shrink-0">
        <div className="flex items-center gap-1.5 min-w-0">
          <span className="text-sm font-medium text-secondary-color truncate">
            {title}
          </span>
          {badge && badgePosition !== "bottom" && (
            <span className="shrink-0 inline-flex items-center">{badge}</span>
          )}
        </div>
        {icon && (
          <div className="flex items-center text-secondary-color group-hover:text-primary-color transition-colors shrink-0">
            <span className="[&_svg]:size-4">{icon}</span>
          </div>
        )}
      </div>

      {value !== undefined && (
        <div className="flex-1 flex items-center my-1">
          <div className="text-3xl font-bold tracking-tight text-primary-color leading-none">
            {value}
          </div>
        </div>
      )}

      {(trend || description || (badge && badgePosition === "bottom")) && (
        <div className="min-h-[2rem] text-xs text-secondary-color flex items-start gap-1.5 leading-snug shrink-0">
          {trend && (
            <span
              className={cn(
                "font-medium inline-flex items-center gap-0.5 shrink-0",
                trend.direction === "up" && "text-emerald-600 ",
                trend.direction === "down" && "text-rose-600 ",
                trend.direction === "neutral" && "text-secondary-color"
              )}
            >
              {trend.direction === "up" && <TrendingUp className="w-3 h-3" />}
              {trend.direction === "down" && <TrendingDown className="w-3 h-3" />}
              {trend.value}
            </span>
          )}
          {description && <span>{description}</span>}
          {trend?.label && <span>{trend.label}</span>}
          {badge && badgePosition === "bottom" && (
            <span className="inline-flex items-center shrink-0">{badge}</span>
          )}
        </div>
      )}

      {children && <div className="mt-3 shrink-0">{children}</div>}
    </>
  );

  if (to) {
    return (
      <Link to={to} className={containerClasses}>
        {content}
      </Link>
    );
  }
  return (
    <div onClick={onClick} className={containerClasses}>
      {content}
    </div>
  );
}

export default KpiStatCard;
