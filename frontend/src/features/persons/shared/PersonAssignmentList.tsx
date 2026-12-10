import type { ItemListOrEmptyProps } from '@/shared/ui/ItemListOrEmpty';
import { ItemListOrEmpty } from '@/shared/ui/ItemListOrEmpty';

export type PersonAssignmentListProps<T> = ItemListOrEmptyProps<T>;

function assignmentDisplayPriority(item: unknown) {
  if (!item || typeof item !== 'object') return 1;

  const assignment = item as {
    isPrimary?: boolean | string;
    deletionPending?: boolean;
    deletionTaskId?: unknown;
    governedOperations?: unknown[];
    normalizedStatus?: string;
    status?: string;
    statusLabel?: string;
  };

  if (assignment.deletionPending || assignment.deletionTaskId || assignment.governedOperations?.length) return 2;
  const isPrimary = assignment.isPrimary === true || String(assignment.isPrimary).toLowerCase() === 'true';
  const normalizedStatus = String(
    assignment.normalizedStatus ?? assignment.statusLabel ?? assignment.status ?? '',
  ).trim().toLowerCase();
  const isCurrent =
    normalizedStatus === 'current' ||
    normalizedStatus === 'vigente' ||
    normalizedStatus === 'active';

  if (isPrimary && isCurrent) return 0;
  return 1;
}

/**
 * Lista estándar para asignaciones en la ficha de Persona,
 * respaldada por el componente agnóstico ItemListOrEmpty.
 */
export function PersonAssignmentList<T>(props: PersonAssignmentListProps<T>) {
  const orderedItems = [...props.items].sort(
    (left, right) => assignmentDisplayPriority(left) - assignmentDisplayPriority(right),
  );

  return <ItemListOrEmpty {...props} items={orderedItems} />;
}

export default PersonAssignmentList;
