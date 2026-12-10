import { useMemo, type ReactNode } from 'react';
import { useQueries } from '@tanstack/react-query';
import { BarsArrowDownIcon } from '@heroicons/react/24/outline';
import {
  AppWindow,
  BriefcaseBusiness,
  Building2,
  CalendarDays,
  CheckCircle2,
  Cpu,
  KeyRound,
  Lock,
  Network,
  Search,
  Server,
  ShieldAlert,
  ShieldCheck,
  User,
  UserX,
  Warehouse,
} from 'lucide-react';
import { TableFilters } from '@/shared/ui/TableFilters/TableFilters';
import type { TableFilterDefinition } from '@/shared/ui/TableFilters/tableFilterTypes';
import type { ReportFilter } from '../reportsCatalogTypes';
import { createCriticalityTableFilter } from '@/shared/ui/TableFilters/criticalityTableFilter';
import { isReportEntityFilterType, useReportEntityFilterCatalogs } from '../hooks/useReportEntityFilterCatalogs';
import { reportPeriodPresets } from '../reportPeriodPresets';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { getReportFilterOptions } from '../api/reportsCatalogRepository';
import { parseMultiSelectFilterValue } from '../reportCatalogModel';

function resolveFilterIcon(filter: ReportFilter): ReactNode {
  const norm = filter.name.replace(/^column_/, '').toLowerCase();
  // Los campos de texto son búsquedas libres, no selectores de entidades.
  // No deben sugerir un catálogo inexistente mediante un icono semántico.
  if (filter.type === 'text') return undefined;
  if (filter.type === 'application' || norm === 'aplicacion' || norm === 'applicationid') return <AppWindow className="size-4" />;
  if (filter.type === 'person' || filter.type === 'sys-user' || norm === 'persona' || norm === 'identidad') return <User className="size-4" />;
  if (filter.type === 'organization-unit' || filter.type === 'organization-unit-type') return <Network className="size-4" />;
  if (filter.type === 'position' || filter.type === 'labor-role') return <BriefcaseBusiness className="size-4" />;
  if (filter.type === 'company') return <Building2 className="size-4" />;
  if (filter.type === 'cost-center') return <Warehouse className="size-4" />;
  if (filter.type === 'date' || norm.includes('fecha') || norm === 'ultimo_login' || norm === 'vence' || norm === 'detectado') return <CalendarDays className="size-4" />;
  if (norm === 'privilegiada') return <ShieldAlert className="size-4" />;
  if (norm === 'tecnica') return <Cpu className="size-4" />;
  if (norm === 'huerfana') return <UserX className="size-4" />;
  if (filter.type === 'account' || norm === 'cuenta') return <KeyRound className="size-4" />;
  if (filter.type === 'connector') return <Server className="size-4" />;
  if (norm === 'plataforma_tecnica' || norm === 'plataforma') return <Server className="size-4" />;
  if (norm === 'roles' || norm === 'roles_reales') return <ShieldCheck className="size-4" />;
  if (norm === 'permisos' || norm === 'permisos_reales') return <Lock className="size-4" />;
  if (norm === 'resultado' || norm === 'estado' || norm === 'estado_laboral') return <CheckCircle2 className="size-4" />;
  if (filter.type === 'select' || filter.type === 'multi-select') return <BarsArrowDownIcon className="size-4" />;
  return <Search className="size-4" />;
}

interface ReportTableFiltersProps {
  reportCode: string;
  definitions: ReportFilter[];
  values: Record<string, string>;
  disabled?: boolean;
  excludedNames?: readonly string[];
  onChange: (name: string, value: string, displayLabel?: string) => void;
  onDateRangeChange: (from: string, to: string) => void;
}

