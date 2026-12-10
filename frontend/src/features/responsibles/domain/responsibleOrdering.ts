import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { RESPONSIBLE_OWNER_FIELD_LABELS } from '../constants';
import { getCanonicalPriority, responsiblePriorityLabel, responsibleStatusLabel } from './responsiblePresentation';
import type { ResponsibleRow } from './types/responsibleTypes';

export function orderResponsibleRows(rows: ResponsibleRow[], sort: ColumnSort | null): ResponsibleRow[] {
  if (!sort) return rows;
  const values = (row: ResponsibleRow): string[] => {
    switch (sort.field) {
      case 'objectName': return [row.objectName, row.objectCode];
      case 'personName': return row.hasOwner ? [row.personName, row.personEmail] : ['', ''];
      case 'criticality': return [responsiblePriorityLabel(row.criticality)];
      case 'scope': return [row.scope];
      case 'responsibility': return [RESPONSIBLE_OWNER_FIELD_LABELS[row.ownerField] ?? row.responsibility];
      case 'status': return [responsibleStatusLabel(row.status)];
      default: return [];
    }
  };
  return [...rows].sort((left, right) => {
    if (sort.field === 'criticality') {
      const unknown = Number(!getCanonicalPriority(left.criticality)) - Number(!getCanonicalPriority(right.criticality));
      if (unknown) return unknown;
    }
    const a = values(left);
    const b = values(right);
    for (let index = 0; index < a.length; index++) {
      const first = a[index].trim();
      const second = b[index].trim();
      const missing = Number(!first) - Number(!second);
      const compared = missing || first.localeCompare(second, 'es', { sensitivity: 'base', numeric: false })
        * (sort.direction === 'desc' ? -1 : 1);
      if (compared) return compared;
    }
    return left.id.localeCompare(right.id);
  });
}
