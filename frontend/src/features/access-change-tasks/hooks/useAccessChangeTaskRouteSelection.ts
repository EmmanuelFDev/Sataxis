import { useCallback, useEffect, useMemo, useState } from 'react';
import { useLocation } from 'react-router-dom';
import type { EntityId } from '@/shared/entityId';
import { stripEntitySelectionState } from '@/shared/hooks/entityNavigation';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
import type { AccessChangeTaskSelection } from '../domain/accessChangeTask.types';
import { readConflictTask } from '../domain/accessChangeTasksNavigation';
import type {
  AccessChangeTaskRouteState,
  AccessChangeTaskTab,
} from '../domain/accessChangeTasksNavigation';

export type {
  AccessChangeTaskTab,
  AccessChangeTaskRouteState,
} from '../domain/accessChangeTasksNavigation';

const LEGACY_STATE_KEYS = [
  'id',
  'itemId',
  'taskId',
  'modelTaskId',
  'viewId',
  'editId',
  'focusId',
  'mode',
  'tab',
  'view',
] as const;

interface ResolvedTaskTarget {
  id: EntityId | null;
  tab: AccessChangeTaskTab;
}

function asEntityId(value: unknown): EntityId | null {
  if (typeof value === 'string' && value.trim()) return value;
  if (typeof value === 'number') return String(value);
  return null;
}

function asTab(value: unknown): AccessChangeTaskTab | null {
  return value === 'model' || value === 'access' ? value : null;
}

function readLegacyState(state: unknown): ResolvedTaskTarget | null {
  if (!state || typeof state !== 'object') return null;
  const candidate = state as AccessChangeTaskRouteState;
  const explicitTab = asTab(candidate.tab);
  const modelTaskId = asEntityId(candidate.modelTaskId);
  const remediationTaskId = asEntityId(candidate.taskId);
  const genericId =
    asEntityId(candidate.viewId) ??
    asEntityId(candidate.editId) ??
    asEntityId(candidate.focusId) ??
    asEntityId(candidate.itemId) ??
    asEntityId(candidate.id);

  if (explicitTab === 'model') {
    return {
      id: modelTaskId ?? remediationTaskId ?? genericId,
      tab: 'model',
    };
  }
  if (explicitTab === 'access') {
    return {
      id: remediationTaskId ?? modelTaskId ?? genericId,
      tab: 'access',
    };
  }
  if (modelTaskId) return { id: modelTaskId, tab: 'model' };
  if (remediationTaskId) return { id: remediationTaskId, tab: 'access' };

  return genericId
    ? { id: genericId, tab: 'model' }
    : null;
}

export function useAccessChangeTaskRouteSelection() {
  const location = useLocation();
  const navigateEntity = useEntityNavigation();
  const navigationTarget = useMemo(
    () => readLegacyState(location.state) ?? readLegacyState(readConflictTask(location.search)),
    [location.state, location.search],
  );
  const navigationTab = navigationTarget?.tab ?? null;

  const [activeTab, setActiveTab] = useState<AccessChangeTaskTab>(
    navigationTab ?? 'model',
  );

  useEffect(() => {
    if (navigationTab && navigationTab !== activeTab) {
      setActiveTab(navigationTab);
    }
  }, [activeTab, navigationTab]);

  const cleanState = useMemo(
    () => stripEntitySelectionState(location.state, LEGACY_STATE_KEYS),
    [location.state],
  );
  const writeSelection = useCallback(
    (
      tab: AccessChangeTaskTab,
      id: EntityId | null,
      closeBehavior: 'back' | 'replace' = 'back',
    ) => {
      navigateEntity(
        {
          strategy: 'state',
          selection: [
            ['tab', tab],
            ['modelTaskId', tab === 'model' ? id : null],
            ['taskId', tab === 'access' ? id : null],
            ['itemId', null],
            ['viewId', null],
            ['editId', null],
            ['focusId', null],
            ['id', null],
            ['mode', id ? 'view' : null],
            ['view', null],
          ],
          detailHistory: {
            scope: 'access-change-tasks:detail',
            open: id !== null,
            currentOpen: navigationTarget?.id !== null && navigationTarget?.id !== undefined,
            closeBehavior,
          },
        },
        { state: cleanState ?? null },
      );
    },
    [cleanState, navigateEntity, navigationTarget?.id],
  );

  useEffect(() => {
    if (!location.pathname.startsWith('/access-change-tasks')) return;
    writeSelection(
      navigationTab ?? activeTab,
      navigationTarget?.id ?? null,
      'replace',
    );
  }, [activeTab, location.pathname, navigationTab, navigationTarget?.id, writeSelection]);

  const selection: AccessChangeTaskSelection | null =
    navigationTarget?.id && navigationTab
      ? {
          kind: navigationTab === 'access' ? 'remediation' : 'model',
          id: navigationTarget.id,
        }
      : null;

  const selectTab = useCallback(
    (tab: AccessChangeTaskTab) => {
      setActiveTab(tab);
      writeSelection(tab, null, 'replace');
    },
    [writeSelection],
  );

  const selectItem = useCallback(
    (kind: AccessChangeTaskTab, id: EntityId) => {
      setActiveTab(kind);
      writeSelection(kind, id);
    },
    [writeSelection],
  );

  const clearSelection = useCallback(() => {
    writeSelection(activeTab, null);
  }, [activeTab, writeSelection]);

  const navigateToWorkerJob = useCallback(
    (jobId: EntityId) => {
      navigateEntity(
        {
          strategy: 'state',
          pathname: '/worker-operations',
          preserveCurrentSearch: false,
          selection: [['itemId', jobId], ['mode', 'view']],
        },
      );
    },
    [navigateEntity],
  );

  return {
    activeTab,
    selection,
    selectTab,
    selectItem,
    clearSelection,
    navigateToWorkerJob,
  };
}
