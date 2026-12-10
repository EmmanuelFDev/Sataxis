import { type ReactNode } from 'react';
import { AlertCircle } from 'lucide-react';
import { cn } from '@/lib/utils';
import { SecondaryButton } from '@/shared/ui/Buttons/SecondaryButton';

export interface DetailPanelErrorProps {
  message?: ReactNode;
  icon?: ReactNode;
  className?: string;
  onRetry?: () => void;
}

export function DetailPanelError({
  message = 'No se pudo cargar la información del registro. Es posible que haya sido eliminado o no tenga permisos para acceder.',
  icon,
  className,
  onRetry,
}: DetailPanelErrorProps) {
  return (
    <div
      className={cn(
        'flex-1 flex flex-col items-center justify-center w-full min-h-[160px] p-6 text-center text-sm text-secondary-color select-none gap-3',
        className
      )}
    >
      {icon ?? <AlertCircle className="w-8 h-8 text-amber-500/80" />}
      {typeof message === 'string' ? (
        <p className="max-w-md text-xs leading-relaxed text-secondary-color">{message}</p>
      ) : (
        message
      )}
      {onRetry && <SecondaryButton label="Reintentar" onClick={onRetry} />}
    </div>
  );
}
