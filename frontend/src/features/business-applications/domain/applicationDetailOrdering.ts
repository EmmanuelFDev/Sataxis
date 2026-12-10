/** Compara las partes aceptadas de una celda; los vacíos permanecen al final en ambos sentidos. */
export function compareApplicationDetailText(left: readonly string[], right: readonly string[], descending: boolean) {
  for (let index = 0; index < left.length; index++) {
    const a = left[index].trim();
    const b = (right[index] ?? '').trim();
    const compared = Number(!a) - Number(!b)
      || a.localeCompare(b, 'es', { sensitivity: 'base', numeric: false }) * (descending ? -1 : 1);
    if (compared) return compared;
  }
  return 0;
}
