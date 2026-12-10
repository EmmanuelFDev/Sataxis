import { memo, useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import {
  closestCenter,
  DndContext,
  DragOverlay,
  KeyboardSensor,
  PointerSensor,
  useSensor,
  useSensors,
  type DragEndEvent,
} from '@dnd-kit/core';
import {
  arrayMove,
  SortableContext,
  sortableKeyboardCoordinates,
  useSortable,
  verticalListSortingStrategy,
} from '@dnd-kit/sortable';
import { CSS } from '@dnd-kit/utilities';
import { ArrowDown, ArrowUp, GripVertical, Plus, Trash2 } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { SelectorTriggerCard } from '@/shared/ui/ItemListSelector/SelectorTriggerCard';
import { SelectorPanel } from '@/shared/ui/ItemListSelector/SelectorPanel';
import { ScrollMask } from '@/shared/ui/ScrollMask';
import {
  approvalAssignees,
  approvalAssigneeType,
  approvalLevelKey,
  approvalLevelUsers,
  approvalModeLabel,
  MAX_APPROVAL_LEVELS,
  type ApprovalLevelDefinition,
  type ApprovalFlowContext,
} from './approvalTypes';
import { ApproverSelector } from './ApproverSelector';

type SortableResult = ReturnType<typeof useSortable>;

interface ApprovalLevelCardProps {
  level: ApprovalLevelDefinition;
  context?: ApprovalFlowContext;
  index: number;
  levelCount: number;
  excludedIds: string[];
  disabled?: boolean;
  structureLocked?: boolean;
  invalid: boolean;
  attributes: SortableResult['attributes'];
  listeners: SortableResult['listeners'];
  setActivatorNodeRef: SortableResult['setActivatorNodeRef'];
  onMove: (index: number, delta: number) => void;
  onChange: (levels: ApprovalLevelDefinition[]) => void;
  levels: ApprovalLevelDefinition[];
}

const ApprovalLevelCard = memo(function ApprovalLevelCard({
  level,
  context,
  index,
  levelCount,
  excludedIds,
  disabled,
  structureLocked,
  invalid,
  attributes,
  listeners,
  setActivatorNodeRef,
  onMove,
  onChange,
  levels,
}: ApprovalLevelCardProps) {
  const pointerDown = listeners?.onPointerDown;
  return <ApproverSelector
    title={`Nivel ${index + 1}`}
    value={level}
    context={context}
    excludedIds={excludedIds}
    disabled={disabled}
    structureLocked={structureLocked}
    invalid={invalid}
    leadingControl={<Button
      ref={setActivatorNodeRef}
      type="button"
      variant="ghost"
      size="icon"
      className="!size-7 shrink-0 touch-none !cursor-grab active:!cursor-grabbing !bg-transparent text-zinc-500 hover:!bg-transparent hover:!text-zinc-600 focus-visible:!bg-transparent active:!bg-transparent"
      {...attributes}
      {...listeners}
      aria-label={`Reordenar nivel ${index + 1}`}
      title="Arrastrar para reordenar"
      disabled={disabled || structureLocked}
      onPointerDown={event => {
        event.stopPropagation();
        pointerDown?.(event);
      }}
      onClick={event => event.stopPropagation()}
    ><GripVertical className="size-4" aria-hidden="true" /></Button>}
    headerActions={<>
      <Button type="button" variant="ghost" size="icon" className="!size-7" aria-label={`Subir nivel ${index + 1}`} disabled={disabled || structureLocked || index === 0} onClick={() => onMove(index, -1)}><ArrowUp className="size-4" /></Button>
      <Button type="button" variant="ghost" size="icon" className="!size-7" aria-label={`Bajar nivel ${index + 1}`} disabled={disabled || structureLocked || index === levelCount - 1} onClick={() => onMove(index, 1)}><ArrowDown className="size-4" /></Button>
      <Button type="button" variant="ghost" size="icon" className="!size-7" aria-label={`Eliminar nivel ${index + 1}`} disabled={disabled || structureLocked || levelCount === 1} onClick={() => onChange(levels.filter((_, position) => position !== index))}><Trash2 className="size-4" /></Button>
    </>}
    onChange={value => onChange(levels.map((entry, position) => position === index ? value : entry))}
  />;
}, (previous, next) => (
  previous.level === next.level
  && previous.structureLocked === next.structureLocked
  && previous.context === next.context
  && previous.index === next.index
  && previous.levelCount === next.levelCount
  && previous.levels === next.levels
  && previous.disabled === next.disabled
  && previous.invalid === next.invalid
  && previous.onMove === next.onMove
  && previous.onChange === next.onChange
  && previous.attributes['aria-pressed'] === next.attributes['aria-pressed']
  && previous.excludedIds.length === next.excludedIds.length
  && previous.excludedIds.every((id, index) => id === next.excludedIds[index])
));

function ApprovalLevelRow({
  id,
  level,
  context,
  index,
  levels,
  disabled,
  structureLocked,
  invalid,
  excludedIds,
  containerRef,
  onMove,
  onChange,
}: {
  id: string;
  level: ApprovalLevelDefinition;
  context?: ApprovalFlowContext;
  index: number;
  levels: ApprovalLevelDefinition[];
  disabled?: boolean;
  structureLocked?: boolean;
  invalid: boolean;
  excludedIds: string[];
  containerRef: (element: HTMLDivElement | null) => void;
  onMove: (index: number, delta: number) => void;
  onChange: (levels: ApprovalLevelDefinition[]) => void;
}) {
  const {
    attributes,
    listeners,
    setNodeRef,
    transform,
    transition,
    isDragging,
    setActivatorNodeRef,
  } = useSortable({ id, disabled: disabled || structureLocked });
  const verticalTransform = transform ? { ...transform, x: 0 } : null;

  return <div
    ref={element => {
      setNodeRef(element);
      containerRef(element);
    }}
    style={{
      transform: CSS.Transform.toString(verticalTransform),
      transition,
    }}
    data-approval-level-row=""
    data-dragging={isDragging || undefined}
    className={`relative isolate list-none rounded-xl bg-white ${isDragging ? 'invisible' : ''}`}
  >
    <ApprovalLevelCard
      level={level}
      context={context}
      index={index}
      levelCount={levels.length}
      levels={levels}
      excludedIds={excludedIds}
      disabled={disabled}
      structureLocked={structureLocked}
      invalid={invalid}
      attributes={attributes}
      listeners={listeners}
      setActivatorNodeRef={setActivatorNodeRef}
      onMove={onMove}
      onChange={onChange}
    />
  </div>;
}

function ApprovalLevelDragOverlay({
  level,
  index,
  levels,
  invalid,
}: {
  level: ApprovalLevelDefinition;
  index: number;
  levels: ApprovalLevelDefinition[];
  invalid: boolean;
}) {
  const approvers = approvalAssignees(level);
  return <div className="pointer-events-none rounded-xl bg-white shadow-xl" aria-hidden="true">
    <SelectorTriggerCard
      title={approvers.length > 1 ? 'Aprobadores' : approvers[0]?.label || 'Seleccionar aprobador'}
      subtitle={`Nivel ${index + 1}${approvers.length > 1 || level.decisionMode === 'Any'
        ? ` · ${approvalModeLabel(level.decisionMode)}` : approvers.length ? ` · ${approvalAssigneeType(approvers[0])}` : ''}`}
      icon={<GripVertical className="size-4" aria-hidden="true" />}
      selectedItems={[]}
      hidePreview
      actionLabel={approvalLevelKey(level) ? 'Cambiar' : 'Seleccionar'}
      borderStyle="solid"
      invalid={invalid}
      className={`!rounded-xl !px-2.5 !py-3 !gap-2 shadow-sm ${invalid ? '' : '!bg-white hover:!bg-white'}`}
      leadingControl={<Button
        type="button"
        variant="ghost"
        size="icon"
        tabIndex={-1}
        className="!size-7 shrink-0 touch-none !cursor-grabbing !bg-transparent text-zinc-500 hover:!bg-transparent"
      ><GripVertical className="size-4" aria-hidden="true" /></Button>}
      headerActions={<>
        <Button type="button" variant="ghost" size="icon" tabIndex={-1} className="!size-7" disabled={index === 0}><ArrowUp className="size-4" /></Button>
        <Button type="button" variant="ghost" size="icon" tabIndex={-1} className="!size-7" disabled={index === levels.length - 1}><ArrowDown className="size-4" /></Button>
        <Button type="button" variant="ghost" size="icon" tabIndex={-1} className="!size-7" disabled={levels.length === 1}><Trash2 className="size-4" /></Button>
      </>}
    />
  </div>;
}

export function ApprovalLevelsEditor({ levels, disabled, structureLocked, error, validationAttempt = 0, context, contextControl, headerActions, onChange }: {
  levels: ApprovalLevelDefinition[];
  disabled?: boolean;
  structureLocked?: boolean;
  error?: string;
  validationAttempt?: number;
  context?: ApprovalFlowContext;
  contextControl?: ReactNode;
  headerActions?: ReactNode;
  onChange: (levels: ApprovalLevelDefinition[]) => void;
}) {
  const reachedMaximum = levels.length >= MAX_APPROVAL_LEVELS;
  const scrollContainerRef = useRef<HTMLDivElement>(null);
  const levelContainersRef = useRef<Array<HTMLDivElement | null>>([]);
  const previousLevelCountRef = useRef(levels.length);
  const addLevelRef = useRef<HTMLButtonElement>(null);
  const levelKeysRef = useRef(new WeakMap<ApprovalLevelDefinition, string>());
  const nextLevelKeyRef = useRef(0);
  const [activeLevelId, setActiveLevelId] = useState<string | null>(null);
  const sensors = useSensors(
    useSensor(PointerSensor, { activationConstraint: { distance: 4 } }),
    useSensor(KeyboardSensor, { coordinateGetter: sortableKeyboardCoordinates }),
  );

  const excludedIdsByIndex = useMemo(() => levels.map((_, currentIndex) => levels.flatMap((entry, position) =>
    position === currentIndex ? [] : approvalLevelUsers(entry))), [levels]);
  const invalidLevels = levels.map((level, index) => !approvalLevelKey(level)
    || approvalLevelUsers(level).some(id => excludedIdsByIndex[index].includes(id)));
  const invalidLevelIndex = error ? invalidLevels.indexOf(true) : -1;

  useEffect(() => {
    if (invalidLevelIndex < 0) return;
    const invalidLevel = levelContainersRef.current[invalidLevelIndex];
    if (!invalidLevel) return;
    invalidLevel.querySelector<HTMLElement>('[data-selector-trigger-card]')?.focus();

    if (typeof invalidLevel.scrollIntoView !== 'function') return;

    if (typeof IntersectionObserver === 'undefined') {
      invalidLevel.scrollIntoView({ block: 'nearest' });
      return;
    }

    const observer = new IntersectionObserver(([entry]) => {
      if (!entry?.isIntersecting) invalidLevel.scrollIntoView({ block: 'nearest' });
      observer.disconnect();
    }, {
      root: scrollContainerRef.current,
      threshold: 0.01,
    });
    observer.observe(invalidLevel);
    return () => observer.disconnect();
  }, [error, invalidLevelIndex, validationAttempt]);

  useEffect(() => {
    if (!error || levels.length > 0) return;
    addLevelRef.current?.focus();
  }, [error, levels.length, validationAttempt]);

  useEffect(() => {
    const previousLevelCount = previousLevelCountRef.current;
    previousLevelCountRef.current = levels.length;
    if (levels.length <= previousLevelCount) return;

    const scrollContainer = scrollContainerRef.current;
    if (typeof scrollContainer?.scrollTo === 'function') {
      scrollContainer.scrollTo({ top: scrollContainer.scrollHeight, behavior: 'smooth' });
      return;
    }

    const lastLevel = levelContainersRef.current[levels.length - 1];
    if (typeof lastLevel?.scrollIntoView === 'function') {
      lastLevel.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
    }
  }, [levels.length]);

  const move = useCallback((index: number, delta: number) => {
    const next = [...levels];
    [next[index], next[index + delta]] = [next[index + delta], next[index]];
    onChange(next);
  }, [levels, onChange]);

  const levelIds = useMemo(() => levels.map(level => {
    if (level.levelId) return level.levelId;
    const existing = levelKeysRef.current.get(level);
    if (existing) return existing;
    const created = `approval-level-${nextLevelKeyRef.current++}`;
    levelKeysRef.current.set(level, created);
    return created;
  }), [levels]);
  const activeLevelIndex = activeLevelId ? levelIds.indexOf(activeLevelId) : -1;
  const activeLevel = activeLevelIndex >= 0 ? levels[activeLevelIndex] : null;

  function handleDragEnd(event: DragEndEvent) {
    setActiveLevelId(null);
    if (structureLocked || !event.over || event.active.id === event.over.id) return;
    const currentIndex = levelIds.indexOf(String(event.active.id));
    const nextIndex = levelIds.indexOf(String(event.over.id));
    if (currentIndex < 0 || nextIndex < 0) return;
    onChange(arrayMove(levels, currentIndex, nextIndex));
  }

  return <AssignmentSectionLayout
    title="Niveles de aprobación"
    className="flex-1 min-h-0 overflow-hidden"
    headerRight={<div className="flex items-center gap-2">
      <Button
        ref={addLevelRef}
        type="button"
        variant="ghost"
        size="xs"
        className="shrink-0 gap-1.5 px-3"
        disabled={disabled || structureLocked || reachedMaximum}
        title={reachedMaximum ? `Se pueden configurar hasta ${MAX_APPROVAL_LEVELS} niveles de aprobación.` : undefined}
        onClick={() => onChange([...levels, { levelId: crypto.randomUUID(), userId: null, groupId: null, label: '' }])}
      ><Plus size={15} /> Agregar nivel</Button>
      {headerActions}
    </div>}
  >
    {contextControl}
    <SelectorPanel
      label="Asignados"
      count={levels.length}
      minHeight="auto"
      maxHeight="auto"
      scrollable={false}
      className="p-1.5"
    >
      <DndContext
        sensors={sensors}
        collisionDetection={closestCenter}
        onDragStart={event => setActiveLevelId(String(event.active.id))}
        onDragCancel={() => setActiveLevelId(null)}
        onDragEnd={handleDragEnd}
      >
        <ScrollMask
          containerRef={scrollContainerRef}
          direction="vertical"
          fadeEdges="both"
          fadeSize="2.5rem"
          dynamic
          hideScrollbar={false}
          className="flex-1 min-h-0 sataxis-custom-scrollbar"
          contentClassName="flex min-h-full flex-col gap-1"
        >
          <SortableContext items={levelIds} strategy={verticalListSortingStrategy}>
            {levels.map((level, index) => {
              const invalid = Boolean(error && invalidLevels[index]);
              return <ApprovalLevelRow
                key={levelIds[index]}
                id={levelIds[index]}
                level={level}
                context={context}
                index={index}
                levels={levels}
                disabled={disabled}
                structureLocked={structureLocked}
                invalid={invalid}
                excludedIds={excludedIdsByIndex[index]}
                containerRef={element => { levelContainersRef.current[index] = element; }}
                onMove={move}
                onChange={onChange}
              />;
            })}
          </SortableContext>
        </ScrollMask>
        {typeof document !== 'undefined' && createPortal(
          <DragOverlay zIndex={1000} dropAnimation={null}>
            {activeLevel && <ApprovalLevelDragOverlay
              level={activeLevel}
              index={activeLevelIndex}
              levels={levels}
              invalid={Boolean(error && !approvalLevelKey(activeLevel))}
            />}
          </DragOverlay>,
          document.body,
        )}
      </DndContext>
    </SelectorPanel>
  </AssignmentSectionLayout>;
}
