import { useCallback, useEffect, useMemo, useState } from 'react';
import { useLocation } from 'react-router-dom';
import type { EntityId } from '@/shared/entityId';
import {
  hasEntitySelectionState,
  stripEntitySelectionState,
} from '@/shared/hooks/entityNavigation';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';

export type ScheduledProcessesTab = 'scheduled' | 'queue';
export type ScheduledProcessMode = 'view' | 'edit';
export type ScheduledProcessSurface = 'detail' | 'result' | 'history';

export type ScheduledProcessSelection =
  | {
      kind: 'job';
      id: EntityId;
      mode: ScheduledProcessMode;
      surface: ScheduledProcessSurface;
    }
  | {
      kind: 'queue';
      id: EntityId;
      mode: ScheduledProcessMode;
      surface: Exclude<ScheduledProcessSurface, 'history'>;
    };

const LEGACY_STATE_KEYS = [
  'jobId',
  'queueItemId',
  'viewId',
  'editId',
  'focusId',
  'itemId',
  'id',
  'mode',
  'tab',
  'view',
] as const;

const ALL_STATE_SELECTION_KEYS = [
  'scheduledProcessesTab',
  'scheduledJobId',
  'scheduledQueueItemId',
  'scheduledProcessMode',
  'scheduledProcessSurface',
  ...LEGACY_STATE_KEYS,
] as const;

function asEntityId(value: unknown): EntityId | null {
  if (typeof value === 'string' && value.trim()) return value;
  if (typeof value === 'number') return String(value);
  return null;
}

function asMode(value: unknown): ScheduledProcessMode {
  return value === 'edit' ? 'edit' : 'view';
}

function asSurface(value: unknown): ScheduledProcessSurface {
  return value === 'result' || value === 'history' ? value : 'detail';
}

function asTab(value: unknown): ScheduledProcessesTab | null {
  if (value === 'queue') return 'queue';
  if (value === 'scheduled' || value === 'jobs') return 'scheduled';
  return null;
}

function stateObject(state: unknown): Record<string, unknown> {
  return state && typeof state === 'object' && !Array.isArray(state)
    ? state as Record<string, unknown>
    : {};
}

function readStateSelection(state: unknown): {
  selection: ScheduledProcessSelection | null;
  canonical: boolean;
} {
  const candidate = stateObject(state);
  const rawMode = candidate.scheduledProcessMode;
  const rawSurface = candidate.scheduledProcessSurface;
  const mode = asMode(candidate.scheduledProcessMode ?? candidate.mode);
  const surface = asSurface(candidate.scheduledProcessSurface);
  const jobId = asEntityId(candidate.scheduledJobId);
  const queueItemId = asEntityId(candidate.scheduledQueueItemId);
  if (jobId) {
    return {
      selection: { kind: 'job', id: jobId, mode, surface },
      canonical: !queueItemId
        && (rawMode === 'view' || rawMode === 'edit')
        && (rawSurface === 'detail' || rawSurface === 'result' || rawSurface === 'history'),
    };
  }

  if (queueItemId) {
    return {
      selection: {
        kind: 'queue',
        id: queueItemId,
        mode,
        surface: surface === 'history' ? 'detail' : surface,
      },
      canonical: (rawMode === 'view' || rawMode === 'edit')
        && (rawSurface === 'detail' || rawSurface === 'result'),
    };
  }

  const legacyJobId = asEntityId(candidate.jobId);
  if (legacyJobId) {
    return {
      selection: { kind: 'job', id: legacyJobId, mode, surface: 'detail' },
      canonical: false,
    };
  }

  const legacyQueueId = asEntityId(candidate.queueItemId);
  if (legacyQueueId) {
    return {
      selection: { kind: 'queue', id: legacyQueueId, mode, surface: 'detail' },
      canonical: false,
    };
  }

  const genericId = asEntityId(candidate.editId)
    ?? asEntityId(candidate.viewId)
    ?? asEntityId(candidate.focusId)
    ?? asEntityId(candidate.itemId)
    ?? asEntityId(candidate.id);
  if (!genericId) return { selection: null, canonical: false };

  const tab = asTab(candidate.tab ?? candidate.view);
  return {
    selection: tab === 'queue'
      ? { kind: 'queue', id: genericId, mode, surface: 'detail' }
      : { kind: 'job', id: genericId, mode, surface: 'detail' },
    canonical: false,
  };
}

