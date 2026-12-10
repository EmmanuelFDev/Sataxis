import { buildPartialUpdate, type PatchRequest } from '@/shared/api/partialUpdate';
import type { SaveAgileStructureDto } from '../../shared/api/agileStructure.contracts';
import type { AgileStructureFormAdapter } from '../../shared/domain/agileStructureFormAdapter';
import { personLookup, validityFromDates, validityToDates } from '../../shared/domain/agileStructureFormSupport';
import { squadFormSchema } from './squad.schema';
import type { SquadDetail, SquadFormValues } from './squad.types';

interface SquadUpdateContract {
  code: string;
  name: string;
  objective: string;
  status: 'Activo' | 'Inactivo';
  tribeId: string;
  productOwnerPersonId: string;
  technicalLeadPersonId: string;
  functionalOwnerPersonId: string | null;
  validFrom: string | null;
  validTo: string | null;
}

export const EMPTY_SQUAD_FORM: SquadFormValues = {
  code: '', name: '', objective: '', status: 'Activo', tribe: null,
  productOwner: null, technicalLead: null, functionalOwner: null,
  validity: { mode: 'Permanente', validFrom: '', validTo: '' }, reason: '',
};

function fromDetail(detail: SquadDetail): SquadFormValues {
  return {
    code: detail.code,
    name: detail.name,
    objective: detail.objective,
    status: detail.status,
    tribe: { id: detail.tribeId, code: '', name: detail.tribeName },
    productOwner: personLookup(detail.productOwnerPersonId, detail.productOwnerDisplayName),
    technicalLead: personLookup(detail.technicalLeadPersonId, detail.technicalLeadDisplayName),
    functionalOwner: detail.functionalOwnerPersonId
      ? personLookup(detail.functionalOwnerPersonId, detail.functionalOwnerDisplayName)
      : null,
    validity: validityFromDates(detail.validFrom, detail.validTo),
    reason: '',
  };
}

function editable(values: SquadFormValues | SquadDetail): SquadUpdateContract {
  if ('tribe' in values) {
    return {
      code: values.code.trim(),
      name: values.name.trim(),
      objective: values.objective.trim(),
      status: values.status,
      tribeId: values.tribe!.id,
      productOwnerPersonId: values.productOwner!.id,
      technicalLeadPersonId: values.technicalLead!.id,
      functionalOwnerPersonId: values.functionalOwner?.id ?? null,
      ...validityToDates(values.validity),
    };
  }
  return {
    code: values.code.trim(), name: values.name.trim(), objective: values.objective.trim(),
    status: values.status, tribeId: values.tribeId,
    productOwnerPersonId: values.productOwnerPersonId,
    technicalLeadPersonId: values.technicalLeadPersonId,
    functionalOwnerPersonId: values.functionalOwnerPersonId,
    validFrom: values.validFrom, validTo: values.validTo,
  };
}

function toCreateRequest(values: SquadFormValues): SaveAgileStructureDto {
  const value = editable(values);
  return {
    ...value,
    description: null,
    ownerPersonId: null,
    sponsorOrganizationUnitId: null,
    businessProcessIds: [],
    rowVersion: null,
    reason: values.reason.trim(),
  };
}

function toUpdateRequest(original: SquadDetail, values: SquadFormValues): PatchRequest<SquadUpdateContract> | null {
  const request = buildPartialUpdate(
    editable(original),
    editable(values),
    original.rowVersion,
    values.reason.trim(),
  );
  return request;
}

export const squadFormAdapter: AgileStructureFormAdapter<SquadDetail, SquadFormValues, SquadUpdateContract> = {
  emptyValues: EMPTY_SQUAD_FORM, schema: squadFormSchema,
  fromDetail, toCreateRequest, toUpdateRequest,
};
