import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { PersonOrganizationalAssignment } from '../domain/personOrganization.types';

export type PersonAssignmentTabId = 'assigned' | 'scheduled' | 'history';

function scheduledAssignmentIds(
  assignments: readonly PersonOrganizationalAssignment[],
): Set<string> {
  return new Set(
    assignments
      .filter(
        (assignment) =>
          !assignment.isHistorical && assignment.normalizedStatus === 'Scheduled',
      )
      .map((assignment) => String(assignment.id)),
  );
}

function receivedNewIds(previous: Set<string>, current: Set<string>): boolean {
  return [...current].some((id) => !previous.has(id));
}

export interface UsePersonAssignmentTabNotificationsOptions {
  assignments: readonly PersonOrganizationalAssignment[];
  isReady: boolean;
  scopeKey?: string;
}

export function usePersonAssignmentTabNotifications({
  assignments,
  isReady,
  scopeKey = '',
}: UsePersonAssignmentTabNotificationsOptions) {
  const [activeTab, setActiveTab] = useState<PersonAssignmentTabId>('assigned');
  const [hasScheduledUpdates, setHasScheduledUpdates] = useState(false);
  const previousScheduledIdsRef = useRef<Set<string> | null>(null);
  const currentScheduledIds = useMemo(() => scheduledAssignmentIds(assignments), [assignments]);

  useEffect(() => {
    previousScheduledIdsRef.current = null;
    setHasScheduledUpdates(false);
    setActiveTab('assigned');
  }, [scopeKey]);

  useEffect(() => {
    if (!isReady) return;

    const previousScheduledIds = previousScheduledIdsRef.current;
    if (!previousScheduledIds) {
      previousScheduledIdsRef.current = currentScheduledIds;
      return;
    }

    if (activeTab === 'scheduled') {
      setHasScheduledUpdates(false);
    } else if (receivedNewIds(previousScheduledIds, currentScheduledIds)) {
      setHasScheduledUpdates(true);
    }

    previousScheduledIdsRef.current = currentScheduledIds;
  }, [activeTab, currentScheduledIds, isReady]);

  const handleTabChange = useCallback((nextTab: PersonAssignmentTabId) => {
    setActiveTab(nextTab);
    if (nextTab === 'scheduled') setHasScheduledUpdates(false);
  }, []);

  return {
    activeTab,
    hasScheduledUpdates,
    handleTabChange,
  };
}
