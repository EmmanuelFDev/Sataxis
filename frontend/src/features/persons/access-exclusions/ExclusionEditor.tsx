import { useEffect, useState } from 'react';
import { hashKey, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ChevronDown } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { Textarea } from '@/components/ui/textarea';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { notifySuccess } from '@/shared/hooks/useToastNotification';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { FormItem } from '@/shared/ui/FormLayout';
import { InlineCallout } from '@/shared/ui/InlineCallout/InlineCallout';
import { ListSelector, type ListSelectorItem } from '@/shared/ui/ItemListSelector';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import { ActionModalLayout } from '@/shared/ui/Modal';
import { Pill } from '@/shared/ui/Pill/Pill';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { confirmDiscardUnsavedChanges } from '@/shared/forms/confirmDiscardUnsavedChanges';
import { ExclusionHistoryDrawer } from './ExclusionHistory';
import { changed, describeChange, endpoint, folded, keyOf, labels, listKey, selectedTargets,
  type Context, type EditorContext, type Kind, type Preview, type Selection, type Target } from './exclusions';

export function useExclusionDraft() {
  const [selection, set] = useState<Selection>();
  const [invalid, setInvalid] = useState(false);
  const [reasonInvalid, setReasonInvalid] = useState(false);
  const reset = () => { set(undefined); setInvalid(false); setReasonInvalid(false); };
  const validate = () => {
    if (selection?.reason.trim()) {
      setReasonInvalid(false);
      return true;
    }
    setReasonInvalid(true);
    requestAnimationFrame(() => document.getElementById('exclusion-reason')?.focus());
    return false;
  };
  const updateReasonValidation = (reason: string) => {
    if (reason.trim()) setReasonInvalid(false);
  };
  const replace = async (action: () => void) => {
    if (!selection || await confirmDiscardUnsavedChanges()) { reset(); action(); }
  };
  return { selection, set, invalid, setInvalid, reasonInvalid, validate, updateReasonValidation, reset, replace };
}
type Draft = ReturnType<typeof useExclusionDraft>;
const withoutApplication = "Sin aplicación";
const byName = new Intl.Collator("es-AR", { sensitivity: "base", numeric: true });
export function InlineExclusions({ context, draft, disabled }: { context: Context; draft: Draft; disabled: boolean }) {
  const [expanded, setExpanded] = useState(false);
  const existing = useQuery({
    queryKey: ['exclusion-preview', context, undefined], enabled: !!context.personId && !draft.selection,
    retry: false, refetchOnWindowFocus: false, staleTime: 15000,
    queryFn: ({ signal }) => api.post<Preview>(endpoint + '/preview', context, { signal, query: true }),
  });
  const count = draft.selection?.targets.length ?? existing.data?.options.filter(o => o.selected).length;
  return <section className="rounded-lg border border-soft p-3">
    <button type="button" className="flex w-full items-center justify-between text-sm font-medium" aria-expanded={expanded}
      onClick={() => setExpanded(v => !v)}>Exclusiones {count ? ' · ' + count : ''}
      <ChevronDown className={'size-4 ' + (expanded ? 'rotate-180' : '')} /></button>
    {!expanded && !!count && !draft.selection && <p className="mt-1 text-xs text-secondary-color">Este contexto ya tiene exclusiones. Revisalas antes de guardar.</p>}
    {(expanded || draft.selection) && <div hidden={!expanded} className="mt-3">
      <Options context={context} draft={draft} disabled={disabled} />
    </div>}
  </section>;
}
function Options({ context, draft, disabled, edgeToEdge = false }: {
  context: Context;
  draft: Draft;
  disabled: boolean;
  edgeToEdge?: boolean;
}) {
  const [kind, setKind] = useState<Kind>(context.origin === 'Position' ? 'LaborRole' : 'TechnicalRole');
  const [search, setSearch] = useState('');
  const [source, setSource] = useState('');
  const [app, setApp] = useState('');
  const { selection } = draft;
  const targets = selection?.targets;
  const preview = useQuery<Preview>({
    queryKey: ['exclusion-preview', context, targets], retry: false, staleTime: 0, gcTime: 0, refetchOnWindowFocus: false,
    placeholderData: (previous, query) =>
      query && hashKey([query.queryKey[1]]) === hashKey([context]) ? previous : undefined,
    queryFn: ({ signal }) => api.post<Preview>(endpoint + '/preview',
      { ...context, selection: targets ? { targets, reason: '' } : undefined }, { signal, query: true }),
  });
  const data = preview.data;
  const conflict = Boolean(data && selection && selection.version !== data.version);
  const invalid = Boolean(selection && (preview.isFetching || preview.isPlaceholderData || !data || preview.isError || conflict || data.warning
    || !changed(data.options, selection.targets)));
  const { setInvalid } = draft;
  useEffect(() => { setInvalid(invalid); }, [invalid, targets, setInvalid]);
  const failure = preview.isError && <div role="alert" className="text-sm text-destructive">{preview.error.message}
    <Button type="button" variant="ghost" size="sm" onClick={() => void preview.refetch()}>Reintentar</Button></div>;
  const current = targets ?? selectedTargets(data?.options ?? []);
  const chosen = new Set(current.map(keyOf));
  const options = (data?.options ?? []).filter(o => o.kind === kind);
  const sources = [...new Set(options.flatMap(o => o.sources))].sort(byName.compare);
  const applicationName = (option: (typeof options)[number]) => option.application || withoutApplication;
  const apps = [...new Set(options.map(applicationName))].sort(byName.compare);
  const list = options.filter(o => (!source || o.sources.includes(source)) && (!app || applicationName(o) === app)
    && folded([o.name, o.code, o.application, ...o.sources].join(' ')).includes(folded(search)))
    .sort((a, b) => Number(chosen.has(keyOf(b))) - Number(chosen.has(keyOf(a)))
      || byName.compare(a.name, b.name) || byName.compare(a.code, b.code));
  if (!data) return failure || <div aria-busy="true" aria-label="Cargando exclusiones"
    className={edgeToEdge ? 'flex flex-col gap-3 px-4 py-3' : 'flex flex-col gap-3 py-2'}>
    <Skeleton className="h-9 w-full rounded-xl" />
    <Skeleton className="h-[222px] w-full rounded-2xl" />
  </div>;
  const update = (next: typeof current, reason: string) => {
    if (!changed(data.options, next) && !reason) { draft.reset(); return; }
    // Sólo un cambio de selección necesita esperar otra vista previa.
    if (next !== current) draft.setInvalid(true);
    draft.set({ targets: next, reason, version: selection?.version ?? data.version });
  };
  const selectedIds = current.filter(target => target.kind === kind).map(keyOf);
  const optionsByKey = new Map(options.map(option => [keyOf(option), option]));
  const selectorItems: ListSelectorItem[] = list.map(option => {
    const checked = chosen.has(keyOf(option));
    const preservedByOtherSource = checked && option.otherSources.length > 0;
    return {
      id: keyOf(option),
      name: option.name,
      secondaryText: [option.code, option.application, ...option.sources].filter(Boolean).join(' · ') || 'Sin aporte actual',
      disabled: !option.available && !option.selected,
      disabledReason: option.blockedBy ? `Incluido en ${option.blockedBy}` : undefined,
      statusIndicator: preservedByOtherSource
        ? <Pill variant="slate" type="muted" size="xs" title={`Se conserva por ${option.otherSources.join(', ')}`}>Se conserva</Pill>
        : undefined,
    };
  });
  const changeKind = (nextKind: Kind) => {
    setKind(nextKind);
    setSearch('');
    setSource('');
    setApp('');
  };
  const changeKindSelection = (ids: string[]) => {
    const nextForKind: Target[] = ids.flatMap(id => {
      const option = optionsByKey.get(id);
      return option ? [{ kind: option.kind, id: option.id }] : [];
    });
    update([...current.filter(target => target.kind !== kind), ...nextForKind], selection?.reason ?? '');
  };
  const filters = <>
    {(kind !== 'LaborRole' || sources.length > 1 || source) && <CustomSelect
      name="exclusion-source"
      ariaLabel="Origen del acceso"
      size="sm"
      className="w-40"
      value={source}
      disabled={disabled}
      options={[{ value: '', label: 'Todos los orígenes' }, ...sources.map(value => ({ value, label: value }))]}
      onChange={event => setSource(event.target.value)}
    />}
    {kind !== 'LaborRole' && <CustomSelect
      name="exclusion-application"
      ariaLabel="Aplicación"
      size="sm"
      className="w-40"
      value={app}
      disabled={disabled}
      options={[{ value: '', label: 'Todas las aplicaciones' }, ...apps.map(value => ({ value, label: value }))]}
      onChange={event => setApp(event.target.value)}
    />}
  </>;
  const selector = <div className={edgeToEdge ? 'flex flex-col gap-3 px-4 py-3' : 'flex flex-col gap-3 pt-3'}>
    <div className="flex flex-col gap-2 md:flex-row md:items-center">
      <SelectorSearchInput
        value={search}
        disabled={disabled}
        placeholder="Buscar por nombre, código, aplicación u origen…"
        onChange={setSearch}
        onClear={() => setSearch('')}
        className="min-w-0 flex-1"
      />
      <div className="flex shrink-0 flex-wrap items-center gap-2">{filters}</div>
    </div>
    <ListSelector
      items={selectorItems}
      selectedIds={selectedIds}
      selectedItems={selectorItems.filter(item => selectedIds.includes(item.id))}
      onSelectionChange={changeKindSelection}
      hideActions
      hideSearch
      readOnly={disabled}
      panelLabel="Accesos disponibles"
      panelCount={list.length}
      height={190}
      minHeight={190}
      maxHeight={190}
      className="gap-0"
    />
  </div>;
  const availableKinds = (Object.keys(labels) as Kind[]).filter(candidate => context.origin === 'Position' || candidate !== 'LaborRole');
  const hasNotice = Boolean(failure || (data.scheduled && !data.inactive) || data.inactive || (data.withoutTechnicalAccess && !data.inactive));
  return <div className={edgeToEdge
    ? '-mx-4 flex w-[calc(100%+2rem)] flex-col gap-0 text-xs'
    : 'flex flex-col gap-3 text-xs'}>
    {hasNotice && <div className={edgeToEdge ? 'flex flex-col gap-2 px-4 pb-3' : 'flex flex-col gap-2'}>
      {failure}
      {data.scheduled && !data.inactive && <InlineCallout tone="info" size="sm">Inicio efectivo · {new Date(data.effectiveAt).toLocaleString('es-AR')}</InlineCallout>}
      {data.inactive && <InlineCallout tone="warning" size="sm">Sin aporte efectivo para esta combinación. Revisá la vigencia de la asignación y su estructura.</InlineCallout>}
      {data.withoutTechnicalAccess && !data.inactive && <InlineCallout tone="neutral" size="sm">La asignación Agile se mantiene sin accesos técnicos por este origen.</InlineCallout>}
    </div>}
    <SplitLayoutContext.Provider value={null}>
      <Tabs<Kind>
        value={kind}
        onValueChange={changeKind}
        ariaLabel="Tipo de acceso"
        resetOnOpen={false}
        className="flex-none"
        headerClassName={edgeToEdge ? 'mb-0 px-4' : 'mb-0 px-0'}
        contentClassName="flex-none h-auto overflow-visible"
      >
        {availableKinds.map(candidate => <Tab
          key={candidate}
          name={candidate}
          label={labels[candidate]}
          count={current.filter(target => target.kind === candidate).length}
        >{candidate === kind ? selector : null}</Tab>)}
      </Tabs>
    </SplitLayoutContext.Provider>
    {selection && <div className={edgeToEdge ? 'flex flex-col gap-3 px-4 pb-3' : 'flex flex-col gap-3'}><div className="flex items-center justify-between gap-3 border-t border-soft pt-2 text-xs" aria-live="polite">
      <span className="font-semibold text-primary-color">Impacto estimado</span>
      <span className="text-secondary-color">{describeChange(data)}</span>
    </div>
      {!!data.changes?.length && <details className="rounded-md border border-soft p-2">
        <summary className="cursor-pointer font-medium">Ver impacto por Cuenta y acceso</summary>
        <ul className="mt-2 max-h-40 space-y-2 overflow-y-auto">{data.changes.map((item, i) =>
          <li key={i}><span className="font-medium">{item.action} · {item.name} · {item.code}</span>
            <span className="block text-secondary-color">{[item.application, item.connector,
              item.accounts.join(', ') || 'Sin Cuenta receptora'].filter(Boolean).join(' / ')}</span>
            {!!item.otherSources.length && <span>Otros orígenes · {item.otherSources.join(', ')}</span>}
          </li>)}</ul></details>}
      <FormItem label="Motivo de las exclusiones" required htmlFor="exclusion-reason"
        error={draft.reasonInvalid ? 'Ingresá el motivo para guardar las exclusiones.' : undefined}>
        <Textarea id="exclusion-reason" value={selection.reason} rows={2} required maxLength={2000} disabled={disabled}
          aria-label="Motivo de las exclusiones"
          error={draft.reasonInvalid}
          placeholder="Ej. Separación de funciones en esta asignación"
          onChange={event => {
            draft.updateReasonValidation(event.target.value);
            update(current, event.target.value);
          }} />
      </FormItem>
      {!changed(data.options, selection.targets) && <p>La selección coincide con la original. Borrá el motivo para descartar la edición.</p>}
      {conflict && <InlineCallout tone="warning" size="sm" action={<Button type="button" variant="ghost" size="sm" onClick={() => draft.set({ ...selection, version: data.version })}>Aceptar revisión</Button>}>
        Cambió la asignación. Revisá el impacto actualizado.
      </InlineCallout>}
      {data.warning && <InlineCallout tone="danger" size="sm">{data.warning}</InlineCallout>}</div>}
  </div>;
}

