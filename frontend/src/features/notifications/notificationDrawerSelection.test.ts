import { describe, expect, it } from 'vitest';
import {
  notificationSelectionCount,
  selectAllMatchingNotifications,
  selectedVisibleNotificationIds,
  updateVisibleNotificationSelection,
} from './notificationDrawerSelection';
import { initialNotificationFilter } from './notificationTypes';

describe('selección global del drawer de notificaciones', () => {
  it('representa todo el alcance sin enumerar las filas no cargadas', () => {
    const selection = selectAllMatchingNotifications(initialNotificationFilter);

    expect(notificationSelectionCount(selection, 1250)).toBe(1250);
    expect(selectedVisibleNotificationIds(selection, ['a', 'b', 'c'])).toEqual(['a', 'b', 'c']);
  });

  it('conserva exclusiones puntuales al cargar otras páginas y permite reincorporarlas', () => {
    const all = selectAllMatchingNotifications(initialNotificationFilter);
    const withoutB = updateVisibleNotificationSelection(all, ['a', 'b', 'c'], ['a', 'c']);

    expect(withoutB.mode).toBe('allMatching');
    expect(notificationSelectionCount(withoutB, 1250)).toBe(1249);
    expect(selectedVisibleNotificationIds(withoutB, ['b', 'd'])).toEqual(['d']);

    const restored = updateVisibleNotificationSelection(withoutB, ['b', 'd'], ['b', 'd']);
    expect(notificationSelectionCount(restored, 1250)).toBe(1250);
    expect(restored.mode === 'allMatching' ? restored.excludedIds : []).toEqual([]);
  });
});
