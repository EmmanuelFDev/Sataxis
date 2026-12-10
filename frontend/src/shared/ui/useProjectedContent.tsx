import { useLayoutEffect, useMemo, useState, useSyncExternalStore, type ReactNode } from 'react';

function createContentStore() {
  let content: ReactNode = null;
  const listeners = new Set<() => void>();
  return {
    getSnapshot: () => content,
    subscribe: (listener: () => void) => {
      listeners.add(listener);
      return () => { listeners.delete(listener); };
    },
    update: (next: ReactNode) => {
      if (Object.is(content, next)) return;
      content = next;
      listeners.forEach(listener => listener());
    },
  };
}

function ProjectedContent({ store }: { store: ReturnType<typeof createContentStore> }) {
  return useSyncExternalStore(store.subscribe, store.getSnapshot, store.getSnapshot);
}

/** Actualiza el contenido proyectado sin volver a renderizar el layout que lo registra. */
export function useProjectedContent(children: ReactNode): ReactNode {
  const [store] = useState(createContentStore);
  useLayoutEffect(() => { store.update(children); }, [children, store]);
  const projection = useMemo(() => <ProjectedContent store={store} />, [store]);
  return children === null || children === undefined || children === false ? null : projection;
}