export function ExclusionEditor({ editor, canManage, onClose }: {
  editor: EditorContext;
  canManage: boolean;
  onClose: () => void;
}) {
  if (editor.history) return <ExclusionHistoryDrawer editor={editor} onClose={onClose} />;
  return <AssignmentExclusions editor={editor} canManage={canManage} onClose={onClose} />;
}

function AssignmentExclusions({ editor, canManage, onClose }: {
  editor: EditorContext;
  canManage: boolean;
  onClose: () => void;
}) {
  const draft = useExclusionDraft();
  const client = useQueryClient();
  const { context, title, readOnly } = editor;
  const person = context.personId!;
  const save = useMutation({
    mutationFn: (selection: Selection) => api.post<{ executionQueueItemId?: string }>(endpoint, { ...context, selection }),
    onSuccess: result => {
      notifySuccess(result.executionQueueItemId
        ? 'Exclusiones guardadas. Podés seguir la reconciliación en Tareas.'
        : 'Exclusiones guardadas. No hay cambios físicos que ejecutar.');
      guard.markSaved();
      for (const queryKey of [listKey(person), DOMAIN_QUERIES.persons.keys.accessSummary(person),
        DOMAIN_QUERIES.persons.keys.currentAccountAccess(person), ['exclusion-preview']]) {
        void client.invalidateQueries({ queryKey });
      }
      onClose();
    },
  });
  const guard = useUnsavedChangesGuard(Boolean(draft.selection), save.isPending,
    { blockStateChanges: true, registerBeforeClose: false, preventExitWhileSaving: true });
  const close = () => { void guard.discardThen(onClose); };
  return <ActionModalLayout open title="Exclusiones" subtitle={title} onClose={close} modalWidth={760}
    modalHeight="small" hasTabs bodyClassName="overflow-y-auto" isSubmitting={save.isPending} footer={<>
      <Button type="button" variant="ghost" size="sm" disabled={save.isPending} onClick={close}>{readOnly || !canManage ? 'Cerrar' : 'Cancelar'}</Button>
      {canManage && !readOnly && <Button type="button" size="sm" disabled={save.isPending || draft.invalid || !draft.selection}
        onClick={() => draft.selection && draft.validate() && save.mutate(draft.selection)}>Guardar</Button>}</>}>
    {canManage ? <Options context={context} draft={draft} disabled={!!readOnly || save.isPending} edgeToEdge />
      : <p role="status">Ya no tenés permiso para administrar exclusiones de acceso.</p>}
    {save.isError && <p role="alert" className="text-sm text-destructive">{save.error.message}</p>}
  </ActionModalLayout>;
}
