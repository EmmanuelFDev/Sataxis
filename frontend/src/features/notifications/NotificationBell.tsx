import { useEffect, useRef, useState } from 'react';
import { Bell } from 'lucide-react';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { useNotificationCenter } from './NotificationCenterProvider';
import './notificationBell.css';

export function NotificationBell() {
  const center = useNotificationCenter();
  const handledArrival = useRef(0);
  const resetTimer = useRef<number | null>(null);
  const [arrivalCount, setArrivalCount] = useState<number | null>(null);
  useEffect(() => {
    if (center.arrivalSequence <= handledArrival.current || center.unread <= 0) return;
    handledArrival.current = center.arrivalSequence;
    if (resetTimer.current !== null) window.clearTimeout(resetTimer.current);
    setArrivalCount(center.unread);
    resetTimer.current = window.setTimeout(() => {
      setArrivalCount(null);
      resetTimer.current = null;
    }, 1600);
  }, [center.arrivalSequence, center.unread]);
  useEffect(() => () => {
    if (resetTimer.current !== null) window.clearTimeout(resetTimer.current);
  }, []);
  const tooltipText = center.unread > 0
    ? `${center.unread} ${center.unread === 1 ? 'notificación' : 'notificaciones'} sin leer`
    : 'Notificaciones';
  const visibleArrivalCount = arrivalCount === null ? '' : arrivalCount > 99 ? '99+' : String(arrivalCount);
  const countWidthClass = visibleArrivalCount.length >= 3
    ? ' notification-bell-indicator--count-wide'
    : visibleArrivalCount.length === 2
      ? ' notification-bell-indicator--count-medium'
      : '';
  return (
    <TooltipIconButton
      tooltipText={tooltipText}
      tooltipDisabled={center.isOpen}
      tooltipOnFocus={false}
      tooltipSuppressAfterClick
      onClick={center.open}
      triggerClassName="notification-bell-trigger-wrapper"
      className="notification-bell-trigger"
    >
      <Bell
        key={center.arrivalSequence}
        className={`size-5${center.arrivalSequence > 0 ? ' notification-bell-arrival' : ''}`}
      />
      {center.unread > 0 && <span
          className={`notification-bell-indicator${arrivalCount !== null ? ` notification-bell-indicator--count${countWidthClass}` : ''}`}
          aria-hidden="true"
        >
            {arrivalCount !== null && <span
              key={`arrival-count-${center.arrivalSequence}`}
              className="notification-bell-indicator-count-text"
            >{visibleArrivalCount}</span>}
        </span>}
    </TooltipIconButton>
  );
}
