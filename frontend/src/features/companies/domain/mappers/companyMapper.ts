import type {
  Company,
  CompanyForm,
  CompanySavePayload,
} from "../types/companyTypes";
import type { EntityId } from "@/shared/entityId";

export interface CompanyDto {
  id: EntityId;
  code?: string;
  name?: string;
  legalName?: string;
  taxId?: string | null;
  description?: string;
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

export function mapCompany(dto: CompanyDto): Company {
  const id = dto.id;
  if (!id) throw new Error("La Empresa no tiene un identificador válido.");
  return {
    id,
    code: dto.code ?? "",
    name: dto.name ?? "",
    legalName: dto.legalName ?? "",
    taxId: dto.taxId ?? "",
    description: dto.description ?? "",
    createdAt: dto.createdAt,
    createdBy: dto.createdBy,
    updatedAt: dto.updatedAt,
    updatedBy: dto.updatedBy,
    deletedAt: dto.deletedAt,
    deletedBy: dto.deletedBy,
    isDeleted: dto.isDeleted,
    creationPending: dto.creationPending,
    rowVersion: dto.rowVersion,
  };
}

export function mapCompanyToForm(company: Company | null): CompanyForm {
  return {
    name: company?.name ?? "",
    legalName: company?.legalName ?? "",
    taxId: company?.taxId ?? "",
    description: company?.description ?? "",
  };
}

export function mapCompanyFormToPayload(
  company: Company | null,
  form: CompanyForm,
): CompanySavePayload {
  return {
    code: company?.code || "EMPRESA",
    name: form.name.trim(),
    legalName: form.legalName.trim(),
    taxId: form.taxId.trim() || null,
    description: form.description.trim(),
  };
}
