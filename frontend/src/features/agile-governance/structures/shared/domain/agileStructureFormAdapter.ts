import type { z } from 'zod';
import type { PatchRequest } from '@/shared/api/partialUpdate';
import type { AgileReasonedFormValues } from '../../../shared/domain/agileCommon.types';
import type { SaveAgileStructureDto } from '../api/agileStructure.contracts';

export interface AgileStructureFormAdapter<
  TDetail,
  TForm extends AgileReasonedFormValues,
  TUpdate extends object,
> {
  emptyValues: TForm;
  schema: z.ZodType<TForm>;
  fromDetail: (detail: TDetail) => TForm;
  toCreateRequest: (values: TForm) => SaveAgileStructureDto;
  toUpdateRequest: (
    original: TDetail,
    values: TForm,
  ) => PatchRequest<TUpdate> | null;
}
