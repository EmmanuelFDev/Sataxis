import type { ReportFilter } from '../reportsCatalogTypes';
import { DatePicker } from '@/components/ui/DatePicker';
import { Input } from '@/components/ui/input';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import FormLayout from '@/shared/ui/FormLayout/FormLayout';
import { MultiSelectCombobox } from '@/shared/ui/MultiSelectCombobox';
import { isReportEntityFilterType, useReportEntityFilterCatalogs } from '../hooks/useReportEntityFilterCatalogs';
import { parseMultiSelectFilterValue } from '../reportCatalogModel';

interface ReportFilterInputProps {
  filter: ReportFilter;
  value: string;
  onChange: (value: string, displayLabel?: string) => void;
}

export function ReportFilterInput({ filter, value, onChange }: ReportFilterInputProps) {
  const entityCatalogs = useReportEntityFilterCatalogs([filter], { [filter.name]: value });
  if (isReportEntityFilterType(filter.type)) {
    const source = entityCatalogs.sourceFor(filter);
    const selectedOption = source.options.find(option => option.value === value);
    return (
      <FormLayout.Item label={filter.label}>
        <MultiSelectCombobox<string>
          title={filter.label}
          disabled={source.disabled}
          value={value ? [value] : []}
          selectedOptions={selectedOption ? [selectedOption] : (value ? [{ value, label: value }] : [])}
          options={[...source.options]}
          onChange={selectedValues => {
            const nextValue = selectedValues[0] ?? '';
            onChange(nextValue, source.options.find(option => option.value === nextValue)?.label);
          }}
          placeholder={filter.placeholder ?? source.searchPlaceholder}
          searchPlaceholder={source.searchPlaceholder}
          maxSelections={1}
          showSelectAll={false}
          remoteSearch
          search={source.searchValue}
          onSearchChange={source.onSearchChange}
          isLoading={source.isLoading}
          pagingMode="infinite"
          hasNextPage={source.hasNextPage}
          isFetchingNextPage={source.isFetchingNextPage}
          fetchNextPage={source.fetchNextPage}
        />
      </FormLayout.Item>
    );
  }
  if (filter.type === 'multi-select') {
    const selectedValues = parseMultiSelectFilterValue(value);
    const options = filter.options ?? [];
    return (
      <FormLayout.Item label={filter.label}>
        <MultiSelectCombobox<string>
          title={filter.label}
          value={selectedValues}
          selectedOptions={options.filter(option => selectedValues.includes(option.value))}
          options={options}
          onChange={next => onChange(next.length > 0 ? JSON.stringify(next) : '')}
          placeholder={filter.placeholder ?? `Seleccionar ${filter.label.toLocaleLowerCase('es-AR')}...`}
          searchPlaceholder={`Buscar ${filter.label.toLocaleLowerCase('es-AR')}...`}
          searchable={filter.buscador ?? true}
          showSelectAll
          showSelectedOnly
        />
      </FormLayout.Item>
    );
  }
  if (filter.type === 'select') {
    return (
      <FormLayout.Item label={filter.label} htmlFor={`report-filter-${filter.name}`}>
        <CustomSelect id={`report-filter-${filter.name}`} name={`report-filter-${filter.name}`} value={value} onChange={event => onChange(event.target.value)} options={filter.options ?? []} />
      </FormLayout.Item>
    );
  }
  if (filter.type === 'date') {
    const parsed = /^\d{4}-\d{2}-\d{2}$/.test(value) ? new Date(`${value}T00:00:00`) : undefined;
    return (
      <FormLayout.Item label={filter.label}>
        <DatePicker
          value={parsed && !Number.isNaN(parsed.getTime()) ? parsed : undefined}
          placeholder={filter.placeholder ?? 'Seleccionar fecha'}
          formatPattern="dd/MM/yyyy"
          onChange={date => onChange(date
            ? `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`
            : '')}
        />
      </FormLayout.Item>
    );
  }
  return (
    <FormLayout.Item label={filter.label} htmlFor={`report-filter-${filter.name}`}>
      <Input id={`report-filter-${filter.name}`} value={value} placeholder={filter.placeholder} onChange={event => onChange(event.target.value)} />
    </FormLayout.Item>
  );
}
