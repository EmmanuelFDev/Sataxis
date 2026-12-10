import type { TechnicalAccessItem } from '@/features/catalog/technicalAccessTypes';
import type { EntityId } from '@/shared/entityId';
import Button from '@/components/ui/AxisButton/Button';
import { EmptyState } from '@/shared/ui/EmptyState';
import { Pill } from '@/shared/ui/Pill/Pill';
import { Trash2, Shield, Plus, AlertCircle } from 'lucide-react';

export interface LaborRoleCompositionSectionProps {
  title: string;
  description: string;
  items: TechnicalAccessItem[];
  onAdd: () => void;
  onRemove: (id: EntityId) => void;
  addLabel: string;
  readOnly?: boolean;
  pendingRemovalIds?: readonly EntityId[];
}

export function LaborRoleCompositionSection({
  title,
  description,
  items,
  onAdd,
  onRemove,
  addLabel,
  readOnly = false,
  pendingRemovalIds = [],
}: LaborRoleCompositionSectionProps) {
  const pendingSet = new Set(pendingRemovalIds);

  return (
    <div className="rounded-lg border border-color bg-surface-color p-4 flex flex-col gap-3">
      {/* Header */}
      <div className="flex items-start justify-between gap-3">
        <div>
          <div className="flex items-center gap-2">
            <h4 className="text-sm font-semibold text-primary-color">{title}</h4>
            <Pill variant="slate" size="sm">
              {items.length}
            </Pill>
          </div>
          <p className="text-xs text-secondary-color mt-0.5">{description}</p>
        </div>
        {!readOnly && (
          <Button
            type="button"
            variant="secondary"
            size="sm"
            onClick={onAdd}
            className="shrink-0 flex items-center gap-1 text-xs"
          >
            <Plus size={14} />
            {addLabel}
          </Button>
        )}
      </div>

      {/* Items list */}
      {items.length === 0 ? (
        <EmptyState
          size="sm"
          icon={<Shield className="size-8 stroke-1" />}
          title="Sin elementos asignados"
          description={
            readOnly
              ? 'La composición efectiva se conserva sin cambios mientras la operación está pendiente.'
              : 'Podés guardar la definición general o agregar elementos cuando corresponda.'
          }
        />
      ) : (
        <div className="flex flex-col gap-2">
          {items.map((item) => {
            const isPendingRemoval = pendingSet.has(item.id);
            const scopeDetails = [
              item.applicationName,
              item.technicalPlatformName,
              item.connectorName,
            ]
              .filter(Boolean)
              .join(' · ');

            return (
              <div
                key={item.id}
                className="flex items-center justify-between gap-3 p-2.5 rounded-md border border-soft hover:bg-slate-50 dark:hover:bg-slate-800/40 transition-colors"
              >
                <div className="flex flex-col gap-0.5 min-w-0">
                  <div className="flex items-center gap-2 flex-wrap">
                    <span className="text-xs font-semibold text-primary-color truncate">
                      {item.name}
                    </span>
                    <span className="text-[11px] font-mono px-1.5 py-0.5 rounded bg-slate-100 dark:bg-slate-800 text-secondary-color">
                      {item.code}
                    </span>
                    {isPendingRemoval && (
                      <Pill variant="rose" size="sm" showIcon title="Baja pendiente en el Worker">
                        <span className="flex items-center gap-1">
                          <AlertCircle size={12} />
                          Baja pendiente
                        </span>
                      </Pill>
                    )}
                  </div>
                  {scopeDetails && (
                    <span className="text-[11px] text-secondary-color truncate">
                      {scopeDetails}
                    </span>
                  )}
                  {item.description && (
                    <span className="text-[11px] text-secondary-color line-clamp-1">
                      {item.description}
                    </span>
                  )}
                </div>

                {!readOnly && (
                  <button
                    type="button"
                    disabled={isPendingRemoval}
                    onClick={() => onRemove(item.id)}
                    title={
                      isPendingRemoval
                        ? 'Baja pendiente en el Worker'
                        : `Quitar ${item.name}`
                    }
                    className="p-1 text-secondary-color hover:text-rose-600 disabled:opacity-40 disabled:cursor-not-allowed transition-colors shrink-0 rounded"
                    aria-label={`Quitar ${item.name}`}
                  >
                    <Trash2 size={15} />
                  </button>
                )}
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}
