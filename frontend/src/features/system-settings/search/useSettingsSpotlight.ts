import { useCallback } from 'react';
import type { ConfigurationSectionId } from '../../configuration/configurationTypes';
import type { SettingsSearchableItem } from './systemSettingsIndex';

export function useSettingsSpotlight(onSelectSection: (section: ConfigurationSectionId) => void) {
  const navigateToItem = useCallback((item: SettingsSearchableItem) => {
    onSelectSection(item.section);

    let attempts = 0;
    const maxAttempts = 30;

    function tryFocus() {
      const element = document.getElementById(item.domId);
      if (element) {
        element.scrollIntoView({ behavior: 'smooth', block: 'center' });
        element.classList.remove('settings-spotlight-target');
        // Forzar reflujo para reiniciar la animación
        void element.offsetWidth;
        element.classList.add('settings-spotlight-target');
        setTimeout(() => {
          element.classList.remove('settings-spotlight-target');
        }, 2500);
        return;
      }
      if (++attempts < maxAttempts) {
        setTimeout(tryFocus, 50);
      }
    }

    requestAnimationFrame(() => {
      setTimeout(tryFocus, 50);
    });
  }, [onSelectSection]);

  return { navigateToItem };
}
