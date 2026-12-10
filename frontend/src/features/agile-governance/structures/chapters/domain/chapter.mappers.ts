import { buildPartialUpdate, type PatchRequest } from '@/shared/api/partialUpdate';
import type { SaveAgileStructureDto } from '../../shared/api/agileStructure.contracts';
import type { AgileStructureFormAdapter } from '../../shared/domain/agileStructureFormAdapter';
import { personLookup } from '../../shared/domain/agileStructureFormSupport';
import { chapterFormSchema } from './chapter.schema';
import type { ChapterDetail, ChapterFormValues } from './chapter.types';

interface ChapterUpdateContract {
  code: string;
  name: string;
  description: string;
  status: 'Activo' | 'Inactivo';
  ownerPersonId: string;
}

export const EMPTY_CHAPTER_FORM: ChapterFormValues = {
  code: '', name: '', description: '', status: 'Activo', owner: null, reason: '',
};

function fromDetail(detail: ChapterDetail): ChapterFormValues {
  return {
    code: detail.code, name: detail.name, description: detail.description, status: detail.status,
    owner: personLookup(detail.ownerPersonId, detail.ownerPersonDisplayName), reason: '',
  };
}

function editable(values: ChapterFormValues | ChapterDetail): ChapterUpdateContract {
  return {
    code: values.code.trim(), name: values.name.trim(), description: values.description.trim(),
    status: values.status, ownerPersonId: 'owner' in values ? values.owner!.id : values.ownerPersonId,
  };
}

function toCreateRequest(values: ChapterFormValues): SaveAgileStructureDto {
  return {
    ...editable(values), objective: null, validFrom: null, validTo: null, tribeId: null,
    productOwnerPersonId: null, technicalLeadPersonId: null, functionalOwnerPersonId: null,
    sponsorOrganizationUnitId: null, businessProcessIds: [], rowVersion: null,
    reason: values.reason.trim(),
  };
}

function toUpdateRequest(original: ChapterDetail, values: ChapterFormValues): PatchRequest<ChapterUpdateContract> | null {
  const request = buildPartialUpdate(
    editable(original), editable(values), original.rowVersion, values.reason.trim(),
  );
  return request;
}

export const chapterFormAdapter: AgileStructureFormAdapter<ChapterDetail, ChapterFormValues, ChapterUpdateContract> = {
  emptyValues: EMPTY_CHAPTER_FORM, schema: chapterFormSchema,
  fromDetail, toCreateRequest, toUpdateRequest,
};
