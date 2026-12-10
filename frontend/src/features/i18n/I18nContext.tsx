import { createContext, useContext, useMemo, useState } from 'react';
import type { ReactNode } from 'react';

export type AppLanguage = 'es';

const LANGUAGE_KEY = 'sataxis_language';

type LanguageContextValue = {
  language: AppLanguage;
  setLanguage: (language: AppLanguage) => void;
  translate: (text: string) => string;
};

const LanguageContext = createContext<LanguageContextValue | undefined>(undefined);
let currentLanguage: AppLanguage = 'es';

function readLanguage(): AppLanguage {
  try { localStorage.setItem(LANGUAGE_KEY, 'es'); } catch { /* sin efecto */ }
  return 'es';
}

export function getCurrentLanguage(): AppLanguage {
  return currentLanguage;
}

export function translateUiText(text: string, _language: AppLanguage = currentLanguage): string {
  return text;
}

export function LanguageProvider({ children }: { children: ReactNode }) {
  const [language, setLanguageState] = useState<AppLanguage>(() => readLanguage());

  const setLanguage = (_next: AppLanguage) => {
    currentLanguage = 'es';
    try { localStorage.setItem(LANGUAGE_KEY, 'es'); } catch { /* sin efecto */ }
    setLanguageState('es');
  };

  const value = useMemo(() => ({ language, setLanguage, translate: (text: string) => text }), [language]);
  return <LanguageContext.Provider value={value}>{children}</LanguageContext.Provider>;
}

export function useLanguage() {
  const context = useContext(LanguageContext);
  if (!context) throw new Error('useLanguage debe usarse dentro de LanguageProvider');
  return context;
}
