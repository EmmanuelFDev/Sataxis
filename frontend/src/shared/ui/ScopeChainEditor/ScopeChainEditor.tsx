import { cn } from '@/lib/utils';
import { DisjointScopePicker } from '@/shared/ui/DisjointScopePicker';
import { type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { ScopeDimensionCard } from '@/shared/ui/ScopeDimensionCard';
import { Switch } from '@/shared/ui/Switch';
import { Plus } from 'lucide-react';
import { type ReactNode } from 'react';

export interface DimensionTypeDefinition {
  type: string;
  title: string;
  description?: string;
  icon?: ReactNode;
}

export interface DimensionItemData {
  id: string;
  type: string;
  title: string;
  description?: string;
  icon?: ReactNode;
  included: (string | number)[];
  excluded: (string | number)[];
  includeDescendants?: boolean;
}

export interface ScopeChainEditorProps {
  /** Título de la cadena (ej: "Alcance", "Accesos") */
  title: string;
  /** Descripción o propósito de la cadena */
  description: string;
  /** Icono representativo */
  icon?: ReactNode;
  /** Lista actual de dimensiones configuradas */
  dimensions: DimensionItemData[];
  /** Tipos de dimensiones disponibles para agregar */
  availableTypes: DimensionTypeDefinition[];
  /** Mapa de opciones disponibles por tipo de dimensión */
  optionsMap: Record<string, MultiSelectOption[]>;
  /** Callback al agregar una dimensión */
  onAdd: (type: string) => void;
  /** Callback al eliminar una dimensión por índice */
  onRemove: (index: number) => void;
  /** Callback al reordenar una dimensión */
  onMove: (index: number, delta: number) => void;
  /** Callback al cambiar los valores incluidos de una dimensión */
  onIncludedChange: (index: number, values: (string | number)[]) => void;
  /** Callback al cambiar los valores excluidos de una dimensión */
  onExcludedChange: (index: number, values: (string | number)[]) => void;
  /** Callback opcional al cambiar el switch de descendientes */
  onDescendantsChange?: (index: number, value: boolean) => void;
  /** Clases CSS adicionales */
  className?: string;
}

/**
 * Componente ScopeChainEditor:
 * Encapsula la gestión completa de una cadena de intersección de dimensiones.
 * Separa responsabilidades coordinando la barra de adición, las tarjetas individuales
 * y los selectores de conjuntos disjuntos.
 */
export function ScopeChainEditor({
  title,
  description,
  icon,
  dimensions = [],
  availableTypes = [],
  optionsMap = {},
  onAdd,
  onRemove,
  onMove,
  onIncludedChange,
  onExcludedChange,
  onDescendantsChange,
  className,
}: ScopeChainEditorProps) {
  return (
    <div className={cn('flex flex-col gap-3 w-full', className)}>
      {/* ── 1. Cabecera Estructurada de la Cadena ── */}
      <div className="flex flex-col gap-1.5">
        <div className="flex items-center gap-2">
          {icon && <span className="text-primary-color">{icon}</span>}
          <h3 className="text-xs font-bold text-primary-color uppercase tracking-wider">
            {title}
          </h3>
        </div>

        <span className="text-[11px] text-secondary-color">
          {description}
        </span>

        {/* Barra de botones para agregar dimensiones */}
        <div className="flex items-center gap-1.5 flex-wrap pt-0.5">
          <span className="text-[11px] font-medium text-secondary-color">Agregar dimensión:</span>
          {availableTypes.map((typeDef) => {
            const isAlreadyAdded = dimensions.some((d) => d.type === typeDef.type);
            return (
              <button
                key={typeDef.type}
                type="button"
                disabled={isAlreadyAdded}
                onClick={() => onAdd(typeDef.type)}
                className="flex items-center gap-1 px-2 py-1 text-[11px] font-semibold rounded-md border border-soft hover:bg-[var(--background-muted)] disabled:opacity-40 disabled:cursor-not-allowed transition-colors cursor-pointer"
              >
                <Plus className="size-3" />
                <span>{typeDef.title}</span>
              </button>
            );
          })}
        </div>
      </div>

      {/* ── 2. Lista de Tarjetas de Dimensión o Estado Vacío ── */}
      {dimensions.length === 0 ? (
        <div className="p-4 rounded-xl border border-dashed border-soft bg-zinc-50/20 /20 text-center text-xs text-secondary-color">
          Sin dimensiones configuradas. Selecciona una dimensión arriba para agregarla a la intersección.
        </div>
      ) : (
        <div className="flex flex-col gap-3">
          {dimensions.map((dim, idx) => (
            <ScopeDimensionCard
              key={dim.id}
              index={idx + 1}
              title={dim.title}
              description={dim.description}
              icon={dim.icon}
              isFirst={idx === 0}
              isLast={idx === dimensions.length - 1}
              onMoveUp={() => onMove(idx, -1)}
              onMoveDown={() => onMove(idx, 1)}
              onRemove={() => onRemove(idx)}
            >
              <DisjointScopePicker
                options={optionsMap[dim.type] || []}
                included={dim.included}
                onIncludedChange={(vals) => onIncludedChange(idx, vals)}
                excluded={dim.excluded}
                onExcludedChange={(vals) => onExcludedChange(idx, vals)}
                entityName={dim.title.toLowerCase()}
              />

              {dim.type === 'OrganizationUnit' && onDescendantsChange && (
                <div className="pt-1 border-t border-soft pt-4">
                  <Switch
                    size="sm"
                    checked={dim.includeDescendants ?? true}
                    onCheckedChange={(val) => onDescendantsChange(idx, val)}
                    label="Incluir Unidades Descendientes"
                    description="Aplica recursivamente a todas las dependencias jerárquicas"
                  />
                </div>
              )}
            </ScopeDimensionCard>
          ))}
        </div>
      )}
    </div>
  );
}
