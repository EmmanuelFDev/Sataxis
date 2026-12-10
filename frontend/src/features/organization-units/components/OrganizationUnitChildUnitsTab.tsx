import type { EntityId } from '@/shared/entityId';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { OrgListBody } from './OrgListSelector';

interface OrganizationUnitChildUnitsTabProps {
  organizationUnitId: EntityId;
}

const ignoreSelectionChange = () => undefined;

/** Relación consultable: muestra únicamente las unidades hijas directas. */
export function OrganizationUnitChildUnitsTab({
  organizationUnitId,
}: OrganizationUnitChildUnitsTabProps) {
  return (
    <AssignmentSectionLayout
      title="Unidades dependientes"
      subtitle="Solo lectura. Muestra las unidades que dependen directamente de esta Unidad organizativa."
      className="h-full min-h-0 flex-1 overflow-hidden"
    >
      <OrgListBody
        className="h-full min-h-0 flex-1"
        panelLabel="Asignados"
        selectedIds={[]}
        onSelectionChange={ignoreSelectionChange}
        readOnly
        hideActions
        hideSelectionIndicator
        pageSize={20}
        paginationMode="infinite"
        maxHeight="auto"
        parentOrganizationUnitId={organizationUnitId}
      />
    </AssignmentSectionLayout>
  );
}
