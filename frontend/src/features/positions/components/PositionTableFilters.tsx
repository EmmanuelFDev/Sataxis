import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import { TableFilters, type TableFilterDefinition, type TableFilterOption } from '@/shared/ui/TableFilters';
import { useLaborRoleInfiniteQuery } from '@/features/labor-roles';
import { useOrganizationUnitInfiniteQuery } from '@/features/organization-units';
import { BriefcaseBusiness, Building2 } from 'lucide-react';
import { useMemo, useState } from 'react';

interface PositionTableFiltersProps {
  laborRoleId: string;
  organizationUnitId: string;
  onLaborRoleChange: (value: string) => void;
  onOrganizationUnitChange: (value: string) => void;
}

function withSelectedOption(
  selected: TableFilterOption | null,
  options: readonly TableFilterOption[],
): TableFilterOption[] {
  if (!selected || options.some(option => option.value === selected.value)) return [...options];
  return [selected, ...options];
}

export function PositionTableFilters({
  laborRoleId,
  organizationUnitId,
  onLaborRoleChange,
  onOrganizationUnitChange,
}: PositionTableFiltersProps) {
  const [openCatalog, setOpenCatalog] = useState<'labor-role' | 'organization-unit' | null>(null);
  const [laborRoleSearch, setLaborRoleSearch] = useState('');
  const [organizationUnitSearch, setOrganizationUnitSearch] = useState('');
  const [selectedLaborRole, setSelectedLaborRole] = useState<TableFilterOption | null>(null);
  const [selectedOrganizationUnit, setSelectedOrganizationUnit] = useState<TableFilterOption | null>(null);
  const debouncedLaborRoleSearch = useDebouncedValue(laborRoleSearch, 300);
  const debouncedOrganizationUnitSearch = useDebouncedValue(organizationUnitSearch, 300);

  const laborRoles = useLaborRoleInfiniteQuery({
    search: debouncedLaborRoleSearch,
    pageSize: 20,
    enabled: openCatalog === 'labor-role',
  });
  const organizationUnits = useOrganizationUnitInfiniteQuery({
    search: debouncedOrganizationUnitSearch,
    pageSize: 20,
    enabled: openCatalog === 'organization-unit',
  });

  const laborRoleOptions = useMemo(
    () => withSelectedOption(selectedLaborRole, laborRoles.items),
    [laborRoles.items, selectedLaborRole],
  );
  const organizationUnitOptions = useMemo(
    () => withSelectedOption(selectedOrganizationUnit, organizationUnits.items),
    [organizationUnits.items, selectedOrganizationUnit],
  );

  const filters = useMemo<TableFilterDefinition[]>(() => [
    {
      kind: 'single-select',
      id: 'labor-role',
      label: 'Rol laboral',
      icon: <BriefcaseBusiness />,
      value: laborRoleId,
      emptyValue: '',
      showEmptyOption: true,
      options: laborRoleOptions,
      onValueChange: value => {
        setSelectedLaborRole(value
          ? laborRoleOptions.find(option => option.value === value) ?? null
          : null);
        onLaborRoleChange(value);
      },
      buscador: true,
      searchValue: laborRoleSearch,
      onSearchChange: setLaborRoleSearch,
      searchPlaceholder: 'Buscar rol laboral...',
      isLoading: laborRoles.isLoading,
      hasNextPage: laborRoles.hasNextPage,
      isFetchingNextPage: laborRoles.isFetchingNextPage,
      fetchNextPage: laborRoles.fetchNextPage,
      onOpenChange: open => setOpenCatalog(current => open ? 'labor-role' : current === 'labor-role' ? null : current),
    },
    {
      kind: 'single-select',
      id: 'organization-unit',
      label: 'Unidad organizativa',
      icon: <Building2 />,
      value: organizationUnitId,
      emptyValue: '',
      showEmptyOption: true,
      options: organizationUnitOptions,
      onValueChange: value => {
        setSelectedOrganizationUnit(value
          ? organizationUnitOptions.find(option => option.value === value) ?? null
          : null);
        onOrganizationUnitChange(value);
      },
      buscador: true,
      searchValue: organizationUnitSearch,
      onSearchChange: setOrganizationUnitSearch,
      searchPlaceholder: 'Buscar unidad organizativa...',
      isLoading: organizationUnits.isLoading,
      hasNextPage: organizationUnits.hasNextPage,
      isFetchingNextPage: organizationUnits.isFetchingNextPage,
      fetchNextPage: organizationUnits.fetchNextPage,
      onOpenChange: open => setOpenCatalog(current => open ? 'organization-unit' : current === 'organization-unit' ? null : current),
    },
  ], [
    laborRoleId,
    laborRoleOptions,
    laborRoleSearch,
    laborRoles.fetchNextPage,
    laborRoles.hasNextPage,
    laborRoles.isFetchingNextPage,
    laborRoles.isLoading,
    onLaborRoleChange,
    onOrganizationUnitChange,
    organizationUnitId,
    organizationUnitOptions,
    organizationUnitSearch,
    organizationUnits.fetchNextPage,
    organizationUnits.hasNextPage,
    organizationUnits.isFetchingNextPage,
    organizationUnits.isLoading,
  ]);

  return <TableFilters filters={filters} />;
}
