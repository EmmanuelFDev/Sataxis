import { memo, useCallback, useEffect, useMemo, useState } from 'react';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import {
  Command,
  CommandDialog,
  CommandEmpty,
  CommandGroup,
  CommandInput,
  CommandItem,
  CommandList,
} from '@/components/ui/command';
import { cn } from '@/lib/utils';
import type { ConfigurationSectionId } from '../../configuration/configurationTypes';
import {
  normalizeSearchText,
  SYSTEM_SETTINGS_SEARCH_INDEX,
  type SettingsSearchableItem,
} from './systemSettingsIndex';
import { useSettingsSpotlight } from './useSettingsSpotlight';

export interface SystemSettingsSearchProps {
  onSelectSection: (section: ConfigurationSectionId) => void;
  className?: string;
}

function filterSettingsCommand(value: string, search: string): number {
  const normalizedValue = normalizeSearchText(value);
  const normalizedSearch = normalizeSearchText(search);
  if (!normalizedSearch) return 1;
  if (normalizedValue.includes(normalizedSearch)) return 1;

  const terms = normalizedSearch.split(/\s+/).filter(Boolean);
  return terms.length > 1 && terms.every((term) => normalizedValue.includes(term)) ? 0.75 : 0;
}

export const SystemSettingsSearch = memo(function SystemSettingsSearch({
  onSelectSection,
  className = '',
}: SystemSettingsSearchProps) {
  const [open, setOpen] = useState(false);
  const { navigateToItem } = useSettingsSpotlight(onSelectSection);

  const groupedItems = useMemo(() => {
    return SYSTEM_SETTINGS_SEARCH_INDEX.reduce<Map<string, SettingsSearchableItem[]>>(
      (acc, item) => {
        const list = acc.get(item.sectionLabel) ?? [];
        list.push(item);
        acc.set(item.sectionLabel, list);
        return acc;
      },
      new Map()
    );
  }, []);

  const handleSelect = useCallback(
    (item: SettingsSearchableItem) => {
      setOpen(false);
      navigateToItem(item);
    },
    [navigateToItem]
  );

  // Atajos globales '/' y 'Ctrl+K' / 'Cmd+K' para abrir el buscador
  useEffect(() => {
    function handleKeyDown(event: globalThis.KeyboardEvent) {
      if (open) return;
      if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === 'k') {
        event.preventDefault();
        setOpen(true);
        return;
      }
      if (event.key === '/') {
        const active = document.activeElement as HTMLElement | null;
        const tag = active?.tagName;
        if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || active?.isContentEditable) {
          return;
        }
        event.preventDefault();
        setOpen(true);
      }
    }

    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [open]);

  return (
    <>
      <button
        type="button"
        onClick={() => setOpen(true)}
        className={cn(
          'relative inline-flex items-center justify-center w-[34px] h-[34px] min-w-[34px] max-w-[34px] min-h-[34px] max-h-[34px] p-0 m-0 border-none bg-transparent cursor-pointer overflow-hidden rounded-xl [&_.expandableSearchInput]:!opacity-100 [&_.expandableSearchInput]:!pointer-events-none hover:bg-[var(--background-muted)] transition-colors select-none',
          className
        )}
        title="Buscar configuración (/)"
        aria-label="Buscar configuración"
      >
        <div className="pointer-events-none flex items-center justify-center w-[34px] h-[34px] shrink-0">
          <SearchInput disabled placeholder="" />
        </div>
      </button>

      <CommandDialog open={open} onOpenChange={setOpen} aria-label="Buscar configuración">
        <Command loop label="Buscar configuración" filter={filterSettingsCommand}>
          <CommandInput autoFocus placeholder="Buscar configuración (ej. idioma, timeout, worker, agile)..." aria-label="Buscar configuración" />
          <CommandList className="max-h-[380px] overflow-y-auto sataxis-custom-scrollbar">
            <CommandEmpty>No se encontraron configuraciones.</CommandEmpty>
            {Array.from(groupedItems.entries()).map(([sectionLabel, sectionItems]) => (
              <CommandGroup key={sectionLabel} heading={sectionLabel}>
                {sectionItems.map((item) => (
                  <CommandItem
                    key={item.id}
                    value={`${item.fieldLabel ?? ''} ${item.panelTitle} ${item.sectionLabel} ${item.description} ${item.keywords.join(' ')} ${item.settingKeys?.join(' ') ?? ''}`}
                    onSelect={() => handleSelect(item)}
                    className="cursor-pointer py-1.5 px-2.5"
                  >
                    <div className="flex flex-col gap-0.5 min-w-0 flex-1">
                      <span className="text-xs font-semibold text-primary-color truncate">
                        {item.fieldLabel ?? item.panelTitle}
                      </span>
                      <span className="text-[10px] text-secondary-color truncate">
                        {item.panelTitle}
                      </span>
                    </div>
                  </CommandItem>
                ))}
              </CommandGroup>
            ))}
          </CommandList>
        </Command>
      </CommandDialog>
    </>
  );
});

export default SystemSettingsSearch;
