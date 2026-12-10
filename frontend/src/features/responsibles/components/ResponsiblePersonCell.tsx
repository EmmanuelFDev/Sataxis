import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { Pill } from '@/shared/ui/Pill/Pill';
import type { ResponsibleRow } from '../domain/types/responsibleTypes';

export interface ResponsiblePersonCellProps {
  row: ResponsibleRow;
}

export function ResponsiblePersonCell({ row }: ResponsiblePersonCellProps) {
  if (!row.hasOwner) {
    return <Pill variant="slate">Sin asignar</Pill>;
  }

  return (
    <CellTextStack
      primary={row.personName}
      secondary={row.personEmail || undefined}
    />
  );
}

export default ResponsiblePersonCell;
