import { Pause, Play } from 'lucide-react';
import { TooltipIconButton } from '@/components/TooltipIconButton';

export interface ScheduledJobsPageActionsProps {
  queuePaused: boolean;
  loading?: boolean;
  onToggleQueue: () => void;
}

export function ScheduledJobsPageActions({
  queuePaused,
  loading = false,
  onToggleQueue,
}: ScheduledJobsPageActionsProps) {
  const label = queuePaused ? 'Reanudar cola' : 'Pausar cola';
  return (
    <TooltipIconButton
      tooltipText={label}
      disabled={loading}
      onClick={onToggleQueue}
      className="gap-1 !px-2 text-xs font-medium text-secondary-color"
    >
      {queuePaused ? (
        <>
          <Play className="size-3 shrink-0 text-grey-600" />
          <span className="hidden lg:inline">Reanudar</span>
        </>
      ) : (
        <>
          <Pause className="size-3 shrink-0 text-grey-600" />
          <span className="hidden lg:inline">Pausar</span>
        </>
      )}
    </TooltipIconButton>
  );
}
