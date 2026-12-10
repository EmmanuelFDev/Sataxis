import { useEffect, useState } from 'react';
import { useInfiniteQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { SelectItem } from '@/components/ui/select';
import { EmptyEntityCreateLink } from '@/shared/navigation/EmptyEntityCreateLink';
import {
  InfiniteSelectRoot, InfiniteSelectTrigger, InfiniteSelectPortal,
  InfiniteSelectMenu, InfiniteScrollListBox,
} from '@/components/ui/selects/InfiniteSelect';

type UserOption = { id: string; username: string; personName?: string | null; eligible: boolean };
type UserOptions = { users: { items: UserOption[]; page: number; pageSize: number; total: number }; selected?: UserOption };

export function LogicalAccountRecipientUserSelect({ value, onChange, label, id, currentLabel, allowUnassigned, disabled }: {
  value: string;
  onChange: (id: string, selectedLabel?: string) => void;
  label: string;
  id?: string;
  currentLabel?: string | null;
  allowUnassigned?: boolean;
  disabled?: boolean;
}) {
  const [open, setOpen] = useState(false);
  const [search, setSearch] = useState('');
  const [term, setTerm] = useState('');
  useEffect(() => {
    const timeout = setTimeout(() => setTerm(search.trim()), 250);
    return () => clearTimeout(timeout);
  }, [search]);
  const query = useInfiniteQuery({
    queryKey: [...DOMAIN_QUERIES.accessDeviations.keys.select, 'recipient-users', term, value],
    initialPageParam: 1,
    enabled: open || !!value,
    queryFn: ({ pageParam, signal }) => {
      const params = new URLSearchParams({ page: String(pageParam), search: term });
      if (value) params.set('selectedUserId', value);
      return api.raw<UserOptions>(`/api/accessdeviations/recipientusers?${params}`, { signal });
    },
    getNextPageParam: ({ users }) => users.page * users.pageSize < users.total ? users.page + 1 : undefined,
  });
  const options = query.data?.pages.flatMap(page => page.users.items) ?? [];
  const selected = options.find(option => option.id === value) ?? query.data?.pages[0]?.selected;
  const selectedLabel = selected ? [selected.username, selected.personName, !selected.eligible && 'No habilitado'].filter(Boolean).join(' · ')
    : value ? currentLabel || (query.isSuccess ? 'Usuario no disponible' : 'Cargando Usuario…')
      : allowUnassigned ? 'Sin asignar' : undefined;
  return <InfiniteSelectRoot value={value || (allowUnassigned ? 'none' : '')}
    selectedLabel={selectedLabel} onValueChange={nextId => {
      if (nextId === 'none') { onChange('', undefined); return; }
      const picked = options.find(option => option.id === nextId);
      const pickedLabel = picked ? [picked.username, picked.personName].filter(Boolean).join(' · ') : undefined;
      onChange(nextId, pickedLabel);
    }}
    open={open} onOpenChange={next => { setOpen(next); if (next && query.isSuccess) void query.refetch(); }}
    disabled={disabled} searchTerm={search} setSearchTerm={setSearch}
    isLoading={query.isFetching && !query.data} isFetchingNextPage={query.isFetchingNextPage}
    hasNextPage={query.hasNextPage} fetchNextPage={() => { void query.fetchNextPage(); }}>
    <InfiniteSelectTrigger id={id} aria-label={label} placeholder={allowUnassigned ? 'Sin asignar' : 'Seleccionar Usuario'} />
    {open && <InfiniteSelectPortal>
      <InfiniteSelectMenu searchPlaceholder="Buscar por usuario o Persona">
        <InfiniteScrollListBox>
          {allowUnassigned && <SelectItem value="none">Sin asignar</SelectItem>}
          {options.map(option => <SelectItem key={option.id} value={option.id}>
            {option.username}{option.personName && ` · ${option.personName}`}
          </SelectItem>)}
          {query.isError && <p role="alert" className="p-2 text-sm text-secondary-color">No se pudieron consultar los Usuarios. Vuelva a abrir el selector.</p>}
          {query.isSuccess && options.length === 0 && (
            <div className="flex flex-wrap items-center justify-center gap-x-1.5 gap-y-1 p-2 text-xs text-secondary-color">
              <span>{term ? 'No hay Usuarios habilitados para esta búsqueda.' : 'No hay Usuarios habilitados.'}</span>
              {!term && !disabled && (
                <>
                  <span aria-hidden="true" className="opacity-50">·</span>
                  <EmptyEntityCreateLink action="sysUser" shortLabel />
                </>
              )}
            </div>
          )}
        </InfiniteScrollListBox>
      </InfiniteSelectMenu>
    </InfiniteSelectPortal>}
  </InfiniteSelectRoot>;
}
