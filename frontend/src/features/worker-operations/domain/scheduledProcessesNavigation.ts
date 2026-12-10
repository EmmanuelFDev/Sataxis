import type { EntityId } from '@/shared/entityId';
import type {
  ScheduledProcessMode,
  ScheduledProcessSurface,
} from '../hooks/useScheduledProcessesRouteSelection';

export interface ScheduledProcessNavigationState {
  scheduledProcessesTab: 'scheduled' | 'queue';
  scheduledJobId?: EntityId;
  scheduledQueueItemId?: EntityId;
  scheduledProcessMode: ScheduledProcessMode;
  scheduledProcessSurface: ScheduledProcessSurface;
}

export function scheduledJobNavigation(
  id: EntityId,
  mode: ScheduledProcessMode = 'view',
  surface: ScheduledProcessSurface = 'detail',
) {
  return {
    to: '/scheduled-jobs',
    state: {
      scheduledProcessesTab: 'scheduled',
      scheduledJobId: id,
      scheduledProcessMode: mode,
      scheduledProcessSurface: surface,
    } satisfies ScheduledProcessNavigationState,
  } as const;
}

export function scheduledQueueItemNavigation(
  id: EntityId,
  mode: ScheduledProcessMode = 'view',
  surface: Exclude<ScheduledProcessSurface, 'history'> = 'detail',
) {
  return {
    to: '/scheduled-jobs',
    state: {
      scheduledProcessesTab: 'queue',
      scheduledQueueItemId: id,
      scheduledProcessMode: mode,
      scheduledProcessSurface: surface,
    } satisfies ScheduledProcessNavigationState,
  } as const;
}
