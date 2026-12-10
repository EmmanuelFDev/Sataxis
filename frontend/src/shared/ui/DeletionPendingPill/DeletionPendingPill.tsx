import { ChevronDown, TrashIcon } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Pill } from '@/shared/ui/Pill/Pill';
import { accessModelChangeTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { useEntityOperationContext } from '@/shared/governed-operations/EntityOperationContext';

export interface DeletionPendingPillProps {
  deletionPending?: boolean;
  deletionTaskId?: string | number | null;
  taskId?: string | number | null;
  label?: string;
  className?: string;
  beforeNavigate?: () => boolean | Promise<boolean>;
  readOnly?: boolean;
}

export function DeletionPendingPill({
  deletionPending = true,
  deletionTaskId,
  taskId,
  label = 'Eliminación pendiente',
  className,
  beforeNavigate,
  readOnly = false,
}: DeletionPendingPillProps) {
  const context = useEntityOperationContext();
  if (!deletionPending) return null;

  const resolvedTaskId = deletionTaskId ?? taskId;
  const tooltipTitle = resolvedTaskId ? `${label}. Tarea ${resolvedTaskId}` : label;

  const pill = (
    <Pill
      size="sm"
      variant="slate" glowColor="amber" showIcon
      className={`governedTaskPill flex items-center gap-2 ${className ?? ''}`.trim()}
      title={tooltipTitle}
      tooltipTriggerClassName="inline-flex min-w-0 max-w-full"
    >
      {!context && <TrashIcon className="h-4 w-4 shrink-0 text-secondary-color" />}
      <span className="governedTaskPillLabel text-primary-color text-xs font-medium">
        {label}
      </span>
      {context && resolvedTaskId && <ChevronDown className="size-3 shrink-0 text-secondary-color" aria-hidden="true" />}
    </Pill>
  );

  return resolvedTaskId ? (
    <Link
      {...accessModelChangeTaskNavigation(String(resolvedTaskId))}
      className="governedTaskPillTrigger inline-flex rounded-md no-underline outline-none hover:no-underline"
      data-operation-trigger={String(resolvedTaskId)}
      aria-haspopup={context ? 'menu' : undefined}
      aria-expanded={context ? context.menuTaskId === String(resolvedTaskId) : undefined}
      aria-label={`${label}. ${context ? readOnly ? 'Ver estado' : 'Ver acciones' : 'Ir a tarea gobernada'}`}
      onClick={event => {
        event.stopPropagation();
        if (context && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey && event.button === 0) {
          event.preventDefault(); context.open({ taskId: String(resolvedTaskId), canManageFromContext: !readOnly, beforeNavigate, anchor: event.currentTarget });
        }
      }}
    >
      {pill}
    </Link>
  ) : pill;
}
