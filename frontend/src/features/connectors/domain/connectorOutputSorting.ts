type OutputColumnType = 'string' | 'number' | 'boolean';

const textComparer = new Intl.Collator('es', { sensitivity: 'base', numeric: false });

function isEmpty(value: unknown) {
  return value == null || (typeof value === 'string' && value.trim() === '');
}

export function outputColumnType(rows: Record<string, unknown>[], field: string): OutputColumnType | null {
  let type: OutputColumnType | null = null;
  for (const row of rows) {
    const value = row[field];
    if (isEmpty(value)) continue;
    const current = typeof value;
    if (current !== 'string' && current !== 'number' && current !== 'boolean') return null;
    if (typeof value === 'number' && !Number.isFinite(value)) return null;
    if (type !== null && type !== current) return null;
    type = current;
  }
  return type;
}

export function compareOutputValues(left: unknown, right: unknown, descending: boolean): number {
  const leftEmpty = isEmpty(left);
  const rightEmpty = isEmpty(right);
  if (leftEmpty || rightEmpty) return leftEmpty === rightEmpty ? 0 : leftEmpty ? 1 : -1;
  const comparison = typeof left === 'number' && typeof right === 'number'
    ? left - right
    : typeof left === 'boolean' && typeof right === 'boolean'
      ? Number(left) - Number(right)
      : textComparer.compare(String(left), String(right));
  return descending ? -comparison : comparison;
}
