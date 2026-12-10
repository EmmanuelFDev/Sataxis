import { useEffect, useMemo } from 'react';
import { AppWindow, Boxes, UserRound } from 'lucide-react';
import { useBusinessApplicationSelectCatalog } from '@/features/business-applications/hooks/useBusinessApplicationSelectCatalog';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import {
  createCriticalityTableFilter,
  TableFilters,
  type TableFilterDefinition,
  type TableFilterOption,
} from '@/shared/ui/TableFilters';
import {
  FINDING_CATEGORY_LABELS,
  FINDING_CATEGORY_ORDER,
  type CertificationFindingCategory,
  type CertificationFindingCriticalityFilter,
  type CertificationFindingFilters,
  type CertificationFindingStatusFilter,
} from '../domain/certificationFindings';

export function CertificationRunFindingFilters({
  filters,
  persons,
  onChange,
}: {
  filters: CertificationFindingFilters;
  persons: readonly { id: string; name: string; employeeNumber: string }[];
  onChange: <Key extends keyof CertificationFindingFilters>(
    key: Key,
    value: CertificationFindingFilters[Key],
  ) => void;
}) {
  const canReadApplications = useResourcePermission('BusinessApplication.Read');
  const applicationId = filters.application === 'all' ? '' : filters.application;
  const applications = useBusinessApplicationSelectCatalog(applicationId);
  useEffect(() => {
    if (!canReadApplications && applicationId) onChange('application', 'all');
  }, [applicationId, canReadApplications, onChange]);
  const typeOptions = useMemo<TableFilterOption[]>(() => [
    { value: 'all', label: 'Todos los tipos' },
    ...FINDING_CATEGORY_ORDER
      .map(category => ({
        value: category,
        label: FINDING_CATEGORY_LABELS[category],
      })),
  ], []);

  const applicationOptions = useMemo<TableFilterOption[]>(() => [
    { value: 'all', label: 'Todas las aplicaciones' },
    ...applications.options.map(option => ({ value: option.value, label: option.label })),
  ], [applications.options]);

  const statusGroup = {
    id: 'finding-status',
    value: filters.status,
    maxVisible: 3,
    onChange: (value: string) => {
      if (value === 'all' || value === 'open' || value === 'closed') {
        onChange('status', value as CertificationFindingStatusFilter);
      }
    },
    options: [
      { label: 'Todos', value: 'all' },
      { label: 'Abiertos', value: 'open' },
      { label: 'Cerrados', value: 'closed' },
    ],
  } as const;

  const advancedFilters = useMemo<TableFilterDefinition[]>(() => [
    {
      kind: 'single-select',
      id: 'finding-type',
      label: 'Tipo',
      icon: <Boxes />,
      value: filters.category,
      emptyValue: 'all',
      options: typeOptions,
      onValueChange: value => onChange('category', value as 'all' | CertificationFindingCategory),
    },
    createCriticalityTableFilter({
      id: 'finding-criticality',
      value: filters.criticality,
      onValueChange: value => onChange('criticality', value as CertificationFindingCriticalityFilter),
    }),
    {
      kind: 'single-select',
      id: 'finding-person',
      label: 'Identidad',
      icon: <UserRound />,
      value: filters.person,
      emptyValue: 'all',
      options: [
        { value: 'all', label: 'Todas las Identidades' },
        ...persons.map(person => ({
          value: person.id,
          label: person.name,
          description: person.employeeNumber || undefined,
        })),
      ],
      buscador: true,
      searchPlaceholder: 'Buscar Identidad...',
      onValueChange: value => onChange('person', value),
    },
    ...(canReadApplications ? [{
      kind: 'single-select' as const,
      id: 'finding-application',
      label: 'Aplicación',
      icon: <AppWindow />,
      value: filters.application,
      emptyValue: 'all',
      options: applicationOptions,
      buscador: true,
      searchValue: applications.search,
      onSearchChange: applications.setSearch,
      searchPlaceholder: 'Buscar aplicación...',
      isLoading: applications.isLoading || applications.isDebouncing,
      hasNextPage: applications.hasNextPage,
      isFetchingNextPage: applications.isFetchingNextPage,
      fetchNextPage: applications.fetchNextPage,
      onValueChange: (value: string) => onChange('application', value),
    }] : []),
  ], [applicationOptions, applications, canReadApplications, filters, onChange, persons, typeOptions]);

  return (
    <div data-testid="certification-finding-filters" className="flex min-w-max flex-nowrap items-center gap-2">
      <PillGroup groups={statusGroup} wrap={false} />
      <TableFilters filters={advancedFilters} />
    </div>
  );
}
