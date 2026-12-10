import type { AnyRecord } from '../../../utils/display';
import type { ColumnSort } from '../../../shared/ui/DataTable/SortableHeader';
import { number, scopeLabel, statusLabel, text } from './campaignPresentation';

const collator = new Intl.Collator('es', { sensitivity: 'base', numeric: false });
const values: Record<string, (row: AnyRecord) => string | number | null> = {
  name: row => text(row, 'name').trim(),
  scope: row => text(row, 'scopeType').trim() ? scopeLabel(text(row, 'scopeType')) : null,
  createdBy: row => text(row, 'CreatedByName', 'createdByName', 'CreatedBy', 'createdBy') || 'SATAxis',
  status: statusLabel,
  startDate: row => Date.parse(text(row, 'startDate')),
  endDate: row => Date.parse(text(row, 'endDate')),
  nextOccurrenceAt: row => Date.parse(text(row, 'nextOccurrenceAt')),
  lastRunAt: row => Date.parse(text(row, 'lastRunAt')),
  totalItems: row => number(row, 'totalItems'),
  lastRunDeviationCount: row => number(row, 'lastRunDeviationCount'),
  currentDeviationCount: row => text(row, 'currentResultRunNumber') ? number(row, 'currentDeviationCount') : null,
};

export function orderCampaignList(rows: AnyRecord[], sort: ColumnSort | null) {
  if (!sort || !values[sort.field]) return rows;
  const valueOf = values[sort.field];
  const missing = (value: string | number | null) => value === null || value === '' || typeof value === 'number' && !Number.isFinite(value);
  return [...rows].sort((a, b) => {
    const left = valueOf(a), right = valueOf(b);
    const tie = text(a, 'id').localeCompare(text(b, 'id'));
    if (missing(left) || missing(right)) return missing(left) ? missing(right) ? tie : 1 : -1;
    const comparison = typeof left === 'number' && typeof right === 'number' ? left - right : collator.compare(String(left), String(right));
    return (sort.direction === 'desc' ? -comparison : comparison) || tie;
  });
}
