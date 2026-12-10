import type { ReactNode } from 'react';

import {
  Command,
  CommandDialog,
  CommandEmpty,
  CommandGroup,
  CommandInput,
  CommandItem,
  CommandList,
} from '@/components/ui/command';
import { normalizeSearchText } from '@/shared/utils/textSearch';

export interface SidebarCommandItem {
  id: string;
  label: string;
  groupLabel: string;
  sidebarGroupTitle: string;
  to: string;
  icon: ReactNode;
}

export interface SidebarCommandSearchProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  items: SidebarCommandItem[];
  onSelect: (item: SidebarCommandItem) => void;
}

function filterSidebarCommand(value: string, search: string): number {
  const normalizedValue = normalizeSearchText(value);
  const normalizedSearch = normalizeSearchText(search);
  if (!normalizedSearch) return 1;
  if (normalizedValue.includes(normalizedSearch)) return 1;

  const terms = normalizedSearch.split(/\s+/).filter(Boolean);
  return terms.length > 1 && terms.every((term) => normalizedValue.includes(term)) ? 0.75 : 0;
}

export function SidebarCommandSearch({
  open,
  onOpenChange,
  items,
  onSelect,
}: SidebarCommandSearchProps) {
  const groups = items.reduce<Map<string, SidebarCommandItem[]>>((result, item) => {
    const currentItems = result.get(item.groupLabel) ?? [];
    currentItems.push(item);
    result.set(item.groupLabel, currentItems);
    return result;
  }, new Map());

  return (
    <CommandDialog open={open} onOpenChange={onOpenChange} aria-label="Buscar en el menú">
      <Command loop label="Buscar una página" filter={filterSidebarCommand}>
        <CommandInput autoFocus placeholder="Buscar una página..." aria-label="Buscar una página" />
        <CommandList>
          <CommandEmpty>No se encontraron páginas.</CommandEmpty>
          {Array.from(groups.entries()).map(([groupLabel, groupItems]) => (
            <CommandGroup key={groupLabel} heading={groupLabel}>
              {groupItems.map((item) => (
                <CommandItem
                  key={item.id}
                  value={`${item.label} ${item.groupLabel} ${item.to}`}
                  onSelect={() => onSelect(item)}
                >
                  <span className="flex h-7 w-4 shrink-0 items-center justify-center text-current">
                    {item.icon}
                  </span>
                  <span className="min-w-0 flex-1 truncate font-medium">{item.label}</span>
                </CommandItem>
              ))}
            </CommandGroup>
          ))}
        </CommandList>
      </Command>
    </CommandDialog>
  );
}

export default SidebarCommandSearch;
