import { Building2, Layers, Server } from 'lucide-react';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import {
  organizationalDimensions,
  technicalDimensions,
  type ScopeSide,
} from '../../../certificationProcessModel';
import {
  certificationScopeOrientations,
  type CertificationScopeOrientation,
} from '../../../certificationScopeDefinition';
import type { EnterpriseLookupItem } from '@/features/catalog/enterpriseLookupModel';
import type { CertificationFormState } from '../../../domain/certificationDraftMapper';
import { DimensionChainSection } from '../dimensions/DimensionChainSection';

export interface DimensionsStepProps {
  formState: CertificationFormState;
  formErrors?: Record<string, boolean>;
  onOrientationChange: (orientation: CertificationScopeOrientation) => void;
  onOrganizationalAllChange: (all: boolean) => void;
  onTechnicalAllChange: (all: boolean) => void;
  onAddDimension: (side: ScopeSide, type?: string) => void;
  onRemoveDimension: (side: ScopeSide, index: number) => void;
  onMoveDimension: (side: ScopeSide, index: number, delta: number) => void;
  onDimensionItemsChange: (
    side: ScopeSide,
    index: number,
    kind: 'included' | 'excluded',
    items: EnterpriseLookupItem[]
  ) => void;
  onDescendantsChange: (index: number, includeDescendants: boolean) => void;
  disabled?: boolean;
}

/**
 * Paso 2 del Wizard: Definición de Dimensiones de Alcance y Frontera Técnica.
 */
