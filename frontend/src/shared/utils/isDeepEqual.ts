import isEqual from 'lodash.isequal';

/**
 * Comprueba igualdad estructural profunda entre dos valores de forma robusta
 * usando lodash.isequal (soporta referencias circulares, Maps, Sets, Dates, Arrays y objetos anidados).
 */
export function isDeepEqual(a: unknown, b: unknown): boolean {
  return isEqual(a, b);
}

export default isDeepEqual;
