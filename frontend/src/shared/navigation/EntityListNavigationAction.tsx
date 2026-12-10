import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { useGrantedResourcePermissions } from '@/features/auth/AuthContext';
import { ExternalLink } from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import type { ReactNode } from 'react';
import {
  canReadEntityListTarget,
  entityListNavigation,
  type EntityListNavigationTarget,
} from './entityListNavigation';

export function EntityListNavigationAction({
  targets,
  additionalActions = [],
}: {
  targets?: readonly EntityListNavigationTarget[];
  additionalActions?: readonly ReactNode[];
}) {
  const navigate = useNavigate();
  const grants = useGrantedResourcePermissions();
  const readableTargets = targets?.filter(target => canReadEntityListTarget(target.kind, grants)) ?? [];
  const uniqueTargets = Array.from(new Map(
    readableTargets.map(target => [`${target.kind}:${target.id}`, target]),
  ).values());

  if (uniqueTargets.length === 0 && additionalActions.length === 0) return null;

  return (
    <TableButtonDropdown
      headerMode="none"
      buttons={[
        ...uniqueTargets.map(target => {
          const navigation = entityListNavigation(target);
          return (
            <DropdownListItem
              key={`${target.kind}:${target.id}`}
              icon={<ExternalLink className="size-4" />}
              label={`Ver ${navigation.label}`}
              onClick={() => navigate(navigation.to, { state: navigation.state })}
            />
          );
        }),
        ...additionalActions,
      ]}
    />
  );
}
