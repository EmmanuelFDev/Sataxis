import { useCallback, useMemo, useState } from 'react';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector/ListSelector';

// El editor conserva etiquetas fuera de página aunque el tab del selector se desmonte.
export function useSelectorItemMemory(snapshot: ListSelectorItem[]) {
  const [memory, setMemory] = useState<{ snapshot: ListSelectorItem[]; items: ListSelectorItem[] }>({ snapshot, items: [] });
  const current = memory.snapshot === snapshot ? memory : { snapshot, items: [] };
  if (memory.snapshot !== snapshot) setMemory(current);
  const items = useMemo(() => Array.from(new Map([...current.items, ...snapshot].map(item => [item.id, item])).values()), [current.items, snapshot]);
  const rememberItems = useCallback((incoming: ListSelectorItem[]) => {
    setMemory(previous => {
      const previousItems = previous.snapshot === snapshot ? previous.items : [];
      const map = new Map(previousItems.map(item => [item.id, item]));
      let changed = false;
      for (const item of incoming) {
        if (snapshot.some(original => original.id === item.id)) continue;
        if (map.get(item.id) !== item) { map.set(item.id, item); changed = true; }
      }
      return changed ? { snapshot, items: Array.from(map.values()) } : previous;
    });
  }, [snapshot]);
  return { items, rememberItems };
}
