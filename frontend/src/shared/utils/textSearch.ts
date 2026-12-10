const SPANISH_LOCALE = 'es-AR';
const LOWER_ENYE_PLACEHOLDER = '\uE000';
const UPPER_ENYE_PLACEHOLDER = '\uE001';

/**
 * Normaliza texto para búsquedas humanas en español.
 * Ignora mayúsculas y marcas diacríticas, pero conserva ñ como letra distinta de n,
 * igual que la collation española usada por la API.
 */
export function normalizeSearchText(value: unknown): string {
  return String(value ?? '')
    .replaceAll('ñ', LOWER_ENYE_PLACEHOLDER)
    .replaceAll('Ñ', UPPER_ENYE_PLACEHOLDER)
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replaceAll(LOWER_ENYE_PLACEHOLDER, 'ñ')
    .replaceAll(UPPER_ENYE_PLACEHOLDER, 'Ñ')
    .toLocaleLowerCase(SPANISH_LOCALE)
    .trim();
}

export function searchTextIncludes(value: unknown, search: unknown): boolean {
  const normalizedSearch = normalizeSearchText(search);
  return normalizedSearch.length === 0 || normalizeSearchText(value).includes(normalizedSearch);
}

export function searchTextIncludesEveryTerm(value: unknown, search: unknown): boolean {
  const terms = normalizeSearchText(search).split(/\s+/).filter(Boolean);
  if (terms.length === 0) return true;
  const normalizedValue = normalizeSearchText(value);
  return terms.every((term) => normalizedValue.includes(term));
}