export function DimensionsStep({
  formState,
  formErrors,
  disabled = false,
  onOrientationChange,
  onOrganizationalAllChange,
  onTechnicalAllChange,
  onAddDimension,
  onRemoveDimension,
  onMoveDimension,
  onDimensionItemsChange,
  onDescendantsChange,
}: DimensionsStepProps) {
  const isOrgFirst =
    formState.orientation === certificationScopeOrientations.organizationalToTechnical;

  return (
    <div className="flex flex-col gap-6">
      {/* Selector de Enfoque de la Evaluación */}
      <div className="p-4 rounded-xl border border-soft bg-white  flex flex-col md:flex-row md:items-center justify-between gap-4 shadow-2xs">
        <div className="flex items-center gap-2.5">
          <div className="p-2 rounded-lg bg-zinc-100  text-primary-color shrink-0">
            <Layers className="size-4 text-primary-color" />
          </div>
          <div className="flex flex-col">
            <span className="text-xs font-bold text-primary-color">
              Enfoque de la Auditoría
            </span>
            <span className="text-[11px] text-secondary-color">
              Elegí si la revisión inicia seleccionando a los colaboradores o seleccionando los sistemas y aplicaciones.
            </span>
          </div>
        </div>

        <div className="w-full md:w-auto md:min-w-[340px]">
          <CustomSelect
            name="orientation"
            size="full"
            disabled={disabled}
            value={formState.orientation}
            options={[
              {
                value: certificationScopeOrientations.organizationalToTechnical,
                label: 'Centrado en Identidades (Identidades → Sistemas)',
              },
              {
                value: certificationScopeOrientations.technicalToOrganizational,
                label: 'Centrado en Sistemas (Sistemas → Identidades)',
              },
            ]}
            onChange={(e) =>
              onOrientationChange(e.target.value as CertificationScopeOrientation)
            }
          />
        </div>
      </div>

      {/* Cadena 1: Origen */}
      {isOrgFirst ? (
        <DimensionChainSection
          title="1. Población de Identidades"
          description="Seleccioná qué colaboradores o sectores auditar según empresa, unidad, puesto, rol o legajo individual."
          icon={<Building2 className="size-4 text-primary-color" />}
          includeAllActive={formState.organizationalAll}
          onIncludeAllActiveChange={onOrganizationalAllChange}
          includeAllLabel="Incluir todas las Identidades activas"
          includeAllDescription="Evalúa a toda la nómina activa sin requerir filtros específicos."
          hasError={Boolean(formErrors?.organizational)}
          disabled={disabled}
          dimensions={formState.organizationalDimensions}
          availableDefinitions={organizationalDimensions}
          onAdd={(type) => onAddDimension('organizational', type)}
          onRemove={(idx) => onRemoveDimension('organizational', idx)}
          onMove={(idx, delta) => onMoveDimension('organizational', idx, delta)}
          onIncludedChange={() => { }}
          onExcludedChange={() => { }}
          onIncludedItemsChange={(idx, items) =>
            onDimensionItemsChange('organizational', idx, 'included', items)
          }
          onExcludedItemsChange={(idx, items) =>
            onDimensionItemsChange('organizational', idx, 'excluded', items)
          }
          onDescendantsChange={onDescendantsChange}
        />
      ) : (
        <DimensionChainSection
          title="1. Frontera de Sistemas"
          description="Seleccioná qué plataformas técnicas, aplicaciones, roles o permisos se van a auditar."
          icon={<Server className="size-4 text-primary-color" />}
          includeAllActive={formState.technicalAll}
          onIncludeAllActiveChange={onTechnicalAllChange}
          includeAllLabel="Incluir todo el catálogo técnico activo"
          includeAllDescription="Evalúa todas las aplicaciones y permisos activos del inventario."
          hasError={Boolean(formErrors?.technical)}
          disabled={disabled}
          dimensions={formState.technicalDimensions}
          availableDefinitions={technicalDimensions}
          onAdd={(type) => onAddDimension('technical', type)}
          onRemove={(idx) => onRemoveDimension('technical', idx)}
          onMove={(idx, delta) => onMoveDimension('technical', idx, delta)}
          onIncludedChange={() => { }}
          onExcludedChange={() => { }}
          onIncludedItemsChange={(idx, items) =>
            onDimensionItemsChange('technical', idx, 'included', items)
          }
          onExcludedItemsChange={(idx, items) =>
            onDimensionItemsChange('technical', idx, 'excluded', items)
          }
        />
      )}

      {/* Cadena 2: Alcance */}
      {isOrgFirst ? (
        <DimensionChainSection
          title="2. Frontera de Sistemas"
          description="Acotá qué plataformas técnicas, aplicaciones, roles o permisos se auditarán para esas identidades."
          icon={<Server className="size-4 text-primary-color" />}
          includeAllActive={formState.technicalAll}
          onIncludeAllActiveChange={onTechnicalAllChange}
          includeAllLabel="Incluir todo el catálogo técnico activo"
          includeAllDescription="Evalúa todas las aplicaciones y permisos del inventario para la población seleccionada."
          hasError={Boolean(formErrors?.technical)}
          disabled={disabled}
          dimensions={formState.technicalDimensions}
          availableDefinitions={technicalDimensions}
          onAdd={(type) => onAddDimension('technical', type)}
          onRemove={(idx) => onRemoveDimension('technical', idx)}
          onMove={(idx, delta) => onMoveDimension('technical', idx, delta)}
          onIncludedChange={() => { }}
          onExcludedChange={() => { }}
          onIncludedItemsChange={(idx, items) =>
            onDimensionItemsChange('technical', idx, 'included', items)
          }
          onExcludedItemsChange={(idx, items) =>
            onDimensionItemsChange('technical', idx, 'excluded', items)
          }
        />
      ) : (
        <DimensionChainSection
          title="2. Población de Identidades"
          description="Acotá qué colaboradores o sectores con cuentas en esos sistemas serán evaluados."
          icon={<Building2 className="size-4 text-primary-color" />}
          includeAllActive={formState.organizationalAll}
          onIncludeAllActiveChange={onOrganizationalAllChange}
          includeAllLabel="Incluir todas las Identidades activas"
          includeAllDescription="Evalúa a toda la nómina activa que posea cuentas en los sistemas seleccionados."
          hasError={Boolean(formErrors?.organizational)}
          disabled={disabled}
          dimensions={formState.organizationalDimensions}
          availableDefinitions={organizationalDimensions}
          onAdd={(type) => onAddDimension('organizational', type)}
          onRemove={(idx) => onRemoveDimension('organizational', idx)}
          onMove={(idx, delta) => onMoveDimension('organizational', idx, delta)}
          onIncludedChange={() => { }}
          onExcludedChange={() => { }}
          onIncludedItemsChange={(idx, items) =>
            onDimensionItemsChange('organizational', idx, 'included', items)
          }
          onExcludedItemsChange={(idx, items) =>
            onDimensionItemsChange('organizational', idx, 'excluded', items)
          }
          onDescendantsChange={onDescendantsChange}
        />
      )}
    </div>
  );
}
