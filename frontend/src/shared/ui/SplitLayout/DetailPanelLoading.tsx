import { type ReactNode } from 'react';
import { Loader2 } from 'lucide-react';
import { cn } from '@/lib/utils';

export interface DetailPanelLoadingProps {
  message?: ReactNode;
  className?: string;
}

export function DetailPanelLoading({
  message = 'Cargando información...',
  className,
}: DetailPanelLoadingProps) {
  return (
    <div
      role="status"
      aria-live="polite"
      aria-busy="true"
      aria-label={typeof message === 'string' ? message : 'Cargando información'}
      className={cn(
        'flex-1 h-full w-full flex flex-col items-center justify-center p-6 gap-3 text-secondary-color select-none',
        className
      )}
    >
      <Loader2 className="w-8 h-8 animate-spin text-secondary-color" />
      {typeof message === 'string' ? (
        <span className="text-xs font-medium text-subtitle-color">{message}</span>
      ) : (
        message
      )}
    </div>
  );
}
