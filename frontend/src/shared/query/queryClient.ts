import { QueryCache, QueryClient, type Query } from '@tanstack/react-query';
import { dismissNotification, notifyError } from '@/shared/hooks/useToastNotification';
import { getQueryErrorNotification } from './queryErrorNotification';
import { refetchOnFocusAfter } from './refetchOnFocusAfter';
import { ApiError } from '@/services/api';
import { isQueryCancellation } from '@/services/queryCancellation';

function errorMessageOf(error: unknown): string {
  if (error instanceof Error) return error.message;
  return typeof error === 'string' ? error : JSON.stringify(error);
}

export function createSataxisQueryClient(): QueryClient {
  const refreshErrors = new WeakMap<Query<unknown, unknown>, string>();
  const client = new QueryClient({
    queryCache: new QueryCache({
      onSuccess: (_data, query) => {
        const id = refreshErrors.get(query);
        if (!id) return;
        refreshErrors.delete(query);
        dismissNotification(id);
      },
      onError: (error, query) => {
        if (isQueryCancellation(error)) return;
        const notification = getQueryErrorNotification(query.meta);
        if (!notification) return;

        if (query.state.data !== undefined) {
          if (refreshErrors.has(query)) return;
          const id = `query-refresh-error:${query.queryHash}`;
          refreshErrors.set(query, id);
          notifyError(error, notification.title, 6000, id, { presentation: 'toast' });
          return;
        }

        const fallbackId = `query-error:${errorMessageOf(error)}`;
        notifyError(error, notification.title, 6000, notification.id ?? fallbackId);
      },
    }),
    defaultOptions: {
      queries: {
        staleTime: 60_000,
        gcTime: 10 * 60_000,
        refetchOnWindowFocus: false,
        retry: (failureCount, error) => failureCount < 1 && !isQueryCancellation(error)
          && !(error instanceof ApiError && [408, 499, 504].includes(error.status)),
      },
    },
  });
  // Un modal puede seguir montado al cerrarse. Cancelar sólo cuando ningún
  // observador habilitado necesita la lectura; conservar las consultas compartidas.
  client.getQueryCache().subscribe(event => {
    if ((event.type === 'observerOptionsUpdated' || event.type === 'observerRemoved') && event.query.getObserversCount() > 0
      && !event.query.isActive() && event.query.state.fetchStatus === 'fetching')
      void event.query.cancel({ revert: true });
  });
  // Recuperar una política vigente sin repetir lecturas al alternar rápidamente ventanas.
  client.setQueryDefaults(['access-change-approval-policy'], {
    staleTime: 0,
    refetchOnWindowFocus: query => refetchOnFocusAfter(query, 15_000),
    refetchOnReconnect: 'always',
  });
  return client;
}
