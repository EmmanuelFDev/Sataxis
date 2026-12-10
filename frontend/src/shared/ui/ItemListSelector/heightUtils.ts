export interface ParsedDimension {
  className?: string;
  styleValue?: string;
}

export const DEFAULT_SELECTOR_MAX_HEIGHT = 350;
export const DEFAULT_SELECTOR_MIN_HEIGHT = 'auto' as const;

/**
 * Normaliza valores de altura (numéricos, string en px o clases de Tailwind)
 * para asegurar que estilos dinámicos (como 290px) se apliquen de forma fiable
 * mediante inline-styles aunque Tailwind no haya precompilado la clase arbitraria.
 */
export function parseHeightDimension(
  val: string | number | undefined,
): ParsedDimension {
  if (val === undefined || val === null || val === '') return {};
  if (typeof val === 'number') {
    return { styleValue: `${val}px` };
  }
  const trimmed = val.trim();
  if (trimmed === 'auto' || trimmed === 'compact') return {};
  // Clases arbitrarias de Tailwind como min-h-[290px], max-h-[290px], h-[290px]
  const arbitraryMatch = trimmed.match(/^(?:min-h|max-h|h)-\[(\d+(?:px|rem|vh|%)?)\]$/);
  if (arbitraryMatch) {
    const unit = arbitraryMatch[1].match(/[a-z%]/) ? arbitraryMatch[1] : `${arbitraryMatch[1]}px`;
    return { styleValue: unit };
  }
  if (/^\d+(?:\.\d+)?$/.test(trimmed)) return { styleValue: `${trimmed}px` };
  if (/^\d+(?:\.\d+)?(?:px|rem|vh|dvh|%)$/.test(trimmed)) return { styleValue: trimmed };
  if (/^(?:calc|min|max|clamp)\(.+\)$/.test(trimmed)) return { styleValue: trimmed };
  // Clases estándar de Tailwind como h-full, min-h-0, flex-1, etc.
  return { className: trimmed };
}
