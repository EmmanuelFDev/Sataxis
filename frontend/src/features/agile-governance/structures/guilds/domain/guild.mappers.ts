import { buildPartialUpdate, type PatchRequest } from '@/shared/api/partialUpdate';
import type { SaveAgileStructureDto } from '../../shared/api/agileStructure.contracts';
import type { AgileStructureFormAdapter } from '../../shared/domain/agileStructureFormAdapter';
import { personLookup } from '../../shared/domain/agileStructureFormSupport';
import { guildFormSchema } from './guild.schema';
import type { GuildDetail, GuildFormValues } from './guild.types';

interface GuildUpdateContract {
  code: string;
  name: string;
  description: string;
  status: 'Activo' | 'Inactivo';
  ownerPersonId: string;
}

export const EMPTY_GUILD_FORM: GuildFormValues = {
  code: '', name: '', description: '', status: 'Activo', owner: null, reason: '',
};

function fromDetail(detail: GuildDetail): GuildFormValues {
  return {
    code: detail.code, name: detail.name, description: detail.description, status: detail.status,
    owner: personLookup(detail.ownerPersonId, detail.ownerPersonDisplayName), reason: '',
  };
}

function editable(values: GuildFormValues | GuildDetail): GuildUpdateContract {
  return {
    code: values.code.trim(), name: values.name.trim(), description: values.description.trim(),
    status: values.status, ownerPersonId: 'owner' in values ? values.owner!.id : values.ownerPersonId,
  };
}

function toCreateRequest(values: GuildFormValues): SaveAgileStructureDto {
  return {
    ...editable(values), objective: null, validFrom: null, validTo: null, tribeId: null,
    productOwnerPersonId: null, technicalLeadPersonId: null, functionalOwnerPersonId: null,
    sponsorOrganizationUnitId: null, businessProcessIds: [], rowVersion: null,
    reason: values.reason.trim(),
  };
}

function toUpdateRequest(original: GuildDetail, values: GuildFormValues): PatchRequest<GuildUpdateContract> | null {
  const request = buildPartialUpdate(
    editable(original), editable(values), original.rowVersion, values.reason.trim(),
  );
  return request;
}

export const guildFormAdapter: AgileStructureFormAdapter<GuildDetail, GuildFormValues, GuildUpdateContract> = {
  emptyValues: EMPTY_GUILD_FORM, schema: guildFormSchema,
  fromDetail, toCreateRequest, toUpdateRequest,
};
