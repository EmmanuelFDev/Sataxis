import type { EntityId } from '@/shared/entityId';
import { OrganizationUnitOptionSelect } from './OrganizationUnitOptionSelect';

export function OrganizationUnitTypeSelect(props: {
  value: EntityId | null; disabled?: boolean; error?: string; onChange: (id: EntityId | null) => void;
}) { return <OrganizationUnitOptionSelect {...props} kind="types" />; }
