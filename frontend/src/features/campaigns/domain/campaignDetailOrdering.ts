import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';

type SortValue = string | number | null | undefined;
const spanish = new Intl.Collator('es-AR', { sensitivity: 'base', numeric: false });

/** Ordena la colección completa; los valores ausentes van al final en ambos sentidos. */
export function orderCampaignDetail<T>(rows: readonly T[], sort: ColumnSort | null,
  values: (row: T, field: string) => SortValue[], key: (row: T) => string) {
  const entries = rows.map((row, index) => ({ row, index }));
  if (!sort) return entries;
  return entries.sort((a, b) => {
    const left = values(a.row, sort.field);
    const right = values(b.row, sort.field);
    for (let i = 0; i < Math.max(left.length, right.length); i++) {
      const av = left[i]; const bv = right[i];
      const aEmpty = av == null || (typeof av === 'string' && !av.trim()) || (typeof av === 'number' && !Number.isFinite(av));
      const bEmpty = bv == null || (typeof bv === 'string' && !bv.trim()) || (typeof bv === 'number' && !Number.isFinite(bv));
      if (aEmpty !== bEmpty) return aEmpty ? 1 : -1;
      if (aEmpty) continue;
      const compared = typeof av === 'number' && typeof bv === 'number' ? av - bv : spanish.compare(String(av), String(bv));
      if (compared) return sort.direction === 'desc' ? -compared : compared;
    }
    return spanish.compare(key(a.row), key(b.row)) || a.index - b.index;
  });
}
