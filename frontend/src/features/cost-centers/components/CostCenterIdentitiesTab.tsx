import type { EntityId } from '@/shared/entityId';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { PersonListBody } from '@/features/persons/selectors/PersonListSelector';
import type { PersonDynamicFilter } from '@/features/persons/api/peopleRepository';

interface CostCenterIdentitiesTabProps {
  costCenterId: EntityId;
}

const ignoreSelectionChange = () => undefined;

export function CostCenterIdentitiesTab({ costCenterId }: CostCenterIdentitiesTabProps) {
  const filters: readonly PersonDynamicFilter[] = [
    { field: 'CostCenterId', operator: 'EQUAL', value: String(costCenterId) },
  ];

  return (
    <AssignmentSectionLayout
      title="Identidades"
      subtitle="Solo lectura. Muestra las Identidades vinculadas directamente con este Centro de costo."
      className="h-full min-h-0 flex-1 overflow-hidden"
    >
      <PersonListBody
        className="h-full min-h-0 flex-1"
        panelLabel="Asignados"
        selectedIds={[]}
        onSelectionChange={ignoreSelectionChange}
        filters={filters}
        readOnly
        hideActions
        hideSelectionIndicator
        remoteSearch
        pageSize={20}
        paginationMode="infinite"
        maxHeight="auto"
      />
    </AssignmentSectionLayout>
  );
}
