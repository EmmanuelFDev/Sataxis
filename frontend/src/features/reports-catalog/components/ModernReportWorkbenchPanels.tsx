import { useEffect, type Dispatch, type SetStateAction } from 'react';
import { AlertTriangle } from 'lucide-react';
import { LabeledCheckbox } from '@/components/ui/checkbox';
import { Input } from '@/components/ui/input';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import FormLayout from '@/shared/ui/FormLayout/FormLayout';
import { MinimalAccordionSection } from '@/shared/ui/MinimalAccordion/MinimalAccordion';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { GroupButton, type GroupButtonOption } from '@/shared/ui/GroupButton';
import {
  reportExportFormatAdjustmentNotice,
  reportExportFormatOptions,
  resolveReportExportFormat,
} from '../reportExportCapacity';
import { buildReportFilterDefinitions } from '../reportCatalogModel';
import { ReportFilterInput } from './ReportFilterInput';
import { ReportTimeZoneField } from './ReportTimeZoneField';
import type { CustomReport, ReportColumn, ReportExportCapabilities, ReportTemplate } from '../reportsCatalogTypes';

interface ReportOutputConfigurationProps {
  columns: ReportColumn[];
  selectedColumns: string[];
  exportFormat: string;
  exportCapabilities: ReportExportCapabilities;
  onToggleColumn: (key: string) => void;
  onSelectAllColumns: () => void;
  onSelectRequiredColumns: () => void;
  onExportFormatChange: (format: string) => void;
}

function ReportOutputConfiguration({
  columns,
  selectedColumns,
  exportFormat,
  exportCapabilities,
  onToggleColumn,
  onSelectAllColumns,
  onSelectRequiredColumns,
  onExportFormatChange,
}: ReportOutputConfigurationProps) {
  const effectiveFormat = resolveReportExportFormat(exportCapabilities, exportFormat);
  const { notifyInformation } = useToastNotification();
  const formatOptions = reportExportFormatOptions(exportCapabilities);
  const allColumnsSelected = columns.length > 0 && columns.every(column => selectedColumns.includes(column.key));
  const selectionMode = allColumnsSelected ? 'all' : 'required';
  const selectionOptions: GroupButtonOption<'all' | 'required'>[] = [
    { value: 'required', label: 'Sólo obligatorias' },
    { value: 'all', label: 'Marcar todas' },
  ].filter(option => option.value !== selectionMode) as GroupButtonOption<'all' | 'required'>[];

  useEffect(() => {
    if (!effectiveFormat || effectiveFormat === exportFormat) return;
    onExportFormatChange(effectiveFormat);
    const notice = reportExportFormatAdjustmentNotice(exportCapabilities);
    if (notice) notifyInformation(
      notice.title,
      notice.subtitle,
      5000,
      'report-export-format-adjusted',
    );
  }, [effectiveFormat, exportCapabilities, exportFormat, notifyInformation, onExportFormatChange]);

  return (
    <FormLayout.Section
      title="Salida"
      description="Elegí las columnas visibles y el formato que usará la exportación."
    >
      <div className="flex flex-col gap-4">
        <FormLayout.AdaptiveGrid cols={3} minItemWidth={260}>
          <FormLayout.Item label="Formato de salida" htmlFor="report-output-format">
            <CustomSelect
              id="report-output-format"
              name="report-output-format"
              value={effectiveFormat}
              onChange={event => onExportFormatChange(event.target.value)}
              options={formatOptions}
              size="full"
            />
          </FormLayout.Item>
        </FormLayout.AdaptiveGrid>

        <div className="flex flex-wrap items-center justify-between gap-2">
          <span className="text-xs font-medium text-primary-color">Columnas del reporte</span>
          <GroupButton<'all' | 'required'>
            title={selectionMode === 'all' ? 'Marcar todas' : 'Sólo obligatorias'}
            options={selectionOptions}
            onSelect={mode => {
              if (mode === 'all') onSelectAllColumns();
              else onSelectRequiredColumns();
            }}
            variant="ghost"
            size="xs"
          />
        </div>

        <fieldset>
          <FormLayout.AdaptiveGrid cols={3} minItemWidth={240} gap="gap-3">
          {columns.map(column => (
            <LabeledCheckbox
              key={column.key}
              label={column.label}
              description={column.required ? 'Campo obligatorio' : undefined}
              checked={selectedColumns.includes(column.key)}
              disabled={column.required}
              labelClassName="text-primary-color leading-snug"
              onCheckedChange={() => onToggleColumn(column.key)}
            />
          ))}
          </FormLayout.AdaptiveGrid>
        </fieldset>
      </div>
    </FormLayout.Section>
  );
}

