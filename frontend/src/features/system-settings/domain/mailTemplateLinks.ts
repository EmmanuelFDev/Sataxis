export const NOTICE_DETAIL_HREF = '{detailUrl}';

export function isNoticeDetailHref(value: string): boolean {
  return /^(\{detailUrl\}|\{\{detailUrl\}\})$/i.test(value.trim());
}

export function normalizeMailTemplateHref(value: string): string | null {
  const raw = value.trim();
  if (isNoticeDetailHref(raw)) return NOTICE_DETAIL_HREF;
  if (!raw || /[\u0000-\u0020{}]/.test(raw) || /^(?:javascript|data|mailto|file):/i.test(raw)) return null;
  const candidate = /^[a-z][a-z0-9+.-]*:/i.test(raw) ? raw : `https://${raw}`;
  try {
    const url = new URL(candidate);
    return ['https:', 'http:'].includes(url.protocol) && url.hostname && !url.username && !url.password ? url.href : null;
  } catch { return null; }
}
