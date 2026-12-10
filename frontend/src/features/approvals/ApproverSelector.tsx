import isEqual from 'lodash.isequal';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useApprovalResponsibilityOptions } from './useApprovalResponsibilityOptions';
import { useId, useState } from 'react';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import { Users } from 'lucide-react';
import { api } from '@/services/api';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { RadioGroup, RadioGroupItem } from '@/components/ui/radio-group';
import { ListSelector, type ListSelectorItem } from '@/shared/ui/ItemListSelector/ListSelector';
import { PopoverModal } from '@/shared/ui/ItemListSelector/PopoverModal';
import { SelectorTriggerCard } from '@/shared/ui/ItemListSelector/SelectorTriggerCard';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { Pill } from '@/shared/ui/Pill/Pill';
import { CompactItemSummary } from '@/shared/ui/OverflowItemListTooltip';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import {
  approvalAssigneeKey,
  approvalAssignees,
  approvalAssigneeType,
  approvalLevelKey,
  approvalModeLabel,
  type ApprovalAssigneeDefinition,
  type ApprovalDecisionMode,
  approvalStructureTypes,
  type ApprovalFlowContext,
  type ApprovalStructureType,
  approvalSubjectKey,
  normalizeApprovalSubjectKey,
  type ApprovalLevelDefinition,
  type ApproverSearchPage,
} from './approvalTypes';

type Filter = 'All' | 'User' | 'Group' | 'Responsible';
const emptyStructure = { Tribe: '', Squad: '', Chapter: '', Guild: '' };

