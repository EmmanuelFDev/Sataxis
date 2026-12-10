import { DropdownMenu, DropdownMenuTrigger, DropdownMenuContent, DropdownMenuItem } from '@/components/ui/dropdown-menu';
import { DropdownListBody, DropdownListContainer, DropdownTriggerPill } from '@/components/ui/DropdownListLayout';
import { ListChecks, Pause, Play, RotateCw, XCircle } from 'lucide-react';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { TRACE_JOB_ACTIONS, type TraceQueueAction,
  type useTraceJobSelection } from '../hooks/useTraceJobSelection';

type Selection = ReturnType<typeof useTraceJobSelection>;

export function TraceJobSelectionToolbar({ selection, disabled, onAction }: {
  selection: Selection; disabled: boolean; onAction: (action: TraceQueueAction) => void;
}) {
  const icons = { retry: RotateCw, pause: Pause, resume: Play, cancel: XCircle };
  const busy = disabled;
  return <div className="flex items-center">
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <DropdownTriggerPill
          icon={<ListChecks className="size-4" />}
          label={`Acciones (${selection.selected.length})`}
          disabled={busy || selection.selected.length === 0}
        />
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" sideOffset={6} className="min-w-52 border-none bg-transparent p-0 shadow-lg">
        <DropdownListContainer>
          <DropdownListBody className="flex flex-col gap-0.5">
            {TRACE_JOB_ACTIONS.map(option => {
              const capability = selection.selected.find(row => row.actionCapabilities?.[option.capability].allowed !== true)
                ?.actionCapabilities?.[option.capability];
              const allowed = selection.selected.length > 0 && selection.selected.every(row => row.actionCapabilities?.[option.capability].allowed === true);
              const Icon = icons[option.action];
              const item = <DropdownMenuItem disabled={!allowed} className="w-full gap-2.5 py-2"
                onSelect={() => onAction(option.action)}><Icon className="size-4 shrink-0" /><span>{option.label}</span></DropdownMenuItem>;
              return allowed ? <span key={option.action}>{item}</span>
                : <UiTooltip key={option.action} text={capability?.blockReason || 'Toda la selección debe admitir esta acción.'}
                  triggerClassName="block w-full">{item}</UiTooltip>;
            })}
            <DropdownMenuItem className="w-full gap-2.5 py-2 text-secondary-color" onSelect={selection.clear}>
              <XCircle className="size-4 shrink-0" /><span>Deseleccionar</span>
            </DropdownMenuItem>
          </DropdownListBody>
        </DropdownListContainer>
      </DropdownMenuContent>
    </DropdownMenu>
  </div>;
}
