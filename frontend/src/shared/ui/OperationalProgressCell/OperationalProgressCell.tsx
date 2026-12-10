import type { FC } from 'react';
import { useEffect, useLayoutEffect, useRef } from 'react';
import { cn } from '@/lib/utils';
import { AnimatedNumber } from '@/shared/ui/AnimatedNumber/AnimatedNumber';

const useIsomorphicLayoutEffect = typeof window !== 'undefined' ? useLayoutEffect : useEffect;
const formatPercent = (value: number) => `${value}%`;

export interface OperationalProgressCellProps {
  percent: number;
  current?: number | null;
  total?: number | null;
  status?: string;
  message?: string;
  countLabel?: string;
  phaseLabel?: string;
  stackDetails?: boolean;
  className?: string;
}

export const OperationalProgressCell: FC<OperationalProgressCellProps> = ({
  percent,
  current,
  total,
  status,
  message,
  countLabel,
  phaseLabel,
  stackDetails = false,
  className,
}) => {
  const safePercent = Math.max(0, Math.min(100, Math.round(percent)));
  const isComplete = safePercent === 100;
  const normalizedStatus = status?.trim().toLowerCase() ?? '';
  const isError = ['failed', 'failure', 'error', 'faulted'].includes(normalizedStatus);
  const showCount = total !== undefined && total !== null && total > 0 && current !== undefined && current !== null;

  const prevPercentRef = useRef(safePercent);
  const isReset = safePercent === 0 || safePercent < prevPercentRef.current;

  useIsomorphicLayoutEffect(() => {
    prevPercentRef.current = safePercent;
  }, [safePercent]);

  const barColorClass = isError ? 'bg-rose-500' : isComplete ? 'bg-emerald-500' : 'bg-blue-600';

  return (
    <div
      className={cn('flex w-full max-w-[116px] flex-col justify-center gap-0.5 pr-1', className)}
      title={message}
      aria-label={isError ? `Error durante la ejecución. ${message ?? ''}`.trim() : `Avance ${safePercent}%`}
    >
      <div className={cn('flex text-xs leading-tight', stackDetails ? 'flex-col items-start' : 'items-center justify-between')}>
        <div className="flex items-center gap-1.5 min-w-0">
          <span className="font-semibold text-primary-color shrink-0">
            <AnimatedNumber
              value={safePercent}
              duration={isComplete ? 0 : 1900}
              initialValue={prevPercentRef.current}
              animateDecreases={false}
              format={formatPercent}
            />
          </span>
          {(isError || phaseLabel) && (
            <span className={cn('text-[10px] truncate', isError ? 'font-medium text-rose-600' : 'text-secondary-color')}>
              {isError ? 'Error' : phaseLabel}
            </span>
          )}
        </div>
        {showCount && (
          <span className={cn('text-[10px] text-secondary-color', stackDetails ? 'max-w-full truncate' : 'text-right shrink-0 ml-1')}>
            {current}/{total}{countLabel ? ` ${countLabel}` : ''}
          </span>
        )}
      </div>
      <div title={phaseLabel} className="h-[5px] w-full overflow-hidden rounded-full bg-slate-200/90 dark:bg-slate-700/70">
        <div
          className={cn(
            'h-full',
            isReset || isComplete ? 'transition-none' : 'transition-[width] duration-[2100ms] motion-reduce:transition-none',
            barColorClass
          )}
          style={{
            width: `${safePercent}%`,
            transitionTimingFunction: 'cubic-bezier(0.7, 0, 0.84, 0)',
          }}
        />
      </div>
    </div>
  );
};

export default OperationalProgressCell;