export function ApproverSelector({ value, context, title = 'Aprobador', disabled, structureLocked, invalid, headerActions, leadingControl, excludedIds = [], onChange }: {
  value: ApprovalLevelDefinition;
  context?: ApprovalFlowContext;
  title?: string;
  disabled?: boolean;
  structureLocked?: boolean;
  invalid?: boolean;
  headerActions?: React.ReactNode;
  leadingControl?: React.ReactNode;
  excludedIds?: string[];
  onChange: (value: ApprovalLevelDefinition) => void;
}) {
  const [open, setOpen] = useState(false);
  const [search, setSearch] = useState('');
  const [type, setType] = useState<Filter>('All');
  const decisionModeId = useId();
  const saved = approvalAssignees(value);
  const savedMode = value.decisionMode ?? (saved.length > 0 ? 'All' : 'Any');
  const [draft, setDraft] = useState<ApprovalAssigneeDefinition[]>(saved);
  const [decisionMode, setDecisionMode] = useState<ApprovalDecisionMode>(savedMode);
  const dirty = open && (!isEqual(draft, saved) || decisionMode !== savedMode);
  const draftGuard = useUnsavedChangesGuard(dirty, false,
    { registerBeforeClose: false, blockSearchChanges: true, blockStateChanges: true });
  const draftIds = draft.map(approvalAssigneeKey).filter((id): id is string => id !== null);
  const catalogue = useApprovalResponsibilityOptions(context, open);
  const purpose = context?.entityType === 'Access' ? 'access-policy' : 'model-policy';
  const query = useSelectorAppendQuery({
    queryKeyPrefix: [...DOMAIN_QUERIES.approvers.keys.list, purpose, type],
    fetchPage: (page, pageSize, querySearch, signal) => api.raw<ApproverSearchPage>(`/api/mynotifications/approvers?${new URLSearchParams({ search: querySearch, page: String(page), pageSize: String(pageSize), type, purpose })}`, { signal: signal }),
    mapToSelectorItem: item => item,
    getItemId: item => approvalSubjectKey(item.type, item.id),
    pageSize: 20,
    search,
    staleTime: DOMAIN_QUERIES.approvers.list.staleTime,
    gcTime: DOMAIN_QUERIES.approvers.list.gcTime,
    enabled: open && !disabled && type !== 'Responsible',
  });
  const excludedIdSet = new Set(excludedIds.map(normalizeApprovalSubjectKey));
  const approvers = query.data
    .filter(item => !excludedIdSet.has(approvalSubjectKey(item.type, item.id)));
  const items = (type === 'Responsible' ? [] : approvers).map(item => ({
    id: approvalSubjectKey(item.type, item.id), name: item.name, secondaryText: item.description,
    category: item.type === 'User' ? 'Usuarios' : 'Grupos',
    statusIndicator: <Pill variant="slate" size="xs" showIcon={false}>{item.type === 'User' ? 'Usuario' : 'Grupo'}</Pill>,
  }));
  const responsibilityItems = type === 'All' || type === 'Responsible'
    ? (catalogue.data ?? []).filter(item => normalizeSearchText(item.label).includes(normalizeSearchText(search))).map(item => ({
        id: `Responsible:${item.id}`, name: item.label,
        secondaryText: item.incompatibleReason ?? (item.multiple ? 'Puede incluir varios responsables' : 'Se determina al solicitar'),
        category: item.incompatibleReason ? 'Responsables no disponibles' : 'Responsables',
        disabled: Boolean(item.incompatibleReason) && !draftIds.includes(`Responsible:${item.id}`),
        disabledReason: item.incompatibleReason ?? undefined,
        statusIndicator: <Pill variant="slate" size="xs" showIcon={false}>Responsable</Pill>,
      }))
    : [];
  const resultItems: ListSelectorItem[] = [...items, ...responsibilityItems];
  const resultsById = new Set(resultItems.map(item => item.id));
  const savedById = new Map(saved.map(approver => [approvalAssigneeKey(approver), approver]));
  // Los aprobadores ya elegidos se pueden quitar aunque no estén en la primera página del catálogo.
  const retainedItems: ListSelectorItem[] = search.trim() ? [] : [...saved, ...draft].flatMap(approver => {
    const id = approvalAssigneeKey(approver);
    const filter = approver.userId ? 'User' : approver.groupId ? 'Group' : 'Responsible';
    if (!id || resultsById.has(id) || (type !== 'All' && type !== filter)) return [];
    resultsById.add(id);
    return [{
      id, name: approver.label,
      category: filter === 'User' ? 'Usuarios' : filter === 'Group' ? 'Grupos' : 'Responsables',
      statusIndicator: <Pill variant="slate" size="xs" showIcon={false}>{approvalAssigneeType(approver)}</Pill>,
      disabled: !draftIds.includes(id) && excludedIdSet.has(id),
    }];
  });
  const currentDraft: ApprovalLevelDefinition = { userId: null, groupId: null, label: '', approvers: draft };
  const incompatibleSelection = draft.some(approver => {
    const id = approver.sourceId ?? (approver.sourcesByStructureType ? 'Structure.ByType' : null);
    const option = catalogue.data?.find(item => item.id === id);
    return Boolean(id && catalogue.data && (!option || option.incompatibleReason));
  });
  const changesRequiredCount = Boolean(structureLocked && savedMode === 'All' && draft.length !== saved.length);
  const confirmDisabled = !approvalLevelKey(currentDraft) || incompatibleSelection || changesRequiredCount;
  const handleOpenChange = (nextOpen: boolean) => {
    if (!nextOpen && dirty) {
      void draftGuard.discardThen(() => setOpen(false));
      return;
    }
    if (nextOpen) {
      setSearch('');
      setType('All');
      setDraft(saved);
      setDecisionMode(savedMode);
    }
    setOpen(nextOpen);
  };
  const applySelection = () => {
    if (confirmDisabled) return;
    if (draft.length === 1) {
      const { userId, groupId, label, sourceId, sourcesByStructureType } = draft[0];
      onChange({ userId, groupId, label, ...(value.levelId !== undefined ? { levelId: value.levelId } : {}), ...(sourceId ? { sourceId } : {}),
        ...(sourcesByStructureType ? { sourcesByStructureType } : {}),
        ...(decisionMode === 'Any' ? { decisionMode } : {}) });
    } else {
      onChange({ ...currentDraft, ...(value.levelId !== undefined ? { levelId: value.levelId } : {}),
        label: draft.map(approver => approver.label).join(', '), decisionMode });
    }
    draftGuard.markSaved();
    setOpen(false);
  };
  const contextLabels = context?.operationLabels?.length ? context.operationLabels : undefined;
  const contextSummary = contextLabels
    ? <CompactItemSummary items={contextLabels} tooltipTitle="Operaciones del circuito" />
    : context?.flowName;
  return <PopoverModal
    isOpen={open} onOpenChange={handleOpenChange} disabled={disabled}
    onConfirm={applySelection}
    closeOnConfirm={false}
    confirmDisabled={confirmDisabled}
    compact
    trapFocus
    maxWidthClass="max-w-[640px]"
    bodyClassName="pb-2"
    showFooterDivider={false}
    trigger={<SelectorTriggerCard
      title={saved.length > 1 ? 'Aprobadores' : saved[0]?.label || 'Seleccionar aprobador'}
      subtitle={saved.length > 1 || value.decisionMode === 'Any'
        ? `${title} · ${approvalModeLabel(value.decisionMode)}`
        : saved.length ? `${title} · ${approvalAssigneeType(saved[0])}${saved[0].sourceId || saved[0].sourcesByStructureType ? ' · Todas las aprobaciones' : ''}` : title}
      icon={<Users className="size-4" />}
      leadingControl={leadingControl}
      selectedItems={saved.flatMap(approver => {
        const id = approvalAssigneeKey(approver);
        return id ? [{ id, name: approver.label }] : [];
      })}
      maxVisible={1}
      hidePreview={saved.length < 2}
      previewPlacement="inline"
      actionLabel={saved.length ? 'Cambiar' : 'Seleccionar'}
      disabled={disabled}
      invalid={invalid}
      borderStyle="solid"
      className={`!rounded-xl !px-2.5 !py-3 !gap-2 shadow-sm ${invalid ? '' : '!bg-white hover:!bg-white'}`}
      headerActions={headerActions}
    />}
    title="Aprobadores del nivel" subtitle={contextSummary}
    cancelLabel="Cerrar"
    confirmLabel="Aceptar"
  >
    <fieldset disabled={draft.length === 0 || structureLocked} className="mb-3 shrink-0 text-sm disabled:text-secondary-color">
      <legend className="mb-2 font-semibold text-primary-color">¿Cuántas aprobaciones se requieren?</legend>
      <RadioGroup
        value={decisionMode}
        disabled={draft.length === 0 || structureLocked}
        className="grid grid-cols-1 gap-2 sm:grid-cols-2"
        onValueChange={nextMode => {
          if (nextMode === 'All' || nextMode === 'Any') setDecisionMode(nextMode);
        }}
      >
        <label htmlFor={`${decisionModeId}-all`} className={`flex min-w-0 cursor-pointer items-start gap-3 rounded-xl border px-3 py-2.5 transition-colors ${
          decisionMode === 'All' ? 'border-soft background-muted' : 'border-soft'
        }`}>
          <RadioGroupItem id={`${decisionModeId}-all`} value="All" className="mt-0.5" />
          <span className="flex min-w-0 flex-col gap-0.5">
            <span className="font-medium leading-snug text-primary-color">Todas las aprobaciones</span>
          </span>
        </label>
        <label htmlFor={`${decisionModeId}-any`} className={`flex min-w-0 cursor-pointer items-start gap-3 rounded-xl border px-3 py-2.5 transition-colors ${
          decisionMode === 'Any' ? 'border-soft background-muted' : 'border-soft'
        }`}>
          <RadioGroupItem id={`${decisionModeId}-any`} value="Any" className="mt-0.5" />
          <span className="flex min-w-0 flex-col gap-0.5">
            <span className="font-medium leading-snug text-primary-color">Una aprobación</span>
          </span>
        </label>
      </RadioGroup>
    </fieldset>
    <ListSelector items={[...retainedItems, ...resultItems]} selectedIds={draftIds}
    hideActions search={search} onSearchChange={setSearch} remoteSearch
    emptyCreateAction={type === 'User' ? 'sysUser' : type === 'Group' ? 'sysGroup' : undefined}
    renderItemTooltip={({ name, secondaryText }) => (
      <div className="max-w-[min(400px,80vw)] break-words p-2.5">
        <div className="font-medium">{name}</div>
        {secondaryText && <div className="text-secondary-color">{secondaryText}</div>}
      </div>
    )}
    searchPlaceholder={type === 'Responsible' ? 'Buscar responsable…' : context ? 'Buscar aprobador…' : 'Buscar usuario o grupo...'}
    searchEndSlot={<CustomSelect name="approver-type" size="full" className="!rounded-xl" value={type} options={context ? [{ value: 'All', label: 'Todos' }, { value: 'User', label: 'Usuarios' }, { value: 'Group', label: 'Grupos' }, { value: 'Responsible', label: 'Responsables' }] : [{ value: 'All', label: 'Usuarios y grupos' }, { value: 'User', label: 'Sólo usuarios' }, { value: 'Group', label: 'Sólo grupos' }]}
      onChange={event => setType(event.target.value as Filter)} />}
    height={270}
    maxHeight={270}
    minHeight={270}
    isLoading={type === 'Responsible' ? catalogue.isLoading : query.isLoading} error={catalogue.isError && type === 'Responsible' ? 'No se pudieron cargar las responsabilidades.' : query.isError && type !== 'Responsible' ? 'No se pudieron cargar los aprobadores.' : undefined}
    hasNextPage={type !== 'Responsible' && query.hasNextPage}
    isFetchingNextPage={query.isFetchingNextPage}
    fetchNextPage={() => query.fetchNextPage()}
    onSelectionChange={ids => setDraft(current => {
      const previous = new Map(current.map(item => [approvalAssigneeKey(item), item]));
      return ids.flatMap(id => {
        const selected = previous.get(id);
        if (selected) return [selected];
        const responsibility = catalogue.data?.find(option => `Responsible:${option.id}` === id);
        if (responsibility && !responsibility.incompatibleReason) {
          return [{ userId: null, groupId: null, label: responsibility.label, ...(responsibility.id === 'Structure.ByType'
            ? { sourcesByStructureType: emptyStructure } : { sourceId: responsibility.id }) }];
        }
        const item = approvers.find(candidate => approvalSubjectKey(candidate.type, candidate.id) === id);
        if (item) return [{ userId: item.type === 'User' ? item.id : null, groupId: item.type === 'Group' ? item.id : null, label: item.name }];
        const savedApprover = savedById.get(id);
        return savedApprover ? [savedApprover] : [];
      });
    })}
  />
  {context && draft.some(approver => approver.sourcesByStructureType) && <div className="mt-3 grid grid-cols-1 gap-2">
    <p className="text-sm font-medium">Responsables por tipo de estructura</p>
    {approvalStructureTypes.map(structure => <StructureResponsibility key={structure} context={context} structure={structure}
      value={draft.find(approver => approver.sourcesByStructureType)?.sourcesByStructureType?.[structure] ?? ''}
      onChange={source => setDraft(current => current.map(approver => !approver.sourcesByStructureType ? approver : {
        ...approver, sourcesByStructureType: { ...approver.sourcesByStructureType, [structure]: source },
      }))} />)}
  </div>}
  </PopoverModal>;
}


function StructureResponsibility({ context, structure, value, onChange }: {
  context: ApprovalFlowContext; structure: ApprovalStructureType; value: string; onChange: (source: string) => void;
}) {
  const options = useApprovalResponsibilityOptions(context, true, structure);
  return <label className="grid grid-cols-[90px_1fr] items-center gap-2 text-sm">
    {structure}
    <CustomSelect name={`responsibility-${structure}`} size="full" value={value}
      options={[{ value: '', label: 'Seleccionar' }, ...(options.data ?? []).filter(item => !item.incompatibleReason)
        .map(item => ({ value: item.id, label: item.label }))]} onChange={event => onChange(event.target.value)} />
  </label>;
}
