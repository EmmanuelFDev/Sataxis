/** Estilos del correo permitidos también por el renderizador del servidor. */
export const MAIL_FONTS = [
  { value: 'Arial,Helvetica,sans-serif', label: 'Arial' },
  { value: 'Georgia,serif', label: 'Georgia' },
  { value: 'Courier New,monospace', label: 'Courier New' },
];
export const MAIL_FONT_SIZES = [10, 11, 12, 13, 14, 15, 16, 18, 20, 23, 24, 28, 32, 36];
export const MAIL_LINE_HEIGHTS = ['1', '1.15', '1.3', '1.5', '1.65', '1.8', '2'];
export const MAIL_SPACING = [0, 6, 8, 10, 12, 18, 20, 24, 26, 32, 40, 48];
const properties = ['text-align', 'font-size', 'font-family', 'line-height', 'margin-top', 'margin-bottom',
  'font-weight', 'font-style', 'text-decoration'] as const;

export function normalizeMailStyle(property: string, raw: string): string | null {
  const value = raw.trim().toLowerCase();
  if (property === 'text-align') return /^(left|center|right|justify)$/.test(value) ? value : null;
  if (property === 'font-family') {
    const compact = value.replace(/[\s'"]/g, '');
    return MAIL_FONTS.find(font => font.value.toLowerCase().replace(/\s/g, '') === compact)?.value ?? null;
  }
  if (property === 'font-size' || property === 'margin-top' || property === 'margin-bottom') {
    if (!/^\d+px$/.test(value)) return null;
    const number = Number.parseInt(value);
    return property === 'font-size'
      ? number >= 9 && number <= 36 ? `${number}px` : null
      : number >= 0 && number <= 48 ? `${number}px` : null;
  }
  if (property === 'line-height') {
    if (!/^\d+(\.\d{1,2})?$/.test(value)) return null;
    const number = Number(value);
    return number >= 1 && number <= 2 ? String(number) : null;
  }
  if (property === 'font-weight') return /^(normal|bold|400|700)$/.test(value) ? value : null;
  if (property === 'font-style') return /^(normal|italic)$/.test(value) ? value : null;
  if (property === 'text-decoration') return /^(none|underline)$/.test(value) ? value : null;
  return null;
}

export function mailStyleAttribute(element: HTMLElement, omit: readonly string[] = []): string {
  const values = properties.flatMap(property => {
    if (omit.includes(property)) return [];
    const value = normalizeMailStyle(property, element.style.getPropertyValue(property));
    return value ? [`${property}:${value}`] : [];
  });
  return values.length ? ` style="${values.join(';')}"` : '';
}

export function mailInlineHtml(element: HTMLElement, inner: string): string {
  const omit: string[] = [];
  const weight = element.style.fontWeight;
  if (weight === 'bold' || Number(weight) >= 600) { inner = `<strong>${inner}</strong>`; omit.push('font-weight'); }
  if (element.style.fontStyle === 'italic') { inner = `<em>${inner}</em>`; omit.push('font-style'); }
  if (element.style.textDecoration.includes('underline')) { inner = `<u>${inner}</u>`; omit.push('text-decoration'); }
  const style = mailStyleAttribute(element, omit);
  return style ? `<span${style}>${inner}</span>` : inner;
}
