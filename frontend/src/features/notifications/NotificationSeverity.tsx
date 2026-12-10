import { AlertCircle, AlertTriangle, CheckCircle2, Info } from 'lucide-react';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { cn } from '@/lib/utils';
import { Pill, type PillSize } from '@/shared/ui/Pill/Pill';

export type CanonicalSeverity = 'Error' | 'Warning' | 'Success' | 'Attention' | 'Info';

export function getCanonicalSeverity(value?: string): CanonicalSeverity | null {
  const normalized = String(value ?? '').trim().toLowerCase();
  if (['error', 'err', 'fallo', 'fallido'].includes(normalized)) return 'Error';
  if (['warning', 'advertencia', 'aviso', 'alerta'].includes(normalized)) return 'Warning';
  if (['success', 'correcto', 'éxito', 'exito', 'completado', 'ok'].includes(normalized)) return 'Success';
  if (['attention', 'atención', 'atencion', 'requiere atención', 'requiere atencion', 'urgente'].includes(normalized)) return 'Attention';
  if (['info', 'información', 'informacion', 'information'].includes(normalized)) return 'Info';
  return null;
}

export function notificationSeverityLabel(value?: string): string {
  const canonical = getCanonicalSeverity(value);
  switch (canonical) {
    case 'Error':
      return 'Error';
    case 'Warning':
      return 'Advertencia';
    case 'Success':
      return 'Correcto';
    case 'Attention':
      return 'Atención';
    case 'Info':
      return 'Información';
    default:
      return value || 'Información';
  }
}

function renderSeverityIcon(canonical: CanonicalSeverity) {
  switch (canonical) {
    case 'Error':
      return <AlertCircle className="size-3 shrink-0 text-rose-500" strokeWidth={1.75} aria-hidden="true" />;
    case 'Warning':
      return <AlertTriangle className="size-3 shrink-0 text-amber-500" strokeWidth={1.75} aria-hidden="true" />;
    case 'Success':
      return <CheckCircle2 className="size-3 shrink-0 text-emerald-500" strokeWidth={1.75} aria-hidden="true" />;
    case 'Attention':
      return <AlertTriangle className="size-3 shrink-0 text-amber-500" strokeWidth={1.75} aria-hidden="true" />;
    case 'Info':
      return <Info className="size-3 shrink-0 text-blue-500" strokeWidth={1.75} aria-hidden="true" />;
  }
}

export interface NotificationSeverityProps {
  value: string;
  minimal?: boolean;
  size?: PillSize;
  className?: string;
}

export function NotificationSeverity({
  value,
  minimal = false,
  size = 'xs',
  className = '',
}: NotificationSeverityProps) {
  const canonical = getCanonicalSeverity(value);
  const text = notificationSeverityLabel(value);
  const hasIcon = Boolean(canonical);
  const icon = canonical ? renderSeverityIcon(canonical) : null;

  if (minimal) {
    return (
      <UiTooltip
        text={text}
        side="bottom"
        align="center"
        triggerClassName="inline-flex shrink-0 cursor-default"
      >
        <span
          className={cn('inline-flex size-5 items-center justify-center', className)}
          role="img"
          aria-label={`Severidad: ${text}`}
        >
          {icon}
        </span>
      </UiTooltip>
    );
  }

  return (
    <Pill
      variant="slate"
      size={size}
      className={cn(hasIcon ? '!pl-2.5 !pr-3.5' : '', className)}
    >
      <div className="flex items-center justify-center gap-1.5 px-0">
        {hasIcon && (
          <div className="flex items-center justify-center shrink-0">
            {icon}
          </div>
        )}
        <span className="truncate pr-0.5">
          {text}
        </span>
      </div>
    </Pill>
  );
}

export default NotificationSeverity;
