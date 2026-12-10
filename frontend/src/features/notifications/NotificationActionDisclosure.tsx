import type { ReactNode } from 'react';
import { ExpandableTextToggle } from '@/shared/ui/ExpandableTextToggle/ExpandableTextToggle';

export function NotificationActionDisclosure({ label, message, expanded, available, busy, onExpandedChange, children }: {
  label: string;
  message?: string;
  expanded: boolean;
  available: boolean;
  busy: boolean;
  onExpandedChange: (expanded: boolean) => void;
  children: ReactNode;
}) {
  return <div role="group" aria-label={label} className="mt-1.5 flex min-w-0 flex-col items-start">
    {message && <p className="m-0 w-full break-words text-sm font-normal leading-relaxed text-secondary-color line-clamp-2">
      {message}
    </p>}
    {expanded && available && <div className="mt-3 flex w-full flex-col gap-2.5"
      onClick={event => event.stopPropagation()} onDoubleClick={event => event.stopPropagation()}>
      {children}
    </div>}
    {available && <ExpandableTextToggle expanded={expanded} disabled={busy}
      onToggle={() => onExpandedChange(!expanded)} className="mt-2" />}
  </div>;
}
