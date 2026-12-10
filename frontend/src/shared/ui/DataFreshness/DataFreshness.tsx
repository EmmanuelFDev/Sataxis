import { useCurrentTime } from '@/shared/hooks/useCurrentTime';
import { Clock, RefreshCw } from 'lucide-react';

export interface DataFreshnessProps {
  updatedAt: number | null;
  isRefreshing?: boolean;
  className?: string;
}

export function DataFreshness({ updatedAt, isRefreshing = false, className = '' }: DataFreshnessProps) {
  const now = useCurrentTime({ intervalMs: 30_000, pauseWhenHidden: true });

  if (isRefreshing) {
    return <span className={`inline-flex items-center gap-1.5 text-xs text-secondary-color font-medium select-none ${className}`}><RefreshCw className="size-3 animate-spin text-primary-color" /><span>Actualizando datos…</span></span>;
  }
  if (!updatedAt) return null;

  const diffMinutes = Math.floor(Math.max(0, now - updatedAt) / 60_000);
  const isStale = diffMinutes >= 5;
  const text = diffMinutes >= 60
    ? `Actualizado hace ${Math.floor(diffMinutes / 60)} ${Math.floor(diffMinutes / 60) === 1 ? 'hora' : 'horas'}`
    : diffMinutes >= 1
      ? `Actualizado hace ${diffMinutes} min`
      : 'Actualizado hace un momento';

  return (
    <span className={`inline-flex items-center gap-1.5 text-xs select-none transition-colors ${isStale ? 'text-amber-600 font-medium' : 'text-secondary-color'} ${className}`} title={isStale ? 'Han pasado más de 5 minutos desde la última confirmación de datos' : text}>
      <Clock className="size-3 shrink-0 opacity-60" />
      <span>{isStale ? `Datos posiblemente desactualizados (${text.toLowerCase()})` : text}</span>
    </span>
  );
}

export default DataFreshness;
