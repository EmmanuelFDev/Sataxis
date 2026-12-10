import type { NotificationFilter } from './notificationTypes';

export type NotificationDrawerSelection =
  | { mode: 'explicit'; ids: string[] }
  | { mode: 'allMatching'; filter: NotificationFilter; excludedIds: string[] };

export const emptyNotificationDrawerSelection = (): NotificationDrawerSelection => ({ mode: 'explicit', ids: [] });

export function notificationSelectionCount(selection: NotificationDrawerSelection, matchingTotal: number) {
  return selection.mode === 'explicit'
    ? selection.ids.length
    : Math.max(0, matchingTotal - selection.excludedIds.length);
}

export function selectedVisibleNotificationIds(selection: NotificationDrawerSelection, visibleIds: readonly string[]) {
  if (selection.mode === 'explicit') return selection.ids;
  const excluded = new Set(selection.excludedIds);
  return visibleIds.filter(id => !excluded.has(id));
}

export function updateVisibleNotificationSelection(
  selection: NotificationDrawerSelection,
  visibleIds: readonly string[],
  selectedVisibleIds: readonly string[],
): NotificationDrawerSelection {
  if (selection.mode === 'explicit') return { mode: 'explicit', ids: [...selectedVisibleIds] };

  const visible = new Set(visibleIds);
  const selected = new Set(selectedVisibleIds);
  const excluded = new Set(selection.excludedIds.filter(id => !visible.has(id)));
  visibleIds.forEach(id => {
    if (!selected.has(id)) excluded.add(id);
  });
  return { ...selection, excludedIds: [...excluded] };
}

export function selectAllMatchingNotifications(
  filter: NotificationFilter,
): NotificationDrawerSelection {
  return { mode: 'allMatching', filter: { ...filter }, excludedIds: [] };
}
