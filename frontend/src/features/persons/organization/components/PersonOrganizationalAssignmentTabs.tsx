import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { ReactNode } from 'react';
import { PersonAssignmentList } from '@/features/persons/shared/PersonAssignmentList';
import type { PersonOrganizationalAssignment, PersonOrganizationalMovement } from '../domain/personOrganization.types';
import { getPersonOrganizationalMovementTab } from '../domain/personOrganizationalMovementPresentation';
import { usePersonAssignmentTabNotifications } from '../hooks/usePersonAssignmentTabNotifications';

export interface PersonOrganizationalAssignmentTabsProps {
  assignments: PersonOrganizationalAssignment[];
  trackingAssignments?: PersonOrganizationalAssignment[];
  trackingKey?: string;
  isLoading?: boolean;
  isRefreshing?: boolean;
  isSearching?: boolean;
  renderItem: (assignment: PersonOrganizationalAssignment) => ReactNode;
  movements?: PersonOrganizationalMovement[];
  renderMovement?: (movement: PersonOrganizationalMovement) => ReactNode;
}

type AssignmentTabEntry =
  | { kind: 'assignment'; assignment: PersonOrganizationalAssignment }
  | { kind: 'movement'; movement: PersonOrganizationalMovement };

function assignedDisplayPriority(assignment: PersonOrganizationalAssignment) {
  if (assignment.isPrimary && assignment.normalizedStatus === 'Current') return 0;
  if (assignment.deletionPending || assignment.deletionTaskId || assignment.governedOperations?.length) return 2;
  return 1;
}

function historyEntryTime(
  entry: AssignmentTabEntry,
  assignmentsById: Map<string, PersonOrganizationalAssignment>,
) {
  const effectiveAt = entry.kind === 'assignment'
    ? entry.assignment.validTo ?? entry.assignment.validFrom
    : entry.movement.cancelledAt
      ?? entry.movement.compensatedAt
      ?? (entry.movement.hasReturned ? entry.movement.effectiveReturnAt ?? entry.movement.returnAt : null)
      ?? assignmentsById.get(entry.movement.targetAssignmentId)?.validTo
      ?? entry.movement.startAt;
  const timestamp = Date.parse(effectiveAt ?? '');
  return Number.isFinite(timestamp) ? timestamp : Number.NEGATIVE_INFINITY;
}

function AssignmentList({
  label,
  entries,
  isLoading,
  emptyMessage,
  renderItem,
  renderMovement,
}: {
  label: string;
  entries: AssignmentTabEntry[];
  isLoading?: boolean;
  emptyMessage: string;
  renderItem: (assignment: PersonOrganizationalAssignment) => ReactNode;
  renderMovement?: (movement: PersonOrganizationalMovement) => ReactNode;
}) {
  return (
    <PersonAssignmentList
      label={label}
      items={entries}
      isLoading={isLoading}
      loadingMessage="Cargando posiciones organizativas..."
      getItemKey={item => item.kind === 'assignment' ? `assignment-${item.assignment.id}` : `movement-${item.movement.id}`}
      estimateSize={54}
      minHeight="auto"
      maxHeight="auto"
      emptyMessage={emptyMessage}
      renderItem={item => item.kind === 'assignment' ? renderItem(item.assignment) : renderMovement?.(item.movement)}
    />
  );
}

