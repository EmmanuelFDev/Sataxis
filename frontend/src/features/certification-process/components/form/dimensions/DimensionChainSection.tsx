import type { EnterpriseLookupItem } from '@/features/catalog/enterpriseLookupModel';
import type { ScopeDimensionValue } from '@/features/catalog/EnterpriseLookupPicker';
import type { EntityId } from '@/shared/entityId';
import { EntityScopePicker } from '@/shared/ui/DisjointScopePicker';
import { EmptyState } from '@/shared/ui/EmptyState';
import { Switch } from '@/shared/ui/Switch';
import { ChipSelector } from '@/shared/ui/ChipSelector';
import { ArrowDown, ArrowUp, Layers, Plus, Trash2 } from 'lucide-react';
import type { ReactNode } from 'react';
import type {
  DimensionDefinition,
  OrganizationalDimensionState,
  TechnicalDimensionState,
} from '../../../certificationProcessModel';

export interface DimensionChainSectionProps {
  title: string;
  description: string;
  icon: ReactNode;
  includeAllActive: boolean;
  onIncludeAllActiveChange: (val: boolean) => void;
  includeAllLabel: string;
  includeAllDescription: string;
  dimensions: (OrganizationalDimensionState | TechnicalDimensionState)[];
  availableDefinitions: DimensionDefinition<string>[];
  onAdd: (type: string) => void;
  onRemove: (index: number) => void;
  onMove: (index: number, delta: number) => void;
  onIncludedChange: (index: number, values: EntityId[]) => void;
  onExcludedChange: (index: number, values: EntityId[]) => void;
  onIncludedItemsChange?: (index: number, items: EnterpriseLookupItem[]) => void;
  onExcludedItemsChange?: (index: number, items: EnterpriseLookupItem[]) => void;
  onDescendantsChange?: (index: number, val: boolean) => void;
  hasError?: boolean;
  disabled?: boolean;
}

/**
 * Componente modular para gestionar una cadena de dimensiones (organizativas o técnicas).
 * Reutilizable, atómico y desacoplado del estado del formulario.
 */
