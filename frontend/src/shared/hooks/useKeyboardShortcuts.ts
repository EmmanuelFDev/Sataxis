import { useEffect } from 'react';

export interface KeyboardShortcutConfig {
  action: (event: KeyboardEvent) => void;
  preventDefault?: boolean;
}

export interface UseKeyboardShortcutsOptions {
  enabled?: boolean;
  /** Si debe ignorar automáticamente cuando el foco está en inputs/textareas/selects (default: true) */
  ignoreFormInputs?: boolean;
  /** Si debe ignorar automáticamente cuando hay modales o diálogos abiertos (default: true) */
  ignoreWhenDialogOpen?: boolean;
}

/**
 * Hook reutilizable para registrar atajos de teclado y navegación por teclas.
 * Encapsula la escucha de eventos, guardas de formularios y prevención de conflictos con diálogos.
 *
 * @example
 * useKeyboardShortcuts({
 *   ArrowDown: () => handleNext(),
 *   ArrowUp: () => handlePrevious(),
 *   Enter: () => handleOpen(),
 * }, { enabled: !isModalOpen });
 */
export function useKeyboardShortcuts(
  shortcuts: Record<string, ((event: KeyboardEvent) => void) | KeyboardShortcutConfig>,
  options: UseKeyboardShortcutsOptions = {}
) {
  const {
    enabled = true,
    ignoreFormInputs = true,
    ignoreWhenDialogOpen = true,
  } = options;

  useEffect(() => {
    if (!enabled) return;

    function handleKeyDown(event: KeyboardEvent) {
      if (event.defaultPrevented) return;

      // 1. O(1) Fast path: Si la tecla pulsada no es un atajo registrado, salir inmediatamente
      // sin ejecutar lecturas ni queries sobre el DOM.
      const shortcut = shortcuts[event.key];
      if (!shortcut) return;

      // 2. Guardas de contexto de formulario
      if (ignoreFormInputs) {
        const activeEl = document.activeElement as HTMLElement | null;
        const tagName = activeEl?.tagName;
        if (
          tagName === 'INPUT' ||
          tagName === 'TEXTAREA' ||
          tagName === 'SELECT' ||
          activeEl?.isContentEditable
        ) {
          return;
        }
      }

      // 3. Guarda de modales / diálogos superpuestos / drawers
      if (ignoreWhenDialogOpen) {
        const hasOpenDialog = Boolean(
          document.querySelector(
            '[role="dialog"], .modalBackdrop, .modalPanel, [data-slot="splitlayout-detail"], .sataxis-drawer-animate-in, [data-state="open"][data-radix-popper-content-wrapper]'
          )
        );
        if (hasOpenDialog) return;
      }

      // 4. Ejecución del atajo
      if (typeof shortcut === 'function') {
        event.preventDefault();
        shortcut(event);
      } else {
        if (shortcut.preventDefault !== false) {
          event.preventDefault();
        }
        shortcut.action(event);
      }
    }

    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [shortcuts, enabled, ignoreFormInputs, ignoreWhenDialogOpen]);
}

export default useKeyboardShortcuts;
