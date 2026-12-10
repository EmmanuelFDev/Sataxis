import { TooltipIconButton } from '@/components/TooltipIconButton';
import { Pause, Play } from 'lucide-react';
import React from 'react';

export interface WorkerProcessingToggleProps {
  isPaused: boolean;
  isLoading?: boolean;
  onToggle: (nextStatePaused: boolean) => void;
  className?: string;
}

export const WorkerProcessingToggle: React.FC<WorkerProcessingToggleProps> = ({
  isPaused,
  isLoading = false,
  onToggle,
  className = '',
}) => {
  const handleClick = () => {
    if (isLoading) return;
    onToggle(!isPaused);
  };

  return (
    <div className={className}>
      <TooltipIconButton
        tooltipText={isPaused ? 'Reanudar procesamiento' : 'Pausar procesamiento'}
        onClick={handleClick}
        disabled={isLoading}
        aria-label={isPaused ? 'Reanudar procesamiento' : 'Pausar procesamiento'}
        className="gap-1 !px-2 text-sm font-medium text-secondary-color"
      >
        <div className="flex h-5 w-5 items-center justify-center rounded-full bg-muted text-muted-foreground">
          {isPaused
            ? <Play className="size-3 shrink-0 fill-current" />
            : <Pause className="size-3 shrink-0" />}
        </div>
        <span className="hidden lg:inline">{isPaused ? 'Reanudar' : 'Pausar'}</span>
      </TooltipIconButton>
    </div>
  );
};
