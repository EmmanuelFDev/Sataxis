import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { workerOperationsApi, type WorkerCommandQueryParams } from '../api/workerOperationsApi';
import type { PagedResultDto, WorkerControlCommandDto } from '../api/workerOperations.dto';

const queries = DOMAIN_QUERIES.workerControlCommands;

export function useWorkerCommandsQuery(
  params: WorkerCommandQueryParams = {},
  options: { refetchInterval?: number } = {}
) {
  const page = params.page ?? 1;
  const pageSize = params.pageSize ?? 20;
  const search = params.search ?? '';
  const status = params.status ?? '';
  const commandType = params.commandType ?? '';
  const sortBy = params.sortBy ?? '';
  const sortDir = params.sortDir ?? 'asc';

  return useQuery<PagedResultDto<WorkerControlCommandDto>>({
    queryKey: [
      ...queries.keys.table,
      page,
      pageSize,
      { field: sortBy, direction: sortDir },
      search,
      status,
      commandType,
    ],
    queryFn: ({ signal }) =>
      workerOperationsApi.listCommands({
        page,
        pageSize,
        search,
        status,
        commandType,
        sortBy,
        sortDir,
      }, signal),
    ...queries.table,
    refetchInterval: options.refetchInterval ?? 30_000,
  });
}
