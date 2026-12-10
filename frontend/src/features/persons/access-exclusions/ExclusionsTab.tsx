import { useState } from 'react';
import { ArrowDown, ArrowUp, Briefcase, Building2, Calendar, CheckCircle2, Eye, FileText, Layers, MoreHorizontal, SlidersHorizontal, UserRound } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import { OperationalDrawerLayout } from '@/shared/ui/Drawer/OperationalDrawerLayout';
import { TableFilterSelect } from '@/shared/ui/FilterBar/TableFilterSelect';
import { Pill, type PillVariant } from '@/shared/ui/Pill/Pill';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import { PersonAssignmentList } from '../shared/PersonAssignmentList';
import { PersonAssignmentRow } from '../shared/PersonAssignmentRow';
import { ExclusionHistory } from './ExclusionHistory';
import { ExclusionEditor } from './ExclusionEditor';
import { labels, useExclusionPages, type ExclusionRow, type Kind } from './exclusions';

const ALL_VALUE = '__all__';

const FILTER_CONFIG = [
  { label: 'Origen', icon: <Briefcase className="size-3.5" /> },
  { label: 'Tipo de acceso', icon: <Layers className="size-3.5" /> },
  { label: 'Unidad o estructura', icon: <Building2 className="size-3.5" /> },
  { label: 'Estado', icon: <CheckCircle2 className="size-3.5" /> },
] as const;

function formatFilterOption(label: string, value: string) {
  if (label === 'Tipo de acceso') return labels[value as Kind] ?? value;
  if (label === 'Origen' && value === 'Position') return 'Puesto';
  return value;
}

const origin = (r: ExclusionRow) => r.origin === 'Position' ? 'Puesto' : r.origin;
const state = (r: ExclusionRow) => r.withdraws ? 'Retiro programado' : r.state;
const stateVariant = (r: ExclusionRow): PillVariant => r.incident ? 'rose' : 'slate';

