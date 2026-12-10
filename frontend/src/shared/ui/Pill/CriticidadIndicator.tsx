import { UiTooltip } from '@/components/tooltip/tooltip';
import { cn } from '@/lib/utils';
import { Pill, type PillSize } from './Pill';

export const PriorityNoneIcon = () => (
  <svg width="16" height="16" viewBox="0 0 16 16" fill="none" xmlns="http://www.w3.org/2000/svg">
    <rect x="1" y="7" width="4" height="2" rx="1" fill="#D1D5DB" />
    <rect x="6" y="7" width="4" height="2" rx="1" fill="#D1D5DB" />
    <rect x="11" y="7" width="4" height="2" rx="1" fill="#D1D5DB" />
  </svg>
);

export const PriorityLowIcon = () => (
  <svg width="16" height="16" viewBox="0 0 16 16" fill="none" xmlns="http://www.w3.org/2000/svg">
    <rect x="1" y="8" width="3" height="6" rx="1" fill="#6B7280" />
    <rect x="6" y="5" width="3" height="9" rx="1" fill="#D1D5DB" />
    <rect x="11" y="2" width="3" height="12" rx="1" fill="#D1D5DB" />
  </svg>
);

export const PriorityMediumIcon = () => (
  <svg width="16" height="16" viewBox="0 0 16 16" fill="none" xmlns="http://www.w3.org/2000/svg">
    <rect x="1" y="8" width="3" height="6" rx="1" fill="#6B7280" />
    <rect x="6" y="5" width="3" height="9" rx="1" fill="#6B7280" />
    <rect x="11" y="2" width="3" height="12" rx="1" fill="#D1D5DB" />
  </svg>
);

export const PriorityHighIcon = ({ className = 'text-secondary-color' }: { className?: string }) => (
  <svg width="16" height="16" viewBox="0 0 16 16" fill="none" xmlns="http://www.w3.org/2000/svg" className={className}>
    <rect x="1" y="8" width="3" height="6" rx="1" fill="currentColor" />
    <rect x="6" y="5" width="3" height="9" rx="1" fill="currentColor" />
    <rect x="11" y="2" width="3" height="12" rx="1" fill="currentColor" />
  </svg>
);

export type CanonicalCriticality = 'None' | 'Low' | 'Medium' | 'High' | 'Critical';

export function normalizeCriticality(val?: string | number | null): CanonicalCriticality {
  if (val === null || val === undefined) return 'None';
  if (typeof val === 'number') {
    switch (val) {
      case 0: return 'None';
      case 1: return 'Low';
      case 2: return 'Medium';
      case 3: return 'High';
      case 4: return 'Critical';
      default: return 'Medium';
    }
  }
  const s = String(val).trim().toLowerCase();
  if (s === 'none' || s === 'ninguno' || s === 'ninguna' || s === '0') return 'None';
  if (s === 'low' || s === 'baja' || s === 'bajo' || s === '1') return 'Low';
  if (s === 'medium' || s === 'media' || s === 'medio' || s === '2') return 'Medium';
  if (s === 'high' || s === 'alta' || s === 'alto' || s === '3') return 'High';
  if (s === 'critical' || s === 'crítica' || s === 'critica' || s === 'crítico' || s === 'critico' || s === '4') return 'Critical';
  return 'Medium';
}

export function translateCriticalityText(canonical: CanonicalCriticality): string {
  switch (canonical) {
    case 'None': return 'Ninguna';
    case 'Low': return 'Baja';
    case 'Medium': return 'Media';
    case 'High': return 'Alta';
    case 'Critical': return 'Crítica';
  }
}

export function formatCriticality(val?: string | number | null): string {
  if (val === null || val === undefined) return '';
  const trimmed = String(val).trim();
  if (!trimmed) return '';
  return translateCriticalityText(normalizeCriticality(trimmed));
}

export interface CriticidadIndicatorProps {
  value?: string | number | null;
  type?: string | number | null; // compatibilidad con snippet
  minimal?: boolean;
  showDot?: boolean;
  size?: PillSize;
  className?: string;
}

export function CriticidadIndicator({
  value,
  type,
  minimal = false,
  size = 'sm',
  className = '',
}: CriticidadIndicatorProps) {
  const resolved = normalizeCriticality(value ?? type);
  const text = translateCriticalityText(resolved);

  const icon = (() => {
    switch (resolved) {
      case 'None':
        return <PriorityNoneIcon />;
      case 'Low':
        return <PriorityLowIcon />;
      case 'Medium':
        return <PriorityMediumIcon />;
      case 'High':
        return <PriorityHighIcon />;
      case 'Critical':
        return <PriorityHighIcon className="text-red-400" />;
    }
  })();

  if (minimal) {
    return (
      <UiTooltip text={text} side="top">

        <div className={cn(
          size == 'xs' ? 'rounded-md p-0.5' :
            size === 'sm' ? 'rounded-md p-1' :
              size === 'md' ? 'rounded-lg p-1.5' :
                size === 'lg' ? 'rounded-xl p-2' : 'rounded-md p-1'
          , 'cursor-pointer transition-colors w-fit inline-flex items-center justify-center', className)}>
          {icon}
        </div>
      </UiTooltip>
    );
  }

  return (
    <Pill
      variant="slate"
      size={size}
      showIcon
      className={cn('min-w-12', className)}
    >
      <div className="flex items-center gap-1.5 px-0">
        <span className="shrink-0 flex items-center justify-center">
          {icon}
        </span>
        <span className="text-secondary-color pr-0.5 truncate font-medium">
          {text}
        </span>
      </div>
    </Pill>
  );
}

export default CriticidadIndicator;
