import type { FC } from 'react';
import { useSystemTimeZone, formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { cn } from '@/lib/utils';

export interface DateCellProps {
  /** Valor de fecha/hora en formato ISO string, timestamp o Date */
  value?: string | Date | null;
  /** Texto cuando el valor es nulo o inválido (por defecto "—") */
  fallback?: string;
  /** Disposición visual. Por defecto permanece en una línea; `responsive` se habilita explícitamente. */
  mode?: 'stack' | 'inline' | 'responsive';
  /** Opciones de formato adicionales para Intl.DateTimeFormat */
  options?: Intl.DateTimeFormatOptions;
  /** Zona horaria explícita; si falta, se utiliza la configurada en el sistema. */
  timeZoneIanaId?: string;
  /** Clases CSS adicionales para el contenedor */
  className?: string;
}

/** Ancho canónico para fechas apiladas dentro de tablas. */
export const COMPACT_DATE_COLUMN_PROPS = {
  width: 110,
  minWidth: 110,
  flex: 0,
} as const;

export const DateCell: FC<DateCellProps> = ({
  value,
  fallback = '',
  mode = 'inline',
  options,
  timeZoneIanaId,
  className,
}) => {
  const { data: timeZone } = useSystemTimeZone();
  const ianaId = timeZoneIanaId ?? timeZone?.ianaId ?? 'UTC';

  if (!value) {
    return <span className={cn('text-secondary-color sharedPill !justify-start !text-left px-0 font-normal', className)}>{fallback}</span>;
  }

  const dateObj = value instanceof Date ? value : new Date(value);
  if (Number.isNaN(dateObj.getTime())) {
    return <span className={cn('text-secondary-color sharedPill !justify-start !text-left px-0 font-normal', className)}>{fallback}</span>;
  }

  const fullDateTime = formatUtcInSystemTimeZone(value, ianaId, options);

  if (mode === 'inline') {
    return (
      <span
        title={fullDateTime}
        className={cn(' text-sm !justify-start !text-left px-0 text-primary-color truncate font-normal', className)}
      >
        {fullDateTime}
      </span>
    );
  }

  const [datePart, timePart] = fullDateTime.split(/,\s*/, 2);

  if (mode === 'responsive') {
    return (
      <span title={fullDateTime} className={cn('min-w-0 select-none', className)}>
        <span className="hidden whitespace-nowrap text-sm font-normal text-primary-color xl:inline">
          {fullDateTime}
        </span>
        <span className="flex flex-col justify-start whitespace-nowrap py-0.5 text-xs leading-tight xl:hidden">
          <span className="font-medium text-primary-color">{datePart}</span>
          {timePart && (
            <span className="font-mono text-[11px] text-secondary-color">
              {timePart}
            </span>
          )}
        </span>
      </span>
    );
  }

  return (
    <div
      title={fullDateTime}
      className={cn('flex flex-col justify-start min-w-0 leading-tight select-none py-0.5', className)}
    >
      <span className="sharedPill !justify-start !text-left whitespace-nowrap px-0 font-medium text-primary-color">
        {datePart}
      </span>
      {timePart && (
        <span className="whitespace-nowrap font-mono text-[10.5px] text-secondary-color">
          {timePart}
        </span>
      )}
    </div>
  );
};

/** Variante canónica para columnas: fecha y hora en dos líneas. */
export const TableDateCell: FC<Omit<DateCellProps, 'mode'>> = (props) => (
  <DateCell {...props} mode="stack" />
);

export default DateCell;
