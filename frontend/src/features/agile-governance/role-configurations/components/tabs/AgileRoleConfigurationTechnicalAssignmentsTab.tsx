import { KeyRound, ShieldCheck } from 'lucide-react';
import type { TechnicalAccessItem } from '@/features/catalog/technicalAccessTypes';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { ListSelector, type ListSelectorItem } from '@/shared/ui/ItemListSelector';

type TechnicalAssignmentKind = 'role' | 'permission';

const ignoreSelectionChange = () => undefined;

function toSelectorItem(
  item: TechnicalAccessItem,
  kind: TechnicalAssignmentKind,
): ListSelectorItem {
  return {
    id: item.id,
    name: item.name,
    secondaryText: [item.code, item.applicationName, item.connectorName]
      .filter(Boolean)
      .join(' · '),
    badge: item.criticality,
    navigationTargets: [
      entityNavigationTarget(
        kind === 'role' ? 'technicalRole' : 'technicalPermission',
        item.id,
      ),
    ],
  };
}

export function AgileRoleConfigurationTechnicalAssignmentsTab({
  kind,
  items,
}: {
  kind: TechnicalAssignmentKind;
  items: TechnicalAccessItem[];
}) {
  const isRole = kind === 'role';
  const title = isRole ? 'Roles técnicos asignados' : 'Permisos técnicos asignados';
  const itemLabel = isRole ? 'rol técnico' : 'permiso técnico';
  const selectorItems = items.map(item => toSelectorItem(item, kind));
  const emptyIcon = isRole
    ? <ShieldCheck className="h-6 w-6 text-placeholder-color opacity-50" />
    : <KeyRound className="h-6 w-6 text-placeholder-color opacity-50" />;

  return (
    <AssignmentSectionLayout
      title={title}
      subtitle={`Solo lectura. Muestra los ${title.toLocaleLowerCase()} a esta configuración.`}
      className="h-full min-h-0 flex-1 overflow-hidden"
    >
      <ListSelector
        className="h-full min-h-0 flex-1"
        panelLabel="Asignados"
        panelCount={selectorItems.length}
        items={selectorItems}
        selectedIds={[]}
        onSelectionChange={ignoreSelectionChange}
        readOnly
        hideActions
        hideSelectionIndicator
        searchPlaceholder={`Buscar ${itemLabel}...`}
        maxHeight="auto"
        minHeight="auto"
        emptyIcon={emptyIcon}
      />
    </AssignmentSectionLayout>
  );
}
