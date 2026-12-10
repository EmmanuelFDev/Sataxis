import { Pill, type PillSize, type PillVariant } from '@/shared/ui/Pill/Pill';

export interface PersonCountCellProps {
  /** Cantidad de personas */
  count?: number | null;
  /** Texto cuando no hay personas (default 'Ninguna') */
  emptyLabel?: string;
  /** Tamaño del Pill (default 'sm') */
  size?: PillSize;
  /** Variante del Pill (default 'slate') */
  variant?: PillVariant;
  className?: string;
}

export function PersonCountCell({
  count,
  emptyLabel = 'Ninguno',
  size = 'sm',
  variant = 'slate',
  className = '',
}: PersonCountCellProps) {
  const numeric = typeof count === 'number' ? count : Number(count ?? 0);
  const hasPeople = Number.isFinite(numeric) && numeric > 0;
  const text = hasPeople
    ? `${numeric} ${numeric === 1 ? 'identidad' : 'identidades'}`
    : emptyLabel;

  return (
    <Pill size={size} variant={variant} className={className}>
      {text}
    </Pill>
  );
}

export default PersonCountCell;
