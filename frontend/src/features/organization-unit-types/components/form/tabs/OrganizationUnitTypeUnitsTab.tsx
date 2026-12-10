import type { EntityId } from '@/shared/entityId';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { OrgListBody } from '@/features/organization-units/components/OrgListSelector';

interface OrganizationUnitTypeUnitsTabProps {
  organizationUnitTypeId: EntityId;
  organizationUnitTypeName: string;
}

const ignoreSelectionChange = () => undefined;

/** Relación consultable: no permite seleccionar, agregar ni quitar unidades. */
export function OrganizationUnitTypeUnitsTab({
  organizationUnitTypeId,
  organizationUnitTypeName,
}: OrganizationUnitTypeUnitsTabProps) {
  return (
    <AssignmentSectionLayout
      title="Unidades organizativas"
      subtitle="Solo lectura. Muestra las unidades clasificadas con este tipo."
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
        organizationUnitTypeFilter={{
          id: organizationUnitTypeId,
          name: organizationUnitTypeName,
        }}
      />
    </AssignmentSectionLayout>
  );
}
