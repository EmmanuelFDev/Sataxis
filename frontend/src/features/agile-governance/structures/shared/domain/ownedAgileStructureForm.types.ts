import type {
  AgileEntityReference,
  AgileStatus,
} from '@/features/agile-governance/shared/domain/agileCommon.types';

export interface OwnedAgileStructureFormValues {
  code: string;
  name: string;
  description: string;
  status: AgileStatus;
  owner: AgileEntityReference | null;
  reason: string;
}
