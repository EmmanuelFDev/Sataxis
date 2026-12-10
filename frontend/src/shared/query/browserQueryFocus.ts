import { focusManager } from '@tanstack/react-query';

export interface BrowserFocusSnapshot {
  focused: boolean;
  sequence: number;
}

const browserFocusListeners = new Set<(snapshot: BrowserFocusSnapshot) => void>();
let browserFocusSnapshot: BrowserFocusSnapshot = {
  focused: typeof document !== 'undefined'
    && document.visibilityState === 'visible'
    && (typeof document.hasFocus !== 'function' || document.hasFocus()),
  sequence: 0,
};
let configured = false;

function updateBrowserFocus(next: boolean) {
  if (browserFocusSnapshot.focused === next) return;
  browserFocusSnapshot = { focused: next, sequence: browserFocusSnapshot.sequence + 1 };
  browserFocusListeners.forEach(listener => listener(browserFocusSnapshot));
}

export function getBrowserFocusSnapshot(): BrowserFocusSnapshot {
  return browserFocusSnapshot;
}

export function subscribeBrowserFocus(
  listener: (snapshot: BrowserFocusSnapshot) => void,
): () => void {
  browserFocusListeners.add(listener);
  return () => browserFocusListeners.delete(listener);
}

/** Cambiar entre ventanas también recupera el foco, aunque ambas pestañas sigan visibles. */
export function configureBrowserQueryFocus() {
  if (configured) return;
  configured = true;
  const focus = () => updateBrowserFocus(document.visibilityState === 'visible');
  const blur = () => updateBrowserFocus(false);
  const visibility = () => updateBrowserFocus(document.visibilityState === 'visible'
    && (typeof document.hasFocus !== 'function' || document.hasFocus()));
  window.addEventListener('focus', focus);
  window.addEventListener('blur', blur);
  document.addEventListener('visibilitychange', visibility);

  focusManager.setEventListener(onFocus => {
    return subscribeBrowserFocus(next => onFocus(next.focused));
  });
  focusManager.setFocused(browserFocusSnapshot.focused);
}
