import type { EntityId } from '@/shared/entityId';
import { OrganizationUnitOptionSelect } from './OrganizationUnitOptionSelect';

export function OrganizationUnitParentSelect(props: {
  value: EntityId | null; currentUnitId?: EntityId; disabled?: boolean; error?: string; onChange: (id: EntityId | null) => void;
}) { return <OrganizationUnitOptionSelect {...props} kind="parents" />; }