export function ExclusionsTab({ person, search, editable, enabled }: {
  person: string; search: string; editable: boolean; enabled: boolean;
}) {
  const [filters, setFilters] = useState(['', '', '', '']);
  const [detail, setDetail] = useState<ExclusionRow>();
  const [edit, setEdit] = useState<ExclusionRow>();
  const [ascending, setAscending] = useState(true);
  const query = useExclusionPages(person, enabled, search, filters, !ascending);
  const data = query.rawQuery.data;
  const fields = data ? [data.origins, data.kinds, data.contexts, data.states] : [];
  const hasFilters = Boolean(search.trim() || filters.some(Boolean));

  return (
    <section className="flex min-h-0 flex-1 flex-col gap-3">
      {query.error && (
        <div role="alert" className="flex items-center justify-between gap-2 rounded-lg border border-destructive/30 bg-destructive/5 px-3 py-2 text-xs text-destructive">
          <span>{query.error.message}</span>
          <Button type="button" variant="ghost" size="sm" onClick={() => { void (query.rawQuery.error ? query.refetch() : query.fetchNextPage()); }}>
            Reintentar
          </Button>
        </div>
      )}

      {data && (data.count > 1 || filters.some(Boolean)) && (
        <div className="flex shrink-0 flex-wrap items-center gap-2">
          {FILTER_CONFIG.map(({ label, icon }, i) => {
            const uniqueValues = [...new Set(fields[i] ?? [])].sort();
            if (uniqueValues.length <= 1 && !filters[i]) return null;
            const options = [
              { value: ALL_VALUE, label },
              ...uniqueValues.map(v => ({
                value: v,
                label: formatFilterOption(label, v),
              })),
            ];
            return (
              <TableFilterSelect
                key={label}
                ariaLabel={label}
                icon={icon}
                value={filters[i] || ALL_VALUE}
                options={options}
                onValueChange={value => setFilters(filters.map((f, j) => j === i ? (value === ALL_VALUE ? '' : value) : f))}
              />
            );
          })}
          <button
            type="button"
            onClick={() => setAscending(!ascending)}
            className="ml-auto inline-flex h-8 items-center gap-1 rounded-full border border-soft bg-white px-3 text-xs font-medium text-secondary-color transition-colors hover:bg-muted hover:text-primary-color cursor-pointer"
          >
            <span>Nombre</span>
            {ascending ? <ArrowUp className="size-3.5" aria-hidden="true" /> : <ArrowDown className="size-3.5" aria-hidden="true" />}
          </button>
        </div>
      )}

      <PersonAssignmentList
        label="Exclusiones"
        items={query.items}
        isLoading={!data && !query.error}
        loadingMessage="Consultando exclusiones…"
        estimateSize={52}
        maxHeight="auto"
        minHeight="auto"
        emptyMessage={hasFilters ? 'No hay exclusiones que coincidan con los filtros.' : 'Sin exclusiones registradas.'}
        getItemKey={item => item.id}
        renderItem={r => {
          const subtitle = [
            labels[r.kind],
            origin(r),
            r.context,
            r.startsAt ? `Desde ${new Date(r.startsAt).toLocaleDateString('es-AR')}` : null,
            r.otherSources?.length ? `Se conserva por ${r.otherSources.join(', ')}` : null,
          ]
            .filter(Boolean)
            .join(' · ');

          const rowActions: SelectionActionOption[] = [
            {
              id: `detail-${r.id}`,
              label: 'Ver detalle',
              icon: <Eye className="size-4" />,
              minSelections: 0,
              onClick: () => setDetail(r),
            },
            ...(editable ? [{
              id: `edit-${r.id}`,
              label: 'Administrar exclusiones',
              icon: <SlidersHorizontal className="size-4" />,
              minSelections: 0,
              onClick: () => setEdit(r),
            }] : []),
          ];

          return (
            <PersonAssignmentRow
              key={r.id}
              id={r.id}
              title={r.name}
              subtitle={subtitle}
              showConfiguredStatus={false}
              statusSupplement={
                <Pill variant={stateVariant(r)} size="xs">
                  {r.incident ? 'Requiere atención' : state(r)}
                </Pill>
              }
              allowActionWhenDisabled
              action={
                <ActionContextMenu
                  actions={rowActions}
                  selectedCount={1}
                  align="end"
                  side="bottom"
                  icon={<MoreHorizontal className="size-4 shrink-0" />}
                />
              }
              isSelected={detail?.id === r.id}
              onClick={() => setDetail(r)}
              className="cursor-pointer hover:bg-muted/40 transition-colors"
            />
          );
        }}
      />

      {query.hasNextPage && !query.error && (
        <div className="flex shrink-0 justify-center">
          <Button
            type="button"
            variant="ghost"
            size="sm"
            disabled={query.isFetchingNextPage}
            onClick={() => { void query.fetchNextPage(); }}
          >
            {query.isFetchingNextPage ? 'Cargando más exclusiones…' : 'Cargar más exclusiones'}
          </Button>
        </div>
      )}

      {/* El editor conserva su versión y sus marcas aunque se vacíe o falle la consulta de fondo. */}
      {detail && (
        <OperationalDrawerLayout
          open
          onClose={() => setDetail(undefined)}
          width="compact"
          title={detail.name}
          subtitle={[detail.code !== detail.name ? detail.code : null, origin(detail), detail.context].filter(Boolean).join(' · ')}
        >
          <div className="space-y-6 p-5 text-sm">
            <div className="space-y-3">
              <h4 className="text-xs font-semibold text-primary-color">Datos de la exclusión</h4>
              <dl className="grid grid-cols-[minmax(140px,auto)_1fr] gap-x-4 gap-y-2.5 text-sm">
                <dt className="flex items-center gap-2 text-secondary-color">
                  <Layers className="size-4 shrink-0" aria-hidden="true" />
                  <span>Tipo de acceso</span>
                </dt>
                <dd className="text-primary-color">{labels[detail.kind]}</dd>

                <dt className="flex items-center gap-2 text-secondary-color">
                  <CheckCircle2 className="size-4 shrink-0" aria-hidden="true" />
                  <span>Estado</span>
                </dt>
                <dd>
                  <Pill variant={stateVariant(detail)} size="xs">
                    {detail.incident ? 'Requiere atención' : state(detail)}
                  </Pill>
                </dd>

                <dt className="flex items-center gap-2 text-secondary-color">
                  <Briefcase className="size-4 shrink-0" aria-hidden="true" />
                  <span>Origen</span>
                </dt>
                <dd className="text-primary-color">{origin(detail)} · {detail.context}</dd>

                <dt className="flex items-center gap-2 text-secondary-color">
                  <UserRound className="size-4 shrink-0" aria-hidden="true" />
                  <span>Registrado por</span>
                </dt>
                <dd className="text-primary-color">{detail.author}</dd>

                <dt className="flex items-center gap-2 text-secondary-color">
                  <Calendar className="size-4 shrink-0" aria-hidden="true" />
                  <span>Fecha de registro</span>
                </dt>
                <dd className="text-primary-color">{new Date(detail.createdAt).toLocaleString('es-AR')}</dd>

                {detail.startsAt && (
                  <>
                    <dt className="flex items-center gap-2 text-secondary-color">
                      <Calendar className="size-4 shrink-0" aria-hidden="true" />
                      <span>Vigencia desde</span>
                    </dt>
                    <dd className="text-primary-color">{new Date(detail.startsAt).toLocaleString('es-AR')}</dd>
                  </>
                )}

                <dt className="flex items-start gap-2 pt-0.5 text-secondary-color">
                  <FileText className="size-4 shrink-0 mt-0.5" aria-hidden="true" />
                  <span>Motivo</span>
                </dt>
                <dd className="whitespace-pre-wrap break-words text-primary-color">{detail.reason}</dd>
              </dl>

              {!!detail.otherSources?.length && (
                <div className="rounded-lg border border-soft bg-slate-50/70 px-3 py-2 text-xs text-secondary-color">
                  Se conserva por otro origen vigente: <span className="font-medium text-primary-color">{detail.otherSources.join(', ')}</span>
                </div>
              )}

              {detail.incident && (
                <p role="alert" className="rounded-lg border border-destructive/30 bg-destructive/5 px-3 py-2 text-xs text-destructive">
                  {detail.incident}
                </p>
              )}
            </div>

            <div className="space-y-3 border-t border-soft pt-5">
              <h4 className="text-xs font-semibold text-primary-color">Decisiones e impacto</h4>
              <ExclusionHistory person={person} ruleId={detail.id} />
            </div>
          </div>
        </OperationalDrawerLayout>
      )}

      {edit && (
        <ExclusionEditor
          canManage={editable}
          editor={{
            title: edit.context,
            context: {
              personId: person,
              origin: edit.origin,
              ...(edit.assignmentId ? { assignmentId: edit.assignmentId } : { ruleId: edit.id }),
            },
          }}
          onClose={() => setEdit(undefined)}
        />
      )}
    </section>
  );
}
