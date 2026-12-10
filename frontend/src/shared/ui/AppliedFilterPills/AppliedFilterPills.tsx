import { RemovableFilterPill } from '@/shared/ui/FilterBar/RemovableFilterPill';
import { Pill } from '@/shared/ui/Pill/Pill';

export interface AppliedFilterPillItem {
  key: string;
  label: string;
  value: string;
}

interface AppliedFilterPillsProps {
  items: AppliedFilterPillItem[];
  onRemove?: (key: string) => void;
  ariaLabel?: string;
  className?: string;
}

export function AppliedFilterPills({
  items,
  onRemove,
  ariaLabel = 'Filtros aplicados',
  className = '',
}: AppliedFilterPillsProps) {
  if (items.length === 0) return null;

  return (
    <div className={`flex shrink-0 flex-wrap items-center gap-2 ${className}`.trim()} aria-label={ariaLabel}>
      {items.map(item => (
        onRemove ? (
          <RemovableFilterPill
            key={item.key}
            label={item.label}
            value={item.value}
            title={`${item.label}: ${item.value}`}
            removeLabel={`Quitar filtro ${item.label}`}
            onRemove={() => onRemove(item.key)}
          />
        ) : (
          <Pill
            key={item.key}
            type="bordered"
            size="md"
            className="h-7 max-w-full gap-1.5 text-primary-color"
            title={`${item.label}: ${item.value}`}
          >
            <span className="font-medium">{item.label}</span>
            <span className="max-w-64 truncate text-secondary-color">{item.value}</span>
          </Pill>
        )
      ))}
    </div>
  );
}
