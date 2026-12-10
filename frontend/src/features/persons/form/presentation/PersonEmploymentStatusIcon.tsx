import {
  CalendarClock,
  CirclePause,
  CircleX,
} from 'lucide-react';
import { cn } from '@/lib/utils';
import { StatusIndicatorIcon } from '@/shared/ui/StatusIndicatorIcon';
import {
  canonicalPersonStatus,
  type PersonEmploymentStatus,
} from '../domain/personPresentation';

const PERSON_STATUS_ICON_CLASS: Record<PersonEmploymentStatus, string> = {
  Active: '',
  Inactive: '',
  Leave: 'text-secondary-color',
  Suspended: 'text-secondary-color',
  Terminated: 'text-[var(--danger)]',
};

export function PersonEmploymentStatusIcon({
  status,
  className,
}: {
  status?: string | null;
  className?: string;
}) {
  const canonical = canonicalPersonStatus(status);
  if (!canonical) return null;

  const props = {
    'aria-hidden': true,
    className: cn('size-4 shrink-0', PERSON_STATUS_ICON_CLASS[canonical], className),
    'data-person-status-icon': canonical,
  } as const;

  switch (canonical) {
    case 'Active':
      return (
        <span className="inline-flex shrink-0" data-person-status-icon={canonical}>
          <StatusIndicatorIcon tone="active" className={className} />
        </span>
      );
    case 'Inactive':
      return (
        <span className="inline-flex shrink-0" data-person-status-icon={canonical}>
          <StatusIndicatorIcon tone="inactive" className={className} />
        </span>
      );
    case 'Leave':
      return <CalendarClock {...props} />;
    case 'Suspended':
      return <CirclePause {...props} />;
    case 'Terminated':
      return <CircleX {...props} />;
  }
}
