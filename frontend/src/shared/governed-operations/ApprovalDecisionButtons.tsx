import { UiTooltip } from '@/components/tooltip/tooltip';
import { Button } from '@/components/ui/button';
import { cn } from '@/lib/utils';

/** Mismo orden y estilo en el centro de eventos y en las decisiones de tareas. */
export function ApprovalDecisionButtons({ canApprove, canReject, busy = false, blockReason,
  showApprove = true, showReject = true, onApprove, onReject, className,
}: {
  canApprove: boolean;
  canReject: boolean;
  busy?: boolean;
  blockReason?: string;
  showApprove?: boolean;
  showReject?: boolean;
  onApprove: () => void;
  onReject: () => void;
  className?: string;
}) {
  return <div className={cn('flex flex-wrap items-center gap-2', className)}>
    {showReject && <UiTooltip text={!canReject && blockReason ? blockReason : 'Rechazar la propuesta'} side="top" align="center">
      <Button type="button" variant="outline" size="sm" className="min-w-24 bg-white justify-center"
        disabled={busy || !canReject} onClick={onReject}>Rechazar</Button>
    </UiTooltip>}
    {showApprove && <UiTooltip text={!canApprove && blockReason ? blockReason : 'Aprobar este nivel'} side="top" align="center">
      <Button type="button" size="sm" className="min-w-24 justify-center"
        disabled={busy || !canApprove} onClick={onApprove}>Aprobar</Button>
    </UiTooltip>}
  </div>;
}
