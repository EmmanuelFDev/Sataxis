import { describe, expect, it } from 'vitest';
import { normalizeSearchText, searchTextIncludes, searchTextIncludesEveryTerm } from './textSearch';

describe('textSearch', () => {
  it.each([
    ['Configuración', 'configuracion'],
    ['ÁRBOL TÉCNICO', 'arbol tecnico'],
    ['Gestión de identidades', 'gestion identidades'],
  ])('ignora acentos y mayúsculas al buscar %s', (value, search) => {
    expect(searchTextIncludesEveryTerm(value, search)).toBe(true);
  });

  it('conserva ñ como letra distinta de n', () => {
    expect(normalizeSearchText('año')).toBe('año');
    expect(searchTextIncludes('año', 'ano')).toBe(false);
  });
});
