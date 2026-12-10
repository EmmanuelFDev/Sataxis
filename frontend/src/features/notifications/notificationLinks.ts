export function notificationDetailUrl(id: string): string {
  return `/notifications?notice=${encodeURIComponent(id)}`;
}

export function notificationIdFromSearch(search: string): string | null {
  const id = new URLSearchParams(search).get('notice');
  return id && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id) ? id : null;
}