export function PersonOrganizationalAssignmentTabs({
  assignments,
  trackingAssignments = assignments,
  trackingKey,
  isLoading = false,
  isRefreshing = false,
  isSearching = false,
  renderItem,
  movements = [],
  renderMovement,
}: PersonOrganizationalAssignmentTabsProps) {
  const { activeTab, hasScheduledUpdates, handleTabChange } = usePersonAssignmentTabNotifications({
    assignments: trackingAssignments,
    isReady: !isLoading && !isRefreshing,
    scopeKey: trackingKey,
  });
  const assigned = assignments
    .filter(
      (assignment) =>
        assignment.isHistorical === false && assignment.normalizedStatus === 'Current',
    )
    .sort((left, right) => assignedDisplayPriority(left) - assignedDisplayPriority(right));
  const scheduledMovements = renderMovement ? movements.filter(x => getPersonOrganizationalMovementTab(x) === 'scheduled') : [];
  const historicalMovements = renderMovement ? movements.filter(x => getPersonOrganizationalMovementTab(x) === 'history') : [];
  // Un movimiento futuro representa la ida y el retorno; no duplicar sus períodos.
  const plannedPeriodIds = new Set(scheduledMovements.flatMap(x => [x.targetAssignmentId, x.returnAssignmentId]));
  const historicalTargetIds = new Set(historicalMovements.map(x => x.targetAssignmentId));
  const scheduled = assignments.filter(
    (assignment) =>
      assignment.isHistorical === false && assignment.normalizedStatus === 'Scheduled'
      && !plannedPeriodIds.has(String(assignment.id)),
  );
  const historical = assignments.filter(assignment => assignment.isHistorical === true
    && !historicalTargetIds.has(String(assignment.id)));
  const assignmentsById = new Map(trackingAssignments.map(assignment => [String(assignment.id), assignment]));
  const historicalEntries: AssignmentTabEntry[] = [
    ...historical.map(assignment => ({ kind: 'assignment' as const, assignment })),
    ...historicalMovements.map(movement => ({ kind: 'movement' as const, movement })),
  ];
  historicalEntries.sort((left, right) => {
    const leftTime = historyEntryTime(left, assignmentsById);
    const rightTime = historyEntryTime(right, assignmentsById);
    return leftTime === rightTime ? 0 : leftTime > rightTime ? -1 : 1;
  });

  return (
    <Tabs
      value={activeTab}
      onValueChange={handleTabChange}
      ariaLabel="Asignaciones organizativas"
      headerClassName="mb-2 mx-[-0.8rem] px-0 shrink-0"
      contentClassName="flex min-h-0 flex-1 flex-col overflow-hidden mt-[-5px]"
      className="flex min-h-0 flex-1 flex-col"
      tabClassName='px-0'
    >
      <Tab name="assigned" label="Vigentes">
        <AssignmentList
          label="Vigentes"
          entries={assigned.map(assignment => ({ kind: 'assignment', assignment }))}
          isLoading={isLoading}
          emptyMessage={
            isSearching
              ? 'Sin puestos asignados coincidentes con la búsqueda.'
              : 'No hay asignaciones organizativas vigentes.'
          }
          renderItem={renderItem}
        />
      </Tab>
      <Tab name="scheduled" label={<ScheduledTabLabel hasUpdates={hasScheduledUpdates} />}>
        <AssignmentList
          label="Programados"
          entries={[
            ...scheduled.map(assignment => ({ kind: 'assignment' as const, assignment })),
            ...scheduledMovements.map(movement => ({ kind: 'movement' as const, movement })),
          ]}
          renderMovement={renderMovement}
          isLoading={isLoading}
          emptyMessage={
            isSearching
              ? 'Sin puestos programados coincidentes con la búsqueda.'
              : 'No hay cambios organizativos programados.'
          }
          renderItem={renderItem}
        />
      </Tab>
      <Tab name="history" label="Historial">
        <AssignmentList
          label="Historial"
          entries={historicalEntries}
          renderMovement={renderMovement}
          isLoading={isLoading}
          emptyMessage={
            isSearching
              ? 'Sin puestos históricos coincidentes con la búsqueda.'
              : 'No hay asignaciones organizativas históricas.'
          }
          renderItem={renderItem}
        />
      </Tab>
    </Tabs>
  );
}

export default PersonOrganizationalAssignmentTabs;

function ScheduledTabLabel({ hasUpdates }: { hasUpdates: boolean }) {
  return (
    <span className="relative inline-flex items-center">
      <span>Programados</span>
      {hasUpdates && (
        <span
          aria-hidden="true"
          title="Hay cambios nuevos sin revisar"
          className="pointer-events-none absolute rounded-full bg-rose-500"
          style={{ width: 6, height: 6, right: -7, top: -2 }}
        />
      )}
    </span>
  );
}
