import { useState } from 'react';
import { useQuery, keepPreviousData } from '@tanstack/react-query';
import { z } from 'zod';
import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import { governedOperationDependencyRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { GOVERNED_OPERATION_FALLBACK_INTERVAL_MS } from '@/shared/governed-operations/governedOperationFallback';

const historySchema = z.object({ page: z.number(), pageSize: z.number(), total: z.number(), hasActiveWork: z.boolean(),
  representative: governedOperationSummarySchema.nullable(), items: z.array(governedOperationSummarySchema) });

export function usePersonMovementHistory(personId: EntityId, movementId: string) {
  const scope = `${personId}:${movementId}`;
  // La fila sólo necesita el representante. Las otras tareas se piden al abrir el menú.
  const initial = { scope, page: 1, pageSize: 1 };
  const [state, setState] = useState(initial);
  const value = state.scope === scope ? state : initial;
  const query = useQuery({
    ...DOMAIN_QUERIES.persons.organizationalAssignments,
    queryKey: DOMAIN_QUERIES.persons.keys.organizationalMovementHistory(personId, movementId, value.page, value.pageSize),
    queryFn: async ({ signal }) => historySchema.parse(await api.raw<z.input<typeof historySchema>>(
      `/api/persons/${encodeURIComponent(String(personId))}/organizationalmovements/${encodeURIComponent(movementId)}/history?page=${value.page}&pageSize=${value.pageSize}`, { signal })),
    gcTime: 0,
    placeholderData: (previous, previousQuery) => previousQuery?.queryKey[1] === String(personId)
      && previousQuery.queryKey[3] === movementId ? keepPreviousData(previous) : undefined,
    meta: governedOperationDependencyRefreshQueryMeta('PersonOrganizationalAssignment', 'Person'),
    refetchInterval: current => current.state.data?.hasActiveWork ? GOVERNED_OPERATION_FALLBACK_INTERVAL_MS : false,
    refetchIntervalInBackground: false,
  });
  return { query, open: () => { if (value.pageSize === 1) setState({ scope, page: 1, pageSize: 20 }); },
    changePage: (page: number, pageSize: number) => setState({ scope, page, pageSize }),
  };
}
