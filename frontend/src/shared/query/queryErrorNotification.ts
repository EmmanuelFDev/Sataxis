export interface QueryErrorNotification {
  title: string;
  id?: string;
}

export function queryErrorNotification(title: string, id?: string) {
  return { errorNotification: { title, id } satisfies QueryErrorNotification };
}

export function getQueryErrorNotification(
  meta: Record<string, unknown> | undefined,
): QueryErrorNotification | null {
  const value = meta?.errorNotification;
  if (!value || typeof value !== 'object') return null;

  const title = Reflect.get(value, 'title');
  const id = Reflect.get(value, 'id');
  if (typeof title !== 'string' || !title.trim()) return null;

  return {
    title,
    id: typeof id === 'string' && id ? id : undefined,
  };
}
