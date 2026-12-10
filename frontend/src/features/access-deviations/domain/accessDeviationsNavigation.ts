import type { EntityId } from '@/shared/entityId';

export type AccessDeviationsTab = 'deviations' | 'exceptions';

export interface AccessDeviationsRouteState {
  tab: AccessDeviationsTab;
  runId?: EntityId;
  runName?: string;
  deviationId?: EntityId;
  exceptionId?: EntityId;
  deviationIds?: EntityId[];
  view?: 'pending' | 'history';
}

export function accessDeviationsForRunNavigation(runId: EntityId) {
  return {
    to: '/accessdeviations',
    state: {
      tab: 'deviations',
      runId: String(runId),
      view: 'history',
    } satisfies AccessDeviationsRouteState,
  } as const;
}

export function accessDeviationNavigation(
  deviationId: EntityId,
  filter?: string,
) {
  return {
    to: '/accessdeviations',
    state: {
      tab: 'deviations',
      deviationId: String(deviationId),
      ...(filter?.trim() ? { filter: filter.trim() } : {}),
    },
  } as const;
}

export function readAccessDeviationsRouteState(
  value: unknown,
): AccessDeviationsRouteState | null {
  if (!value || typeof value !== 'object') return null;

  const record = value as Record<string, unknown>;
  const tab = record.tab === 'exceptions' ? 'exceptions' : 'deviations';
  const runId = typeof record.runId === 'string' && record.runId.trim()
    ? record.runId.trim()
    : undefined;
  const runName = typeof record.runName === 'string' && record.runName.trim()
    ? record.runName.trim()
    : undefined;
  const deviationId = typeof record.deviationId === 'string' && record.deviationId.trim()
    ? record.deviationId.trim()
    : undefined;
  const exceptionId = typeof record.exceptionId === 'string' && record.exceptionId.trim()
    ? record.exceptionId.trim()
    : undefined;
  const deviationIds = Array.isArray(record.deviationIds)
    ? record.deviationIds
        .filter((id): id is string => typeof id === 'string' && Boolean(id.trim()))
        .map(id => id.trim())
    : undefined;

  if (!runId && !deviationId && !exceptionId && !deviationIds && record.tab !== 'deviations' && record.tab !== 'exceptions'
      && record.view !== 'pending' && record.view !== 'history') {
    return null;
  }

  const view = record.view === 'history' ? 'history' : record.view === 'pending' ? 'pending' : undefined;
  return { tab, runId, runName, deviationId, exceptionId, deviationIds, view };
}
