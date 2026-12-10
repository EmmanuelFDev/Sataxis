import { Eye } from 'lucide-react';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import type { WorkerLogRow } from '../domain/workerLog.types';

export interface WorkerLogActionsMenuProps {
  log: WorkerLogRow;
  onOpenDetail: (log: WorkerLogRow) => void;
}

export function WorkerLogActionsMenu({ log, onOpenDetail }: WorkerLogActionsMenuProps) {
  return (
    <div
      className="flex w-full justify-end"
      onClick={(event) => event.stopPropagation()}
    >
      <TableButtonDropdown
        headerMode="none"
        buttons={[
          <DropdownListItem
            key="view"
            icon={<Eye className="size-4 text-inherit" />}
            label="Ver detalle"
            onClick={() => onOpenDetail(log)}
          />,
        ]}
      />
    </div>
  );
}
