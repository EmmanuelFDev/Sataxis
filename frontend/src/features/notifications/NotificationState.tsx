import { Pill } from '@/shared/ui/Pill/Pill';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import type { NotificationEventState } from './notificationTypes';

export function NotificationState({ state, showDate = true }: { state?: NotificationEventState | null; showDate?: boolean }) {
  const changedAt = state?.changedAt ?? state?.decidedAt;
  return <div className="flex min-w-0 flex-col items-start gap-1" aria-label="Estado actual">
    <Pill variant="slate" size="xs" showIcon
    glowColor={state?.severity === 'Success' ? 'success' : state?.severity === 'Error' ? 'danger'
      : state?.severity === 'Warning' || state?.severity === 'Attention' ? 'warning' : 'slate'}>
    {state?.label ?? 'Estado no disponible'}
    </Pill>
    {showDate && changedAt && <div className="flex flex-wrap items-center gap-1 text-xs text-secondary-color">
      <span>Actualizado:</span><OperationalDateCell value={changedAt} className="!text-xs !text-secondary-color" />
    </div>}
  </div>;
}
