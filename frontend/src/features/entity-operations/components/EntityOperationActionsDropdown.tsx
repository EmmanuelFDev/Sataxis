import { Loader2, RefreshCw } from 'lucide-react';
import { UiTooltip } from '@/components/tooltip/tooltip';
import {
  DropdownListBody,
  DropdownListContainer,
  DropdownListTitle,
  DropdownTriggerPill,
} from '@/components/ui/DropdownListLayout';
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu';
import type { EntityOperationView } from '@/shared/governed-operations/entityOperationNavigation';
import type { EntityOperationMenuAction } from './EntityOperationMenu';

export function EntityOperationActionsDropdown<View extends string = EntityOperationView>({
  actions,
  loading,
  error,
  disabled,
  onSelect,
  onRefresh,
}: {
  actions: EntityOperationMenuAction<View>[];
  loading: boolean;
  error: boolean;
  disabled: boolean;
  onSelect: (view: View) => void;
  onRefresh: () => void;
}) {
  return <DropdownMenu>
    <DropdownMenuTrigger asChild>
      <DropdownTriggerPill label="Acciones" disabled={disabled} />
    </DropdownMenuTrigger>
    <DropdownMenuContent
      aria-label="Acciones disponibles"
      onEscapeKeyDown={event => event.stopPropagation()}
      align="end"
      sideOffset={6}
      className="min-w-64 border-none bg-transparent p-0 shadow-lg"
    >
      <DropdownListContainer>
        <DropdownListTitle title="Acciones disponibles" />
        <DropdownListBody>
          {loading ? <div role="status" aria-label="Cargando acciones" className="flex h-16 items-center justify-center">
            <Loader2 className="size-5 animate-spin text-secondary-color" aria-hidden="true" />
          </div> : actions.length > 0 ? actions.map(({ view, label, Icon, disabled: actionDisabled, tooltip }) => (
            <UiTooltip key={view} text={tooltip} side="left" triggerClassName="flex w-full">
              <DropdownMenuItem
                disabled={actionDisabled}
                className="w-full gap-2.5 py-2"
                onSelect={() => onSelect(view)}
              >
                <Icon className="size-4 shrink-0 text-secondary-color" aria-hidden="true" />
                <span>{label}</span>
              </DropdownMenuItem>
            </UiTooltip>
          )) : <div className="px-3 py-2 text-center text-xs text-secondary-color">
            No hay acciones disponibles.
          </div>}
          {error && <DropdownMenuItem className="w-full gap-2.5 py-2" onSelect={onRefresh}>
            <RefreshCw className="size-4 shrink-0 text-secondary-color" aria-hidden="true" />
            <span>Actualizar acciones</span>
          </DropdownMenuItem>}
        </DropdownListBody>
      </DropdownListContainer>
    </DropdownMenuContent>
  </DropdownMenu>;
}

export default EntityOperationActionsDropdown;
