import { DropdownMenuItem } from '@/components/ui/dropdown-menu';
import { TableListPopover } from '@/shared/ui/TableListPopover';

const MAX_VISIBLE_LINES = 3;

export function parseAuditChangeLines(rawValue: string | undefined, emptyValue = '—'): string[] {
  if (rawValue == null) return [];
  const trimmed = String(rawValue).trim();
  if (!trimmed || trimmed === emptyValue || trimmed === '—') return [];
  return trimmed.split(/\r?\n/).map(line => line.trim()).filter(line => line.length > 0 && line !== '—');
}

export function formatNaturalAuditFieldsSummary(fields: readonly string[]): string {
  if (fields.length === 0) return '—';
  if (fields.length === 1) return fields[0];
  if (fields.length === 2) return `${fields[0]} y ${fields[1]}`;
  if (fields.length === 3) return `${fields[0]}, ${fields[1]} y ${fields[2]}`;
  return `${fields[0]}, ${fields[1]}, ${fields[2]} y ${fields.length - 3} más`;
}

function splitFieldValue(line: string): { field: string; value: string } | null {
  const separator = line.indexOf(': ');
  if (separator <= 0) return null;
  return { field: line.slice(0, separator), value: line.slice(separator + 2) };
}

export interface AuditChangeMultilineCellProps {
  value?: string;
  mode: 'fields' | 'values';
  columnLabel?: string;
  emptyValue?: string;
  beforeValue?: string;
  afterValue?: string;
}

function comparisonRows(beforeValue: string | undefined, afterValue: string | undefined, emptyValue: string) {
  const before = parseAuditChangeLines(beforeValue, emptyValue)
    .map(splitFieldValue)
    .filter((entry): entry is { field: string; value: string } => entry !== null);
  const after = parseAuditChangeLines(afterValue, emptyValue)
    .map(splitFieldValue)
    .filter((entry): entry is { field: string; value: string } => entry !== null);
  const beforeByField = new Map(before.map(entry => [entry.field, entry.value]));
  const afterByField = new Map(after.map(entry => [entry.field, entry.value]));
  const fields = [...before.map(entry => entry.field), ...after.map(entry => entry.field)]
    .filter((field, index, values) => values.indexOf(field) === index);
  return fields.map(field => ({
    field,
    before: beforeByField.get(field) ?? emptyValue,
    after: afterByField.get(field) ?? emptyValue,
  }));
}

export function AuditChangeMultilineCell({
  value,
  mode,
  columnLabel,
  emptyValue = '—',
  beforeValue,
  afterValue,
}: AuditChangeMultilineCellProps) {
  const lines = parseAuditChangeLines(value, emptyValue);
  if (lines.length === 0) return <span className="text-sm font-normal text-secondary-color">{emptyValue}</span>;

  const visibleLines = lines.slice(0, MAX_VISIBLE_LINES);
  const remaining = Math.max(0, lines.length - MAX_VISIBLE_LINES);
  const overflowLabel = remaining > 0
    ? mode === 'fields'
      ? `+${remaining} ${remaining === 1 ? 'campo' : 'campos'}`
      : `+${remaining} ${remaining === 1 ? 'cambio' : 'cambios'}`
    : null;
  const naturalSummary = mode === 'fields' ? formatNaturalAuditFieldsSummary(lines) : undefined;
  const heading = columnLabel ?? (mode === 'fields' ? 'Campos modificados' : 'Valores');
  const accessibleText = mode === 'fields'
    ? `${naturalSummary}: ${lines.join(', ')}`
    : `${heading}: ${lines.join('; ')}`;
  const comparison = mode === 'values'
    ? comparisonRows(beforeValue, afterValue, emptyValue)
    : [];

  const trigger = (
    <button
      type="button"
      aria-label={accessibleText}
      data-audit-change-mode={mode}
      data-audit-change-count={lines.length}
      data-natural-summary={naturalSummary}
      onPointerDown={event => event.stopPropagation()}
      onClick={event => event.stopPropagation()}
      className="flex w-full min-w-0 cursor-default flex-col items-start justify-center gap-0.5 !m-0 !rounded-md !border-0 !bg-transparent !px-0 !py-0.5 text-left !font-normal outline-none focus-visible:ring-1 focus-visible:ring-primary/40"
    >
      {visibleLines.map((line, index) => {
        const parsed = mode === 'values' ? splitFieldValue(line) : null;
        return (
          <span key={`${index}-${line}`} className="block w-full truncate text-sm font-normal leading-5 text-primary-color">
            {parsed ? (
              <>
                <strong className="font-semibold text-primary-color">{parsed.field}:</strong>{' '}
                <span className="font-normal text-secondary-color">{parsed.value}</span>
              </>
            ) : (
              <strong className="font-semibold text-primary-color">{line}</strong>
            )}
          </span>
        );
      })}
      {overflowLabel && <span className="block w-full truncate text-xs font-medium leading-4 text-secondary-color">{overflowLabel}</span>}
    </button>
  );

  return (
    <TableListPopover
      trigger={trigger}
      triggerMode="hover"
      title={comparison.length > 0 ? 'Comparación del cambio' : heading}
      ariaLabel={comparison.length > 0 ? 'Comparación entre Antes y Después' : heading}
      contentClassName={comparison.length > 0
        ? 'w-[min(42rem,calc(100vw-2rem))] max-w-[calc(100vw-2rem)]'
        : 'min-w-[16rem] max-w-[min(28rem,calc(100vw-2rem))]'}
    >
      {comparison.length > 0 ? (
        <div className="min-w-0" role="table" aria-label="Valores antes y después">
          <div className="grid grid-cols-[minmax(8rem,0.8fr)_minmax(10rem,1fr)_minmax(10rem,1fr)] border-b border-soft px-2 py-1.5 text-xs font-semibold text-secondary-color" role="row">
            <span role="columnheader">Propiedad</span>
            <span role="columnheader">Antes</span>
            <span role="columnheader">Después</span>
          </div>
          {comparison.map(row => (
            <div
              key={row.field}
              className="grid grid-cols-[minmax(8rem,0.8fr)_minmax(10rem,1fr)_minmax(10rem,1fr)] gap-x-3 border-b border-soft px-2 py-2 text-xs last:border-b-0"
              role="row"
            >
              <strong className="break-words font-semibold text-primary-color" role="cell">{row.field}</strong>
              <span className="break-words font-normal text-secondary-color" role="cell">{row.before}</span>
              <span className="break-words font-normal text-secondary-color" role="cell">{row.after}</span>
            </div>
          ))}
        </div>
      ) : lines.map((line, index) => {
        const parsed = mode === 'values' ? splitFieldValue(line) : null;
        return (
          <DropdownMenuItem
            key={`${index}-${line}`}
            className="w-full cursor-default items-start gap-2 py-2 focus:bg-muted/60"
            onSelect={event => event.preventDefault()}
          >
            {parsed ? (
              <span className="whitespace-normal break-words text-xs leading-5">
                <strong className="font-semibold text-primary-color">{parsed.field}:</strong>{' '}
                <span className="text-secondary-color">{parsed.value}</span>
              </span>
            ) : (
              <span className="whitespace-normal break-words text-xs font-medium leading-5 text-primary-color">{line}</span>
            )}
          </DropdownMenuItem>
        );
      })}
    </TableListPopover>
  );
}
