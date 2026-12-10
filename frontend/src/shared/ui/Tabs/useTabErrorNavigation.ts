import { useEffect, useRef } from 'react';

export type TabErrorFields<Value extends string> = Partial<
  Record<Value, readonly string[]>
>;

export interface UseTabErrorNavigationOptions<Value extends string> {
  errors?: Readonly<Record<string, unknown>>;
  fieldsByTab?: TabErrorFields<Value>;
  onTabChange: (tab: Value) => void;
}

export function findFirstTabWithError<Value extends string>(
  errors?: Readonly<Record<string, unknown>>,
  fieldsByTab?: TabErrorFields<Value>,
): Value | null {
  if (!errors || !fieldsByTab) return null;

  for (const tab of Object.keys(fieldsByTab) as Value[]) {
    const fields = fieldsByTab[tab] ?? [];
    if (fields.some((field) => Boolean(errors[field]))) return tab;
  }

  return null;
}

/** Navega al primer tab que contiene un campo inválido cuando cambia la validación. */
export function useTabErrorNavigation<Value extends string>({
  errors,
  fieldsByTab,
  onTabChange,
}: UseTabErrorNavigationOptions<Value>) {
  const onTabChangeRef = useRef(onTabChange);
  onTabChangeRef.current = onTabChange;

  const targetTab = findFirstTabWithError(errors, fieldsByTab);

  useEffect(() => {
    if (targetTab) onTabChangeRef.current(targetTab);
  }, [errors, targetTab]);

  return targetTab;
}
