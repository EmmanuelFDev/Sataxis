import type { FC } from 'react';
import { DateCell, type DateCellProps } from '@/shared/ui/DateCell/DateCell';

export interface OperationalDateCellProps {
  value?: string | Date | null;
  fallback?: string;
  mode?: DateCellProps['mode'];
  className?: string;
}

export const OperationalDateCell: FC<OperationalDateCellProps> = ({
  value,
  fallback = '',
  mode,
  className,
}) => <DateCell value={value} fallback={fallback} mode={mode} className={className} />;

export default OperationalDateCell;
