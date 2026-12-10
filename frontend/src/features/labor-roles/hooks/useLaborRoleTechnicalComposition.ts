import { useCallback, useState } from 'react';
import type { TechnicalAccessItem } from '@/features/catalog/technicalAccessTypes';
import type { EntityId } from '@/shared/entityId';

export interface UseLaborRoleTechnicalCompositionOptions {
  initialRoles?: TechnicalAccessItem[];
  initialPermissions?: TechnicalAccessItem[];
  onCompositionChange?: (roleIds: EntityId[], permissionIds: EntityId[]) => void;
}

export function useLaborRoleTechnicalComposition(
  options: UseLaborRoleTechnicalCompositionOptions = {},
) {
  const { initialRoles = [], initialPermissions = [], onCompositionChange } = options;

  const [technicalRoles, setTechnicalRoles] = useState<TechnicalAccessItem[]>(initialRoles);
  const [technicalPermissions, setTechnicalPermissions] = useState<TechnicalAccessItem[]>(initialPermissions);

  const replaceTechnicalRoles = useCallback(
    (items: TechnicalAccessItem[]) => {
      setTechnicalRoles(items);
      onCompositionChange?.(
        items.map((item) => item.id),
        technicalPermissions.map((item) => item.id),
      );
    },
    [onCompositionChange, technicalPermissions],
  );

  const replaceTechnicalPermissions = useCallback(
    (items: TechnicalAccessItem[]) => {
      setTechnicalPermissions(items);
      onCompositionChange?.(
        technicalRoles.map((item) => item.id),
        items.map((item) => item.id),
      );
    },
    [onCompositionChange, technicalRoles],
  );

  const removeTechnicalRole = useCallback(
    (id: EntityId) => {
      setTechnicalRoles((prev) => {
        const next = prev.filter((item) => item.id !== id);
        onCompositionChange?.(
          next.map((i) => i.id),
          technicalPermissions.map((i) => i.id),
        );
        return next;
      });
    },
    [onCompositionChange, technicalPermissions],
  );

  const removeTechnicalPermission = useCallback(
    (id: EntityId) => {
      setTechnicalPermissions((prev) => {
        const next = prev.filter((item) => item.id !== id);
        onCompositionChange?.(
          technicalRoles.map((i) => i.id),
          next.map((i) => i.id),
        );
        return next;
      });
    },
    [onCompositionChange, technicalRoles],
  );

  const resetComposition = useCallback(
    (roles: TechnicalAccessItem[] = [], permissions: TechnicalAccessItem[] = []) => {
      setTechnicalRoles(roles);
      setTechnicalPermissions(permissions);
    },
    [],
  );

  return {
    technicalRoles,
    technicalPermissions,
    replaceTechnicalRoles,
    replaceTechnicalPermissions,
    removeTechnicalRole,
    removeTechnicalPermission,
    resetComposition,
  };
}
