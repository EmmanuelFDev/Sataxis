import { createContext, useLayoutEffect, useRef, type ReactNode } from 'react';
import { useLocation, useNavigationType } from 'react-router-dom';

export const BrowserHistoryBackContext = createContext(false);

export function BrowserHistoryDirectionProvider({ children }: { children: ReactNode }) {
  const { key } = useLocation();
  const action = useNavigationType();
  const historyEntry = window.history.state as { idx?: number; key?: string } | null;
  const index = (historyEntry?.key ?? 'default') === key ? historyEntry?.idx : undefined;
  const previous = useRef<{ key: string; index?: number; back: boolean } | null>(null);
  const last = previous.current;
  const back = last?.key === key ? last.back
    : action === 'POP' && typeof index === 'number' && typeof last?.index === 'number' && index < last.index;

  useLayoutEffect(() => {
    previous.current = { key, index, back };
  }, [key, index, back]);

  return <BrowserHistoryBackContext.Provider value={back}>{children}</BrowserHistoryBackContext.Provider>;
}
