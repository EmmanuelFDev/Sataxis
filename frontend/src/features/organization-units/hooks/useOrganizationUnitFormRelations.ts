import { useCallback, type Dispatch, type SetStateAction } from 'react';
import type { EntityId } from '@/shared/entityId';
import type { OrganizationUnitFormState } from '../domain/organizationUnitFormSchema';
import type { OrganizationUnitStatus } from '../domain/organizationUnitTypes';

export function useOrganizationUnitFormRelations(
  setFormData: Dispatch<SetStateAction<OrganizationUnitFormState>>,
) {
  const setOrganizationUnitTypeId = useCallback((organizationUnitTypeId: EntityId | null) => {
    setFormData((current) => ({ ...current, organizationUnitTypeId }));
  }, [setFormData]);

  const setParentOrganizationUnitId = useCallback((parentOrganizationUnitId: EntityId | null) => {
    setFormData((current) => ({ ...current, parentOrganizationUnitId }));
  }, [setFormData]);

  const setResponsiblePersonId = useCallback((responsiblePersonId: EntityId | null) => {
    setFormData((current) => ({ ...current, responsiblePersonId }));
  }, [setFormData]);

  const setStatus = useCallback((status: OrganizationUnitStatus) => {
    setFormData((current) => ({ ...current, status }));
  }, [setFormData]);

  return {
    setOrganizationUnitTypeId,
    setParentOrganizationUnitId,
    setResponsiblePersonId,
    setStatus,
  };
}