interface CommonCatalogProps extends ReportOutputConfigurationProps {
  selected: ReportTemplate;
  requestedContextLabel: string;
  showInternalCodes: boolean;
  filters: Record<string, string>;
  updateFilter: (name: string, value: string, displayLabel?: string) => void;
  locked: boolean;
}

export function ReportCatalogBuilder({
  selected,
  requestedContextLabel,
  showInternalCodes,
  columns,
  selectedColumns,
  exportFormat,
  exportCapabilities,
  filters,
  updateFilter,
  locked,
  onToggleColumn,
  onSelectAllColumns,
  onSelectRequiredColumns,
  onExportFormatChange,
}: CommonCatalogProps) {
  const filterDefinitions = buildReportFilterDefinitions(selected);
  const primaryFilters = filterDefinitions.filter(filter => filter.group !== 'additional');
  const additionalFilters = filterDefinitions.filter(filter => filter.group === 'additional');

  return (
    <div className="min-h-0 flex-1 overflow-y-auto p-4 sataxis-custom-scrollbar">
      <FormLayout>
        <div className="flex flex-wrap items-center gap-2">
          <div className="min-w-0 flex-1">
            <p className="truncate text-sm font-semibold text-primary-color">{selected.name}</p>
            <p className="mt-0.5 text-xs text-secondary-color">{selected.description}</p>
          </div>
          {requestedContextLabel && <span className="text-xs text-secondary-color">Contexto: {requestedContextLabel}</span>}
          {showInternalCodes && <span className="font-mono text-xs text-secondary-color">{selected.code}</span>}
        </div>
        <OperationalAlerts
          governedOperations={selected.governedOperation ? [selected.governedOperation] : []}
          pendingOperations={selected.pendingOperations}
        />
        {locked && (
          <div className="flex items-center gap-2.5 border-y border-amber-300 py-3 text-xs text-amber-800 dark:border-amber-800/40 dark:text-amber-300">
            <AlertTriangle className="size-4 shrink-0" />
            Esta definición tiene una operación gobernada pendiente y no admite nuevas ejecuciones.
          </div>
        )}
        <FormLayout.Section title="Filtros" description="Los cambios se aplican a la tabla al confirmar la configuración.">
          <FormLayout.AdaptiveGrid cols={3} minItemWidth={250}>
            {primaryFilters.map(filter => (
              <ReportFilterInput
                key={`${selected.code}-${filter.name}`}
                filter={filter}
                value={filters[filter.name] ?? ''}
                onChange={(value, displayLabel) => updateFilter(filter.name, value, displayLabel)}
              />
            ))}
            <ReportTimeZoneField filters={filters} onChange={updateFilter} />
          </FormLayout.AdaptiveGrid>
        </FormLayout.Section>
        {additionalFilters.length > 0 && (
          <MinimalAccordionSection title="Filtros avanzados por campo" hasDivider>
            <FormLayout.AdaptiveGrid cols={3} minItemWidth={250} className="pt-2">
              {additionalFilters.map(filter => (
                <ReportFilterInput
                  key={`${selected.code}-${filter.name}`}
                  filter={filter}
                  value={filters[filter.name] ?? ''}
                  onChange={(value, displayLabel) => updateFilter(filter.name, value, displayLabel)}
                />
              ))}
            </FormLayout.AdaptiveGrid>
          </MinimalAccordionSection>
        )}
        <ReportOutputConfiguration
          columns={columns}
          selectedColumns={selectedColumns}
          exportFormat={exportFormat}
          exportCapabilities={exportCapabilities}
          onToggleColumn={onToggleColumn}
          onSelectAllColumns={onSelectAllColumns}
          onSelectRequiredColumns={onSelectRequiredColumns}
          onExportFormatChange={onExportFormatChange}
        />
      </FormLayout>
    </div>
  );
}

