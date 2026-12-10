import { AlertCircle, ChevronRight, X } from 'lucide-react';
import { Link } from 'react-router-dom';
import type { AttentionAlert } from '../domain/types/dashboardViewModels';

interface DashboardAttentionBannerProps {
  alert: AttentionAlert;
  isLoading?: boolean;
  onAction?: () => void;
  onSeen?: () => void;
  onDismiss?: () => void;
}

/**
 * DashboardAttentionBanner: Franja ejecutiva de atención requerida (Fase 5).
 * - No muestra un banner verde permanente cuando todo está normal (retorna null).
 * - Representa una sola categoría de incidencia, sin mezclar contadores heterogéneos.
 * - Ofrece una acción directa al módulo responsable o abre su detalle específico.
 */
export function DashboardAttentionBanner({
  alert,
  isLoading = false,
  onAction,
  onSeen,
  onDismiss,
}: DashboardAttentionBannerProps) {
  if (isLoading) {
    return null;
  }

  const isDanger = alert.severity === 'danger';
  const isWarning = alert.severity === 'warning';

  const buttonSeverityClass = isDanger
    ? 'text-rose-700 dark:text-rose-300 hover:bg-rose-100/80 dark:hover:bg-rose-900/40'
    : isWarning
      ? 'text-amber-800 dark:text-amber-300 hover:bg-amber-100/80 dark:hover:bg-amber-900/40'
      : 'text-secondary-color hover:text-primary-color hover:bg-zinc-200/60';

  return (
    <div
      role="alert"
      aria-live="polite"
      className={`w-full py-2 px-3.5 rounded-xl border flex items-center justify-between gap-3 text-xs transition-colors select-none ${isDanger
        ? 'bg-rose-50/70 dark:bg-rose-950/20 border-rose-200/80 dark:border-rose-900/50'
        : isWarning
          ? 'bg-amber-50/70 dark:bg-amber-950/20 border-amber-200/80 dark:border-amber-900/50'
          : 'bg-zinc-50 /60 border-soft'
        }`}
    >
      {/* Icono + título + descripción de una única categoría de incidencia */}
      <div className="flex items-center gap-2.5 min-w-0 flex-1">
        <AlertCircle
          className={`w-4 h-4 shrink-0 ${isDanger
            ? 'text-rose-600 '
            : isWarning
              ? 'text-amber-600 dark:text-amber-400'
              : 'text-zinc-500'
            }`}
        />
        <div className="flex items-center gap-2 min-w-0">
          <span className="font-semibold text-primary-color dark:text-zinc-100 shrink-0">
            {alert.title}
          </span>
          {alert.description && (
            <span
              className="block min-w-0 truncate text-secondary-color text-xs"
              title={alert.description}
            >
              — {alert.description}
            </span>
          )}
        </div>
      </div>

      {/* La acción personalizada abre únicamente el detalle de esta categoría. */}
      {onAction ? (
        <button
          type="button"
          onClick={onAction}
          className={`inline-flex items-center gap-1 font-medium transition-colors cursor-pointer shrink-0 py-1 px-2.5 rounded-md ${buttonSeverityClass}`}
        >
          <span>{alert.actionLabel}</span>
          <ChevronRight className="w-3.5 h-3.5" />
        </button>
      ) : (
        <Link
          to={alert.actionTo}
          state={alert.actionState}
          onClick={onSeen}
          className={`inline-flex items-center gap-1 font-medium transition-colors cursor-pointer shrink-0 py-1 px-2.5 rounded-md ${buttonSeverityClass}`}
        >
          <span>{alert.actionLabel}</span>
          <ChevronRight className="w-3.5 h-3.5" />
        </Link>
      )}
      {onDismiss && (
        <button
          type="button"
          onClick={onDismiss}
          className={`inline-flex items-center justify-center p-1 rounded-md font-medium transition-colors cursor-pointer shrink-0 ${buttonSeverityClass}`}
          aria-label="Marcar alerta como vista"
          title="Marcar como vista"
        >
          <X className="w-3.5 h-3.5" />
        </button>
      )}
    </div>
  );
}

export default DashboardAttentionBanner;
