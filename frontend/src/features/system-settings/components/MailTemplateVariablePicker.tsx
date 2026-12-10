import { useState, type MouseEvent } from 'react';
import { Braces, Check } from 'lucide-react';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Command, CommandEmpty, CommandInput, CommandItem, CommandList } from '@/components/ui/command';
import { useEscapeKey } from '@/shared/hooks/useEscapeKey';
import { getVariableDescription, getVariableLabel } from '../domain/mailTemplateRichText';

interface Props {
  variables: readonly string[];
  usedVariables: ReadonlySet<string>;
  onInsert: (variable: string) => void;
  onOpen: () => void;
  keepSelection: (event: MouseEvent) => void;
  buttonClassName: string;
  disabled?: boolean;
}

const normalized = (text: string) => text.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLocaleLowerCase('es');

export function MailTemplateVariablePicker({ variables, usedVariables, onInsert, onOpen, keepSelection, buttonClassName, disabled }: Props) {
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState('');
  useEscapeKey(() => setOpen(false), open);

  return <Popover open={open} onOpenChange={next => {
    setOpen(next);
    if (next) { setQuery(''); onOpen(); }
  }}>
    <PopoverTrigger asChild>
      <button type="button" disabled={disabled} className={buttonClassName} aria-label="Insertar variable" title="Insertar variable" onMouseDown={keepSelection}>
        <Braces className="h-4 w-4" aria-hidden="true" />
      </button>
    </PopoverTrigger>
    <PopoverContent align="end" collisionPadding={12} className="w-80 max-w-[calc(100vw-24px)] p-1 overflow-hidden"
      onCloseAutoFocus={event => event.preventDefault()}>
      <Command label="Filtrar variables" filter={(value, search) => normalized(value).includes(normalized(search)) ? 1 : 0}>
        <CommandInput aria-label="Filtrar variables" placeholder="Buscar nombre, descripción o variable…" value={query} onValueChange={setQuery} />
        <CommandList label="Variables disponibles" className="overflow-y-auto overscroll-contain sataxis-custom-scrollbar"
          style={{ maxHeight: 'min(320px, 40vh, calc(var(--radix-popover-content-available-height) - 64px))' }}>
          <CommandEmpty>No hay variables que coincidan.</CommandEmpty>
          {variables.map(variable => <CommandItem key={variable}
            value={`${getVariableLabel(variable)} ${getVariableDescription(variable)} ${variable}`}
            onMouseDown={keepSelection}
            onSelect={() => { onInsert(variable); setOpen(false); }}>
            <span className="min-w-0 flex-1">
              <span className="block text-sm font-medium text-primary-color">{getVariableLabel(variable)}</span>
              <span className="block text-xs text-secondary-color">{getVariableDescription(variable)}</span>
              <span className="block text-xs text-subtitle-color">{variable}</span>
            </span>
            {usedVariables.has(variable) && <Check className="h-4 w-4 shrink-0 text-primary-color" aria-label="Ya utilizada" />}
          </CommandItem>)}
        </CommandList>
      </Command>
    </PopoverContent>
  </Popover>;
}