export function ReportTableFilters({ reportCode, definitions, values, disabled = false, excludedNames = [], onChange, onDateRangeChange }: ReportTableFiltersProps) {
  const entityCatalogs = useReportEntityFilterCatalogs(definitions, values);
  const remoteOptionDefinitions = useMemo(
    () => definitions.filter(definition => definition.type === 'select' && definition.optionsSource === 'backend'),
    [definitions],
  );
  const remoteOptionQueries = useQueries({
    queries: remoteOptionDefinitions.map(definition => ({
      ...DOMAIN_QUERIES.reportDefinitions.list,
      queryKey: DOMAIN_QUERIES.reportDefinitions.keys.filterOptions(reportCode, definition.name),
      queryFn: ({ signal }: { signal: AbortSignal }) => getReportFilterOptions(reportCode, definition.name, signal),
      enabled: Boolean(reportCode),
    })),
  });
  const remoteOptionCatalogs = useMemo(() => new Map(remoteOptionDefinitions.map((definition, index) => [
    definition.name,
    {
      options: [
        { value: '', label: `Todas las opciones de ${definition.label.toLocaleLowerCase('es-AR')}` },
        ...(remoteOptionQueries[index]?.data ?? []),
      ],
      isLoading: remoteOptionQueries[index]?.isLoading ?? false,
    },
  ])), [remoteOptionDefinitions, remoteOptionQueries]);

  const filters = useMemo<TableFilterDefinition[]>(() => {
    const result: TableFilterDefinition[] = [];
    const dateFrom = definitions.find(filter => filter.name === 'dateFrom');
    const dateTo = definitions.find(filter => filter.name === 'dateTo');
    if (dateFrom || dateTo) result.push({
      id: 'report-period', kind: 'date-range', label: 'Período', disabled,
      value: { from: values.dateFrom ?? '', to: values.dateTo ?? '' },
      presets: reportPeriodPresets(), customLabel: 'Personalizado',
      onValueChange: range => onDateRangeChange(range.from, range.to),
    });
    for (const definition of definitions) {
      if (definition.name === 'dateFrom' || definition.name === 'dateTo') continue;
      if (excludedNames.includes(definition.name)) continue;
      const filterIcon = resolveFilterIcon(definition);
      if (definition.valueDomain === 'Criticality') {
        result.push({
          ...createCriticalityTableFilter({
            id: definition.name,
            value: values[definition.name] || 'all',
            onValueChange: value => onChange(definition.name, value === 'all' ? '' : value),
          }),
          disabled,
          group: definition.group,
          section: definition.section,
        });
      } else if (isReportEntityFilterType(definition.type)) {
        const source = entityCatalogs.sourceFor(definition);
        result.push({
          id: definition.name, kind: 'single-select', label: definition.label, icon: filterIcon, disabled: disabled || source.disabled,
          group: definition.group,
          section: definition.section,
          isLoading: source.isLoading,
          value: values[definition.name] ?? '', emptyValue: '', options: source.options,
          buscador: true, searchValue: source.searchValue, onSearchChange: source.onSearchChange,
          searchPlaceholder: source.searchPlaceholder,
          hasNextPage: source.hasNextPage,
          isFetchingNextPage: source.isFetchingNextPage,
          fetchNextPage: source.fetchNextPage,
          onValueChange: value => onChange(
            definition.name,
            value,
            source.options.find(option => option.value === value)?.label,
          ),
        });
      } else if (definition.type === 'date') {
        const rawDateVal = values[definition.name] ?? '';
        let dateVal = { from: '', to: '' };
        if (rawDateVal.includes('..')) {
          const [f, t] = rawDateVal.split('..');
          dateVal = { from: f ?? '', to: t ?? '' };
        } else if (rawDateVal) {
          dateVal = { from: rawDateVal, to: rawDateVal };
        }
        result.push({
          id: definition.name, kind: 'date-range', label: definition.label, icon: filterIcon, disabled,
          group: definition.group,
          section: definition.section,
          value: dateVal,
          onValueChange: range => {
            const val = range.from === range.to
              ? (range.from || '')
              : `${range.from}..${range.to}`;
            onChange(definition.name, val);
          },
        });
      } else if (definition.type === 'multi-select') {
        const options = definition.options ?? [];
        result.push({
          id: definition.name,
          kind: 'multi-select',
          label: definition.label,
          icon: filterIcon,
          disabled,
          group: definition.group,
          section: definition.section,
          values: parseMultiSelectFilterValue(values[definition.name] ?? ''),
          options,
          buscador: definition.buscador ?? options.length > 4,
          searchPlaceholder: `Buscar ${definition.label.toLocaleLowerCase('es-AR')}...`,
          onValuesChange: selectedValues => onChange(
            definition.name,
            selectedValues.length > 0 ? JSON.stringify(selectedValues) : '',
            selectedValues
              .map(value => options.find(option => option.value === value)?.label ?? value)
              .join(', '),
          ),
        });
      } else if (definition.type === 'select') {
        const remoteCatalog = remoteOptionCatalogs.get(definition.name);
        const options = remoteCatalog?.options ?? definition.options ?? [];
        const hasManyOptions = options.length > 4;
        const searchable = definition.buscador ?? hasManyOptions;
        result.push({
          id: definition.name,
          kind: 'single-select',
          label: definition.label,
          icon: filterIcon,
          disabled,
          group: definition.group,
          section: definition.section,
          isLoading: remoteCatalog?.isLoading,
          value: values[definition.name] ?? '',
          emptyValue: '',
          options,
          buscador: searchable,
          searchPlaceholder: `Buscar ${definition.label.toLocaleLowerCase('es-AR')}...`,
          onValueChange: value => onChange(
            definition.name,
            value,
            options.find(option => option.value === value)?.label,
          ),
        });
      } else {
        result.push({
          id: definition.name, kind: 'text', label: definition.label, icon: filterIcon, disabled,
          group: definition.group,
          section: definition.section,
          value: values[definition.name] ?? '', placeholder: definition.placeholder,
          onValueChange: value => onChange(definition.name, value),
        });
      }
    }
    return result;
  }, [definitions, disabled, entityCatalogs, excludedNames, onChange, onDateRangeChange, remoteOptionCatalogs, values]);

  if (filters.length === 0) return null;

  return <TableFilters filters={filters} label="Filtrar" className="px-0.5" />;
}
