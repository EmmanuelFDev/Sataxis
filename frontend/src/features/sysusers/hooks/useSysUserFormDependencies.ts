import { useMemo, useRef } from 'react';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { getSysUserPerson, getSystemPasswordPolicy } from '../api/sysUsersRepository';
import { personLookupLabel } from '../domain/sysUserPresentation';
import type { SysUser, SysUserFormDependencies } from '../domain/sysUserTypes';

export function useSysUserFormDependencies(item?: SysUser | null) {
  const personId = item?.personId;
  const initialLoad = useRef({ id: item?.id, ready: !personId });
  if (initialLoad.current.id !== item?.id) initialLoad.current = { id: item?.id, ready: !personId };
  const person = useQuery({
    queryKey: [...DOMAIN_QUERIES.sysUsers.keys.item(item?.id ?? 'new'), 'person', personId ?? null],
    queryFn: ({ signal }) => getSysUserPerson(personId!, signal),
    enabled: Boolean(personId),
    meta: queryErrorNotification('No se pudo actualizar la Identidad del Usuario.', 'sys-user-person'),
  });
  const passwordPolicy = useQuery({
    queryKey: [...DOMAIN_QUERIES.sysUsers.keys.domain, 'password-policy'],
    queryFn: ({ signal }) => getSystemPasswordPolicy(signal),
    staleTime: Infinity,
    meta: queryErrorNotification('No se pudo cargar la política de contraseñas.', 'sys-user-password-policy'),
  });
  if (!personId || person.data?.id === personId) initialLoad.current.ready = true;
  const data = useMemo<SysUserFormDependencies | undefined>(() => passwordPolicy.data ? ({
    groups: item?.assignedGroups ?? [],
    roles: (item?.assignedRoles ?? []).map(role => ({ ...role, description: '', roleIsActive: role.isActive, assigned: true })),
    groupsVersion: item?.sysGroupCollectionVersion ?? null,
    rolesVersion: item?.sysRoleCollectionVersion ?? null,
    selectedPersonLabel: person.data ? personLookupLabel(person.data) : '',
    selectedPerson: person.data ?? null,
    passwordPolicy: passwordPolicy.data,
  }) : undefined, [item, passwordPolicy.data, person.data]);
  // Una nueva Persona recibida por refresco no puede desmontar el editor abierto.
  const personFailed = !initialLoad.current.ready && person.isError && !person.data;
  return {
    ...person,
    data: personFailed || passwordPolicy.isError ? undefined : data,
    isLoading: (!initialLoad.current.ready && Boolean(personId) && person.isLoading) || passwordPolicy.isLoading,
    isFetching: person.isFetching || passwordPolicy.isFetching,
    isError: person.isError || passwordPolicy.isError,
    isSuccess: person.isSuccess && passwordPolicy.isSuccess,
  };
}
