import type { FC } from 'react';
import { DateCell, type DateCellProps } from '@/shared/ui/DateCell/DateCell';

export interface WorkerOperationDateCellProps {
  value?: string | Date | null;
  fallback?: string;
  className?: string;
  mode?: DateCellProps['mode'];
}

export const WorkerOperationDateCell: FC<WorkerOperationDateCellProps> = ({
  value,
  fallback = '—',
  className,
  mode = 'stack',
}) => <DateCell value={value} fallback={fallback} className={className} mode={mode} />;

export default WorkerOperationDateCell;