interface CustomBuilderProps extends ReportOutputConfigurationProps {
  customDraft: CustomReport;
  setCustomDraft: Dispatch<SetStateAction<CustomReport>>;
  customSourceOptions: ReportTemplate[];
  setCustomSource: (sourceCode: string) => void;
  sourceForCustom: ReportTemplate;
  updateCustomFilter: (name: string, value: string) => void;
}

export function CustomReportBuilder({
  customDraft,
  setCustomDraft,
  customSourceOptions,
  setCustomSource,
  sourceForCustom,
  updateCustomFilter,
  columns,
  selectedColumns,
  exportFormat,
  exportCapabilities,
  onToggleColumn,
  onSelectAllColumns,
  onSelectRequiredColumns,
  onExportFormatChange,
}: CustomBuilderProps) {
  const filterDefinitions = buildReportFilterDefinitions(sourceForCustom);
  const primaryFilters = filterDefinitions.filter(filter => filter.group !== 'additional');
  const additionalFilters = filterDefinitions.filter(filter => filter.group === 'additional');

  return (
    <div className="min-h-0 flex-1 overflow-y-auto p-4 sataxis-custom-scrollbar">
      <FormLayout>
        <FormLayout.Section title="Definición" description="Configurá el origen y la identidad del reporte personalizado.">
          <FormLayout.AdaptiveGrid cols={2} minItemWidth={300}>
            <FormLayout.Item label="Nombre del reporte" htmlFor="custom-report-name" required>
              <Input id="custom-report-name" value={customDraft.name} onChange={event => setCustomDraft(current => ({ ...current, name: event.target.value }))} />
            </FormLayout.Item>
            <FormLayout.Item label="Origen de datos" htmlFor="custom-report-source" required>
              <CustomSelect
                id="custom-report-source"
                name="custom-report-source"
                value={customDraft.sourceCode}
                onChange={event => setCustomSource(event.target.value)}
                options={customSourceOptions.map(item => ({ value: item.code, label: `${item.category} · ${item.name}` }))}
              />
            </FormLayout.Item>
            <FormLayout.Item label="Descripción funcional" htmlFor="custom-report-description" className="col-span-full">
              <Input id="custom-report-description" value={customDraft.description} onChange={event => setCustomDraft(current => ({ ...current, description: event.target.value }))} />
            </FormLayout.Item>
          </FormLayout.AdaptiveGrid>
        </FormLayout.Section>
        <FormLayout.Section title="Filtros" description="Los parámetros se aplican sobre el origen seleccionado.">
          <FormLayout.AdaptiveGrid cols={3} minItemWidth={250}>
            {primaryFilters.map(filter => (
              <ReportFilterInput
                key={`${sourceForCustom.code}-${filter.name}`}
                filter={filter}
                value={customDraft.filters[filter.name] ?? ''}
                onChange={value => updateCustomFilter(filter.name, value)}
              />
            ))}
            <ReportTimeZoneField filters={customDraft.filters} onChange={updateCustomFilter} />
          </FormLayout.AdaptiveGrid>
        </FormLayout.Section>
        {additionalFilters.length > 0 && (
          <MinimalAccordionSection title="Filtros avanzados por campo" hasDivider>
            <FormLayout.AdaptiveGrid cols={3} minItemWidth={250} className="pt-2">
              {additionalFilters.map(filter => (
                <ReportFilterInput
                  key={`${sourceForCustom.code}-${filter.name}`}
                  filter={filter}
                  value={customDraft.filters[filter.name] ?? ''}
                  onChange={value => updateCustomFilter(filter.name, value)}
                />
              ))}
            </FormLayout.AdaptiveGrid>
          </MinimalAccordionSection>
        )}
        <ReportOutputConfiguration
          columns={columns}
          selectedColumns={selectedColumns}
          exportFormat={exportFormat}
          exportCapabilities={exportCapabilities}
          onToggleColumn={onToggleColumn}
          onSelectAllColumns={onSelectAllColumns}
          onSelectRequiredColumns={onSelectRequiredColumns}
          onExportFormatChange={onExportFormatChange}
        />
      </FormLayout>
    </div>
  );
}
