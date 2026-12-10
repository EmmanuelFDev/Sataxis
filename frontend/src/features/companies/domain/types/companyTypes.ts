import type { EntityId } from "@/shared/entityId";

export interface Company {
  id: EntityId;
  code: string;
  name: string;
  legalName: string;
  taxId: string;
  description: string;
  createdAt?: string;
  createdBy?: string | null;
  updatedAt?: string | null;
  updatedBy?: string | null;
  deletedAt?: string | null;
  deletedBy?: string | null;
  isDeleted?: boolean;
  creationPending?: boolean;
  rowVersion?: string;
}

export interface CompanyForm {
  name: string;
  legalName: string;
  taxId: string;
  description: string;
}

export interface CompanySavePayload {
  code: string;
  name: string;
  legalName: string;
  taxId: string | null;
  description: string;
}
