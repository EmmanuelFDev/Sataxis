import { buildPartialUpdate, type PatchRequest } from '@/shared/api/partialUpdate';
import type { SaveAgileStructureDto } from '../../shared/api/agileStructure.contracts';
import type { AgileStructureFormAdapter } from '../../shared/domain/agileStructureFormAdapter';
import {
  organizationUnitLookup,
  personLookup,
  validityFromDates,
  validityToDates,
} from '../../shared/domain/agileStructureFormSupport';
import { tribeFormSchema } from './tribe.schema';
import type { TribeDetail, TribeFormValues } from './tribe.types';

interface TribeUpdateContract {
  code: string;
  name: string;
  description: string;
  status: 'Activo' | 'Inactivo';
  ownerPersonId: string;
  sponsorOrganizationUnitId: string | null;
  businessProcessIds: string[];
  validFrom: string | null;
  validTo: string | null;
}

export const EMPTY_TRIBE_FORM: TribeFormValues = {
  code: '',
  name: '',
  description: '',
  status: 'Activo',
  owner: null,
  sponsorOrganizationUnit: null,
  businessProcessIds: [],
  validity: { mode: 'Permanente', validFrom: '', validTo: '' },
  reason: '',
};

function fromDetail(detail: TribeDetail): TribeFormValues {
  return {
    code: detail.code,
    name: detail.name,
    description: detail.description,
    status: detail.status,
    owner: personLookup(detail.ownerPersonId, detail.ownerPersonDisplayName),
    sponsorOrganizationUnit: detail.sponsorOrganizationUnitId
      ? organizationUnitLookup(detail.sponsorOrganizationUnitId, detail.sponsorOrganizationUnitName)
      : null,
    businessProcessIds: detail.businessProcessIds,
    validity: validityFromDates(detail.validFrom, detail.validTo),
    reason: '',
  };
}

function editable(values: TribeFormValues | TribeDetail): TribeUpdateContract {
  if ('owner' in values) {
    return {
      code: values.code.trim(),
      name: values.name.trim(),
      description: values.description.trim(),
      status: values.status,
      ownerPersonId: values.owner!.id,
      sponsorOrganizationUnitId: values.sponsorOrganizationUnit?.id ?? null,
      businessProcessIds: [...values.businessProcessIds].sort(),
      ...validityToDates(values.validity),
    };
  }
  return {
    code: values.code.trim(),
    name: values.name.trim(),
    description: values.description.trim(),
    status: values.status,
    ownerPersonId: values.ownerPersonId,
    sponsorOrganizationUnitId: values.sponsorOrganizationUnitId,
    businessProcessIds: [...values.businessProcessIds].sort(),
    validFrom: values.validFrom,
    validTo: values.validTo,
  };
}

function toCreateRequest(values: TribeFormValues): SaveAgileStructureDto {
  const value = editable(values);
  return {
    ...value,
    objective: null,
    tribeId: null,
    productOwnerPersonId: null,
    technicalLeadPersonId: null,
    functionalOwnerPersonId: null,
    rowVersion: null,
    reason: values.reason.trim(),
  };
}

function toUpdateRequest(
  original: TribeDetail,
  values: TribeFormValues,
): PatchRequest<TribeUpdateContract> | null {
  const request = buildPartialUpdate(
    editable(original),
    editable(values),
    original.rowVersion,
    values.reason.trim(),
  );
  return request;
}

export const tribeFormAdapter: AgileStructureFormAdapter<TribeDetail, TribeFormValues, TribeUpdateContract> = {
  emptyValues: EMPTY_TRIBE_FORM,
  schema: tribeFormSchema,
  fromDetail,
  toCreateRequest,
  toUpdateRequest,
};
