import { Pill, type PillSize, type PillVariant } from '@/shared/ui/Pill/Pill';

export interface ConfigurationCountCellProps {
  /** Cantidad de configuraciones */
  count?: number | null;
  /** Texto cuando no hay configuraciones (default 'Ninguna') */
  emptyLabel?: string;
  /** Tamaño del Pill cuando hay elementos (default 'sm') */
  size?: PillSize;
  /** Variante del Pill cuando hay elementos (default 'slate') */
  variant?: PillVariant;
  className?: string;
}

export function ConfigurationCountCell({
  count,
  emptyLabel = 'Ninguna',
  size = 'sm',
  variant = 'slate',
  className = '',
}: ConfigurationCountCellProps) {
  const numeric = typeof count === 'number' ? count : Number(count ?? 0);
  const hasConfigs = Number.isFinite(numeric) && numeric > 0;

  if (!hasConfigs) {
    return <span className="text-secondary-color text-xs">{emptyLabel}</span>;
  }

  const text = `${numeric} ${numeric === 1 ? 'configuración' : 'configuraciones'}`;

  return (
    <Pill size={size} variant={variant} className={className}>
      {text}
    </Pill>
  );
}

export default ConfigurationCountCell;