export function DimensionChainSection({
  title,
  description,
  icon,
  includeAllActive,
  onIncludeAllActiveChange,
  includeAllLabel,
  includeAllDescription,
  dimensions,
  availableDefinitions,
  onAdd,
  onRemove,
  onMove,
  onIncludedChange,
  onExcludedChange,
  onIncludedItemsChange,
  onExcludedItemsChange,
  onDescendantsChange,
  hasError = false,
  disabled = false,
}: DimensionChainSectionProps) {

  return (
    <div className="flex flex-col gap-4 p-4.5 rounded-xl bg-white ">
      {/* Cabecera de la sección */}
      <div className="flex items-center gap-2.5">
        <div className="p-2 rounded-lg bg-zinc-100  text-primary-color shrink-0">
          {icon}
        </div>
        <div className="flex flex-col">
          <h3 className="text-sm font-bold text-primary-color tracking-tight">{title}</h3>
          <p className="text-xs text-secondary-color">{description}</p>
        </div>
      </div>

      {/* Switch para inclusión total */}
      <div className="p-3 rounded-lg border border-soft bg-zinc-50/50 /30">
        <Switch
          size="sm"
          disabled={disabled}
          checked={includeAllActive}
          onCheckedChange={onIncludeAllActiveChange}
          label={includeAllLabel}
          description={includeAllDescription}
        />
      </div>

      {/* Botonera de adición de dimensiones disponibles */}
      <ChipSelector
        label="Agregar dimensiones a la intersección"
        labelVariant="eyebrow"
        size="sm"
        disabled={disabled}
        items={availableDefinitions.map((dim) => ({
          value: dim.type,
          label: dim.label,
          icon: <Plus className="size-3" />,
          disabled: dimensions.some((d) => d.type === dim.type),
        }))}
        onSelect={onAdd}
      />

      {/* Lista de dimensiones activas */}
      {dimensions.length === 0 ? (
        <div
          className="p-4 rounded-xl border border-soft bg-zinc-50/40 /40 flex flex-col gap-3.5 shadow-2xs"
        >
          <EmptyState
            size="sm"
            icon={<Layers className="size-8 stroke-1" />}
            title={
              includeAllActive
                ? 'Toda la población y catálogo activo está incluido'
                : 'Sin dimensiones configuradas'
            }
            description={
              includeAllActive
                ? 'Podés agregar dimensiones arriba únicamente si necesitás excluir elementos específicos.'
                : 'Seleccioná una dimensión arriba para agregarla a la intersección.'
            }
          />
        </div>
      ) : (
        <div className="flex flex-col gap-3">
          {dimensions.map((dim, idx) => {
            const definition =
              availableDefinitions.find((d) => d.type === dim.type) || availableDefinitions[0];

            const includedValues = dim.includedItems.map((i) => i.id);
            const excludedValues = dim.excludedItems.map((i) => i.id);
            const canExclude = includeAllActive || includedValues.length > 0
              || dimensions.slice(0, idx).some((previous) => previous.includedItems.length > 0);
            const previousDimensions: ScopeDimensionValue[] = dimensions
              .slice(0, idx)
              .filter((prevDim) => prevDim.includedItems.length > 0)
              .map((prevDim) => ({
                type: prevDim.type,
                ids: prevDim.includedItems.map((item) => item.id),
                includeDescendants:
                  'includeDescendants' in prevDim ? prevDim.includeDescendants : undefined,
              }));

            return (
              <div
                key={dim.key}
                className="p-4 rounded-xl border border-soft bg-zinc-50/40 /40 flex flex-col gap-3.5 shadow-2xs"
              >
                <div className="flex items-center justify-between border-b border-soft pb-2.5">
                  <div className="flex items-center gap-3">
                    <div className="size-6 rounded-full bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900 flex items-center justify-center text-xs font-bold shrink-0">
                      <span className="inline-flex items-center justify-center leading-none text-center select-none translate-y-[0.5px] tabular-nums">
                        {idx + 1}
                      </span>
                    </div>
                    <div className="flex items-center gap-2">
                      <span className="text-xs font-bold text-primary-color">
                        {definition?.label || dim.type}
                      </span>
                      <span className="text-[11px] text-secondary-color">
                        ({definition?.text || ''})
                      </span>
                    </div>
                  </div>

                  <div className="flex items-center gap-1">
                    <button
                      type="button"
                      disabled={disabled || idx === 0}
                      onClick={() => onMove(idx, -1)}
                      className="p-1 rounded text-secondary-color hover:text-primary-color border-none bg-transparent disabled:opacity-30 cursor-pointer"
                      title="Mover antes"
                    >
                      <ArrowUp className="size-3.5" />
                    </button>
                    <button
                      type="button"
                      disabled={disabled || idx === dimensions.length - 1}
                      onClick={() => onMove(idx, 1)}
                      className="p-1 rounded text-secondary-color hover:text-primary-color border-none bg-transparent disabled:opacity-30 cursor-pointer"
                      title="Mover después"
                    >
                      <ArrowDown className="size-3.5" />
                    </button>
                    <button
                      type="button"
                      disabled={disabled}
                      onClick={() => onRemove(idx)}
                      className="p-1 rounded text-rose-500 hover:bg-rose-50 dark:hover:bg-rose-950/30 border-none bg-transparent disabled:opacity-30 cursor-pointer"
                      title="Quitar dimensión"
                    >
                      <Trash2 className="size-3.5" />
                    </button>
                  </div>
                </div>

                <EntityScopePicker
                  dimensionType={dim.type}
                  previousDimensions={previousDimensions}
                  included={includedValues}
                  onIncludedChange={(vals) => onIncludedChange(idx, vals)}
                  excluded={excludedValues}
                  onExcludedChange={(vals) => onExcludedChange(idx, vals)}
                  onIncludedItemsChange={(items) => onIncludedItemsChange?.(idx, items)}
                  onExcludedItemsChange={(items) => onExcludedItemsChange?.(idx, items)}
                  currentIncludedItems={dim.includedItems}
                  currentExcludedItems={dim.excludedItems}
                  hideInclusion={includeAllActive}
                  allowExclusions={canExclude || excludedValues.length > 0}
                  disabled={disabled}
                  error={hasError && excludedValues.length > 0 && !canExclude}
                />

                {!includeAllActive &&
                  dim.type === 'OrganizationUnit' &&
                  onDescendantsChange && (
                    <div className="pt-1 border-t border-soft">
                      <Switch
                        size="sm"
                        disabled={disabled}
                        checked={'includeDescendants' in dim ? dim.includeDescendants : true}
                        onCheckedChange={(val) => onDescendantsChange(idx, val)}
                        label="Incluir Unidades Descendientes"
                        description="Aplica recursivamente a todas las dependencias jerárquicas"
                      />
                    </div>
                  )}
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}
