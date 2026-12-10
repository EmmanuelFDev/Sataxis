import { useEffect, useState } from 'react';
import { useUnclassifiedExternalAccesses } from './useUnclassifiedExternalAccesses';

export function useCertificationPersonObservations(runId: string, personId: string, nodeKey = '') {
  const scope = JSON.stringify([runId, personId, nodeKey]);
  const [pagination, setPagination] = useState({ scope, page: 1 });
  const [pageSize, setPageSize] = useState(20);
  const page = pagination.scope === scope ? pagination.page : 1;
  useEffect(() => { setPagination({ scope, page: 1 }); }, [scope]);
  const query = useUnclassifiedExternalAccesses(runId, '', page, pageSize, Boolean(personId), personId, nodeKey);
  return {
    data: query.data,
    loading: query.isPending || query.isPlaceholderData,
    error: query.isError,
    onRetry: () => { void query.refetch(); },
    page: query.data?.page ?? page,
    pageSize,
    onPageChange: (nextPage: number, nextSize: number) => {
      setPagination({ scope, page: nextSize === pageSize ? nextPage : 1 });
      setPageSize(nextSize);
    },
  };
}
