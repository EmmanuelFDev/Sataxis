import { useEffect, useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { useDebouncedValue } from '../../hooks/useDebouncedValue';
import { api, type PagedResult } from '../../services/api';
import { t } from '../../utils/display';
import type { EntityId } from '@/shared/entityId';
import {
  mapEnterpriseLookupPage,
  type EnterpriseLookupItem,
  type EnterpriseLookupItemWire,
} from './enterpriseLookupModel';

export type { EnterpriseLookupItem } from './enterpriseLookupModel';

export type ScopeDimensionValue = {
  type: string;
  ids: EntityId[];
  includeDescendants?: boolean;
};

type PickerProps = {
  kind: string;
  label: string;
  selected: EnterpriseLookupItem[];
  onChange: (items: EnterpriseLookupItem[]) => void;
  multiple?: boolean;
  placeholder?: string;
  minimumSearchLength?: number;
  disabled?: boolean;
  lookupFilters?: Record<string, string | number | null | undefined>;
  previousDimensions?: ScopeDimensionValue[];
  certificationMode?: boolean;
};

const PAGE_SIZE = 30;

function lookupItemKey(item: EnterpriseLookupItem) {
  return item.id;
}

export function EnterpriseLookupPicker({
  kind,
  label,
  selected,
  onChange,
  multiple = true,
  placeholder = 'Buscar por nombre, código o dato relacionado',
  minimumSearchLength = 0,
  disabled = false,
  lookupFilters = {},
  previousDimensions = [],
  certificationMode = false
}: PickerProps) {
  const [search, setSearch] = useState('');
  const debounced = useDebouncedValue(search, 300);
  const [page, setPage] = useState(1);
  const previousKey = useMemo(() => JSON.stringify(previousDimensions), [previousDimensions]);
  const lookupFilterKey = useMemo(
    () => JSON.stringify(Object.entries(lookupFilters).filter(([, value]) => value !== null && value !== undefined && value !== '').sort(([left], [right]) => left.localeCompare(right))),
    [lookupFilters]
  );

  useEffect(() => setPage(1), [kind, debounced, lookupFilterKey, previousKey]);

  const query = useQuery({
    ...DOMAIN_QUERIES.enterpriseLookups.select,
    queryKey: certificationMode
      ? [...DOMAIN_QUERIES.certificationCampaigns.keys.scopeOptions(kind, debounced, page, previousKey), PAGE_SIZE]
      : [...DOMAIN_QUERIES.enterpriseLookups.keys.select, kind, debounced, page, PAGE_SIZE, lookupFilterKey],
    enabled: !disabled && debounced.trim().length >= minimumSearchLength,
    meta: queryErrorNotification('No se pudieron actualizar las opciones de selección.'),
    queryFn: async ({ signal }): Promise<PagedResult<EnterpriseLookupItem>> => {
      const lookupParams = new URLSearchParams({ search: debounced, page: String(page), pageSize: String(PAGE_SIZE) });
      for (const [key, value] of JSON.parse(lookupFilterKey) as [string, string | number][]) lookupParams.set(key, String(value));
      const operation: Promise<PagedResult<EnterpriseLookupItemWire>> = certificationMode
        ? api.raw<PagedResult<EnterpriseLookupItemWire>>('/api/certificationworkbench/scopeoptions', {
          method: 'POST',
          query: true,
          signal,
          body: JSON.stringify({
            type: kind,
            search: debounced,
            page,
            pageSize: PAGE_SIZE,
            previousDimensions: JSON.parse(previousKey) as ScopeDimensionValue[]
          })
        })
        : api.raw<PagedResult<EnterpriseLookupItemWire>>(`/api/enterpriselookups/${encodeURIComponent(kind)}?${lookupParams.toString()}`, {
          signal
        });
      return mapEnterpriseLookupPage(await operation);
    },
  });
  const result = query.data ?? { items: [], total: 0, page: 1, pageSize: PAGE_SIZE };
  const loading = query.isLoading;
  const error = query.isError && !query.data
    ? query.error instanceof Error ? query.error.message : String(query.error)
    : '';

  const selectedIds = useMemo(() => new Set(selected.map(lookupItemKey)), [selected]);
  const lastPage = Math.max(1, Math.ceil(result.total / PAGE_SIZE));

  function toggle(item: EnterpriseLookupItem) {
    const itemKey = lookupItemKey(item);
    if (selectedIds.has(itemKey)) {
      onChange(selected.filter(value => lookupItemKey(value) !== itemKey));
      return;
    }
    onChange(multiple ? [...selected, item] : [item]);
  }

  return (
    <section className="enterpriseLookup" aria-label={label}>
      <div className="enterpriseLookupHeader">
        <div>
          <strong>{label}</strong>
          <small>{multiple ? 'Selección múltiple conservada entre páginas' : 'Selección única'}</small>
        </div>
        <span className="enterpriseCount">{selected.length} seleccionado{selected.length === 1 ? '' : 's'}</span>
      </div>

      <label className="enterpriseSearchLabel">
        <span>Buscar</span>
        <input
          value={search}
          onChange={event => setSearch(event.target.value)}
          placeholder={minimumSearchLength > 0 ? `${placeholder} · mínimo ${minimumSearchLength} caracteres` : placeholder}
          disabled={disabled}
          autoComplete="off"
        />
      </label>

      {selected.length > 0 && (
        <div className="enterpriseSelectedItems">
          {selected.map(item => (
            <button key={lookupItemKey(item)} type="button" onClick={() => toggle(item)} disabled={disabled} title="Quitar de la selección">
              <span>{item.name}</span>
              <small>{item.code}</small>
              <b aria-hidden="true">×</b>
            </button>
          ))}
        </div>
      )}

      <div className="enterpriseLookupResults" aria-busy={loading}>
        {loading && <div className="enterpriseInlineState">Buscando en SATAxis…</div>}
        {!loading && error && <div className="enterpriseInlineError">{error}</div>}
        {!loading && !error && debounced.trim().length < minimumSearchLength && (
          <div className="enterpriseInlineState">Ingresá al menos {minimumSearchLength} caracteres para consultar el backend.</div>
        )}
        {!loading && !error && debounced.trim().length >= minimumSearchLength && result.items.length === 0 && (
          <div className="enterpriseInlineState">No se encontraron elementos compatibles con la dimension previa.</div>
        )}
        {!loading && !error && result.items.map(item => (
          <button
            key={lookupItemKey(item)}
            type="button"
            className={selectedIds.has(lookupItemKey(item)) ? 'selected' : ''}
            onClick={() => toggle(item)}
            disabled={disabled}
          >
            <span className="enterpriseLookupCheck" aria-hidden="true">{selectedIds.has(lookupItemKey(item)) ? '✓' : '+'}</span>
            <span className="enterpriseLookupText">
              <strong>{item.name}</strong>
              <small>{[item.code, item.secondary, item.description].filter(Boolean).join(' · ')}</small>
            </span>
            <span className="enterpriseStatus">{t(item.status || 'Active')}</span>
          </button>
        ))}
      </div>

      <div className="enterprisePagination">
        <button type="button" className="ghostButton" onClick={() => setPage(value => Math.max(1, value - 1))} disabled={disabled || loading || page <= 1}>Anterior</button>
        <span>Página {page} de {lastPage} · {result.total} resultados</span>
        <button type="button" className="ghostButton" onClick={() => setPage(value => Math.min(lastPage, value + 1))} disabled={disabled || loading || page >= lastPage}>Siguiente</button>
      </div>
    </section>
  );
}