export function useScheduledProcessesRouteSelection() {
  const location = useLocation();
  const navigateEntity = useEntityNavigation();
  const stateResolution = useMemo(
    () => readStateSelection(location.state),
    [location.state],
  );
  const selection = stateResolution.selection;
  const state = stateObject(location.state);
  const stateTab = asTab(state.scheduledProcessesTab)
    ?? asTab(state.tab ?? state.view);
  const [activeTab, setActiveTab] = useState<ScheduledProcessesTab>(
    selection?.kind === 'queue' ? 'queue' : stateTab ?? 'scheduled',
  );

  useEffect(() => {
    const nextTab = selection
      ? selection.kind === 'queue' ? 'queue' : 'scheduled'
      : stateTab;
    if (nextTab) setActiveTab(nextTab);
  }, [selection, stateTab]);

  const cleanState = useMemo(
    () => stripEntitySelectionState(location.state, ALL_STATE_SELECTION_KEYS),
    [location.state],
  );
  const hasLegacyState = hasEntitySelectionState(
    location.state,
    LEGACY_STATE_KEYS,
  );
  const writeSelection = useCallback(
    (
      next: ScheduledProcessSelection | null,
      closeBehavior: 'back' | 'replace' = 'back',
      forceReplace = false,
      targetTab: ScheduledProcessesTab = next
        ? next.kind === 'queue' ? 'queue' : 'scheduled'
        : activeTab,
    ) => {
      navigateEntity(
        {
          strategy: 'state',
          pathname: location.pathname,
          selection: [
            ['scheduledProcessesTab', targetTab],
            ['scheduledJobId', next?.kind === 'job' ? next.id : null],
            ['scheduledQueueItemId', next?.kind === 'queue' ? next.id : null],
            ['scheduledProcessMode', next?.mode ?? null],
            ['scheduledProcessSurface', next?.surface ?? null],
            ['jobId', null],
            ['queueItemId', null],
            ['viewId', null],
            ['editId', null],
            ['focusId', null],
            ['itemId', null],
            ['id', null],
            ['mode', null],
            ['tab', null],
            ['view', null],
          ],
          preserveCurrentSearch: true,
          detailHistory: {
            scope: 'worker:scheduled-process',
            open: next !== null,
            currentOpen: selection !== null,
            closeBehavior,
          },
        },
        { replace: forceReplace || undefined, state: cleanState ?? null },
      );
    },
    [activeTab, cleanState, location.pathname, navigateEntity, selection],
  );

  useEffect(() => {
    writeSelection(
      selection,
      'replace',
      true,
      selection
        ? selection.kind === 'queue' ? 'queue' : 'scheduled'
        : stateTab ?? activeTab,
    );
  }, [
    activeTab,
    selection,
    stateTab,
    writeSelection,
  ]);

  const selectScheduledJob = useCallback(
    (
      id: EntityId,
      mode: ScheduledProcessMode = 'view',
      surface: ScheduledProcessSurface = 'detail',
    ) => {
      const next: ScheduledProcessSelection = { kind: 'job', id, mode, surface };
      if (
        stateResolution.canonical
        && !hasLegacyState
        && selection?.kind === next.kind
        && selection.id === next.id
        && selection.mode === next.mode
        && selection.surface === next.surface
      ) return;
      setActiveTab('scheduled');
      writeSelection(next, 'back', false, 'scheduled');
    },
    [hasLegacyState, selection, stateResolution.canonical, writeSelection],
  );

  const selectQueueItem = useCallback(
    (
      id: EntityId,
      mode: ScheduledProcessMode = 'view',
      surface: Exclude<ScheduledProcessSurface, 'history'> = 'detail',
    ) => {
      const next: ScheduledProcessSelection = { kind: 'queue', id, mode, surface };
      if (
        stateResolution.canonical
        && !hasLegacyState
        && selection?.kind === next.kind
        && selection.id === next.id
        && selection.mode === next.mode
        && selection.surface === next.surface
      ) return;
      setActiveTab('queue');
      writeSelection(next, 'back', false, 'queue');
    },
    [hasLegacyState, selection, stateResolution.canonical, writeSelection],
  );

  const clearSelection = useCallback(() => {
    writeSelection(null);
  }, [writeSelection]);

  const selectTab = useCallback(
    (tab: ScheduledProcessesTab) => {
      setActiveTab(tab);
      writeSelection(null, 'replace', false, tab);
    },
    [writeSelection],
  );

  return {
    activeTab,
    selection,
    selectTab,
    selectScheduledJob,
    selectQueueItem,
    clearSelection,
  };
}
