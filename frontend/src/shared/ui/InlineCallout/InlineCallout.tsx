import type { ReactNode } from 'react';
import { AlertCircle, AlertTriangle, CheckCircle2, Info } from 'lucide-react';
import { cn } from '@/lib/utils';

export type InlineCalloutTone = 'info' | 'warning' | 'danger' | 'success' | 'neutral';
export type InlineCalloutSize = 'sm' | 'md';

export interface InlineCalloutProps {
  tone?: InlineCalloutTone;
  size?: InlineCalloutSize;
  title?: ReactNode;
  children?: ReactNode;
  icon?: ReactNode | false;
  action?: ReactNode;
  role?: 'alert' | 'status';
  className?: string;
}

const TONE_STYLES: Record<InlineCalloutTone, { container: string; title: string; icon: string }> = {
  warning: {
    container: 'border-amber-200/80 bg-amber-50/75 text-amber-900 dark:border-amber-900/40 dark:bg-amber-950/25 dark:text-amber-200',
    title: 'text-amber-950 dark:text-amber-100',
    icon: 'text-amber-600 dark:text-amber-400',
  },
  danger: {
    container: 'border-rose-200/80 bg-rose-50/75 text-rose-900 dark:border-rose-900/40 dark:bg-rose-950/25 dark:text-rose-200',
    title: 'text-rose-950 dark:text-rose-100',
    icon: 'text-rose-600 dark:text-rose-400',
  },
  info: {
    container: 'border-blue-200/80 bg-blue-50/70 text-blue-900 dark:border-blue-900/40 dark:bg-blue-950/25 dark:text-blue-200',
    title: 'text-blue-950 dark:text-blue-100',
    icon: 'text-blue-600 dark:text-blue-400',
  },
  success: {
    container: 'border-emerald-200/80 bg-emerald-50/70 text-emerald-900 dark:border-emerald-900/40 dark:bg-emerald-950/25 dark:text-emerald-200',
    title: 'text-emerald-950 dark:text-emerald-100',
    icon: 'text-emerald-600 dark:text-emerald-400',
  },
  neutral: {
    container: 'border-soft bg-[var(--background-muted)] text-secondary-color',
    title: 'text-primary-color',
    icon: 'text-secondary-color',
  },
};

function DefaultToneIcon({ tone, className }: { tone: InlineCalloutTone; className?: string }) {
  switch (tone) {
    case 'warning':
      return <AlertTriangle className={cn('size-4 shrink-0', className)} aria-hidden="true" />;
    case 'danger':
      return <AlertCircle className={cn('size-4 shrink-0', className)} aria-hidden="true" />;
    case 'success':
      return <CheckCircle2 className={cn('size-4 shrink-0', className)} aria-hidden="true" />;
    default:
      return <Info className={cn('size-4 shrink-0', className)} aria-hidden="true" />;
  }
}

/**
 * Aviso o alerta contextual inline canónico de SATAxis.
 * Unifica tono, bordes, densidad, ícono, soporte dark mode y accesibilidad.
 */
export function InlineCallout({
  tone = 'info',
  size = 'md',
  title,
  children,
  icon,
  action,
  role,
  className,
}: InlineCalloutProps) {
  const styles = TONE_STYLES[tone];
  const resolvedRole = role ?? (tone === 'danger' || tone === 'warning' ? 'alert' : 'status');
  const renderedIcon = icon === false
    ? null
    : icon ?? <DefaultToneIcon tone={tone} className={styles.icon} />;

  return (
    <div
      role={resolvedRole}
      aria-live={resolvedRole === 'alert' ? 'assertive' : 'polite'}
      className={cn(
        'flex items-start justify-between gap-3 rounded-xl border text-xs leading-relaxed',
        size === 'sm' ? 'px-3 py-2' : 'px-3.5 py-2.5',
        styles.container,
        className,
      )}
    >
      <div className="flex min-w-0 flex-1 items-start gap-2.5">
        {renderedIcon && <span className="mt-0.5 shrink-0">{renderedIcon}</span>}
        <div className="min-w-0 flex-1 space-y-0.5">
          {title && <div className={cn('font-semibold leading-5', styles.title)}>{title}</div>}
          {children && <div className="min-w-0">{children}</div>}
        </div>
      </div>
      {action && <div className="shrink-0 self-center">{action}</div>}
    </div>
  );
}
