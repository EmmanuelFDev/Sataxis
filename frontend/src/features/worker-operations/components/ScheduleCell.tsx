import type { ScheduleType } from '../domain/scheduledJob.types';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { getSchedulePresentation } from '../domain/scheduledJobPresentation';
import { cn } from '@/lib/utils';

export interface ScheduleCellProps {
  row?: {
    scheduleType?: ScheduleType | string;
    parametersJson?: string;
    cronExpression?: string;
  };
  scheduleType?: ScheduleType | string;
  parametersJson?: string;
  cronExpression?: string;
  className?: string;
}

/**
 * Celda de DataGrid para la visualización de la programación de procesos.
 * Presenta el tipo y detalle en una sola línea armónica, trunca ante overflow
 * y ofrece un tooltip detallado al pasar el cursor.
 */
export function ScheduleCell({
  row,
  scheduleType: propScheduleType,
  parametersJson: propParametersJson,
  cronExpression: propCronExpression,
  className = '',
}: ScheduleCellProps) {
  const scheduleType = propScheduleType ?? row?.scheduleType;
  const parametersJson = propParametersJson ?? row?.parametersJson;
  const cronExpression = propCronExpression ?? row?.cronExpression;

  const presentation = getSchedulePresentation({
    scheduleType,
    parametersJson,
    cronExpression,
  });

  return (
    <UiTooltip text={presentation.tooltip} side="top" align="start">
      <div
        className={cn(
          'inline-flex items-center gap-1.5 min-w-0 max-w-full text-sm max-w-[30ch] font-normal truncate select-none',
          className,
        )}
      >
        <span className="font-normal  text-primary-color shrink-0">
          {presentation.primary},
        </span>
        {presentation.secondary && (
          <>
            <span className="text-secondary-color truncate font-normal">
              {presentation.secondary}
            </span>
          </>
        )}
      </div>
    </UiTooltip>
  );
}

export default ScheduleCell;
