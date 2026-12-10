import { useEffect, useRef } from "react";

interface EscapeEntry {
  id: number;
  handler: () => void;
}

let nextId = 0;
const escapeStack: EscapeEntry[] = [];

if (typeof window !== "undefined") {
  window.addEventListener(
    "keydown",
    (event: KeyboardEvent) => {
      if (event.defaultPrevented) return;
      if (event.key === "Escape") {
        if (escapeStack.length > 0) {
          event.preventDefault();
          event.stopPropagation();
          // LIFO: El último modal en abrirse (el superior) es el primero en cerrarse
          const topEntry = escapeStack[escapeStack.length - 1];
          topEntry.handler();
        }
      }
    },
    true
  );
}

/**
 * Hook reutilizable para capturar la tecla Escape (Escape) y ejecutar una acción.
 * Utiliza una pila LIFO (Last In, First Out) global para garantizar que en modales
 * superpuestos o anidados siempre se cierre primero el modal superior.
 *
 * @param onEscape Callback a ejecutar al presionar Escape
 * @param enabled Si el listener está activo (por defecto true)
 */
export function useEscapeKey(onEscape: () => void, enabled: boolean = true) {
  const handlerRef = useRef(onEscape);
  handlerRef.current = onEscape;

  useEffect(() => {
    if (!enabled) return;

    const id = ++nextId;
    escapeStack.push({
      id,
      handler: () => handlerRef.current(),
    });

    return () => {
      const index = escapeStack.findIndex((entry) => entry.id === id);
      if (index !== -1) {
        escapeStack.splice(index, 1);
      }
    };
  }, [enabled]);
}

export default useEscapeKey;
