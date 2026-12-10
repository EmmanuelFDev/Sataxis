import { Fragment, useMemo, useState, type ReactNode } from 'react';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { ExpandableSearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { VirtualizedList } from '@/shared/ui/VirtualizedList/VirtualizedList';
import type { ApprovalStep } from './approvalFlow';
import './ApprovalProgress.css';
import { normalizeSearchText } from '@/shared/utils/textSearch';

const PAGE_SIZE = 25;
const SCROLL_THRESHOLD = 8;

export function ApprovalProgressList({ steps, renderStep, layout }: {
  steps: readonly ApprovalStep[];
  layout: 'stacked' | 'properties';
  renderStep: (step: ApprovalStep, index: number, total: number) => ReactNode;
}) {
  const [search, setSearch] = useState('');
  const [level, setLevel] = useState('');
  const [page, setPage] = useState({ filter: '', count: PAGE_SIZE });
  const levels = useMemo(() => [...new Set(steps.map(step => step.level))].sort((a, b) => a - b), [steps]);
  const effectiveLevel = levels.some(value => String(value) === level) ? level : '';
  const query = normalizeSearchText(search);
  const filter = JSON.stringify([query, effectiveLevel]);
  const filtered = useMemo(() => {
    const tokens = query.split(/\s+/).filter(Boolean);
    return steps.map((step, index) => ({ step, key: step.obligationId
      ? `${step.cycleId ?? ''}:${step.obligationId}` : `${step.level}:${step.approver}:${index}` }))
      .filter(({ step }) => {
        if (effectiveLevel && String(step.level) !== effectiveLevel) return false;
        const sameActor = Boolean(step.approverUsername && step.decidedBy)
          && step.decidedBy!.localeCompare(step.approverUsername!, 'es', { sensitivity: 'base' }) === 0;
        const name = normalizeSearchText([step.approver, step.approverUsername,
          step.approverPersonName ?? (sameActor ? step.decidedByPersonName : null),
          step.approverAccountDisplayName ?? (sameActor ? step.decidedByAccountDisplayName : null)].filter(Boolean).join(' '));
        return tokens.every(token => name.includes(token));
      });
  }, [steps, query, effectiveLevel]);
  const count = page.filter === filter ? page.count : PAGE_SIZE;
  const visible = filtered.slice(0, count);
  const hasMore = visible.length < filtered.length;
  const loadMore = () => setPage(previous => ({ filter,
    count: Math.min(filtered.length, (previous.filter === filter ? previous.count : PAGE_SIZE) + PAGE_SIZE) }));
  const listClassName = layout === 'properties' ? 'divide-y divide-[var(--border-soft)]' : 'grid gap-2';

  return <div className="approval-progress-list min-w-0 space-y-2">
    {steps.length > 1 && <div className="flex flex-wrap items-center gap-2">
      <ExpandableSearchInput variant="full" value={search} onSearchChange={value => {
        setSearch(value); setPage({ filter: '', count: PAGE_SIZE });
      }}
        placeholder="Buscar por nombre, apellido, cuenta o Grupo" className="min-w-0 flex-1" />
      {levels.length > 1 && <CustomSelect name="approval-progress-level" size="sm" ariaLabel="Filtrar por nivel"
        value={effectiveLevel} onChange={event => { setLevel(event.target.value); setPage({ filter: '', count: PAGE_SIZE }); }}
        options={[{ value: '', label: 'Todos los niveles' }, ...levels.map(value => ({ value: String(value), label: `Nivel ${value}` }))]} />}
    </div>}
    {steps.length > 1 && <p role="status" className="m-0 text-xs text-secondary-color">
      {filtered.length} de {steps.length} designaciones
    </p>}
    <div role="list" aria-label={layout === 'properties' ? 'Avance de aprobación' : 'Designaciones de aprobación'}>
      {filtered.length > SCROLL_THRESHOLD ? <VirtualizedList items={visible} ariaLabel="Designaciones del circuito"
        getItemKey={item => item.key} maxHeight={360} minHeight="auto" estimateSize={150} gap={layout === 'stacked' ? 8 : 0}
        scrollResetKey={filter} hasNextPage={hasMore} fetchNextPage={loadMore}
        renderItem={({ step }, index) => renderStep(step, index, filtered.length)} />
        : <div className={listClassName}>{filtered.map(({ step, key }, index) =>
          <Fragment key={key}>{renderStep(step, index, filtered.length)}</Fragment>)}</div>}
    </div>
    {filtered.length === 0 && <p className="m-0 py-3 text-sm text-secondary-color">No hay designaciones que coincidan con los filtros.</p>}
  </div>;
}
