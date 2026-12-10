import { api } from "../../../services/api";
import {
  mapCompany,
  mapCompanyFormToPayload,
  mapCompanyToForm,
  type CompanyDto,
} from "../domain/mappers/companyMapper";
import type { Company, CompanyForm } from "../domain/types/companyTypes";
import { buildPartialUpdate } from "@/shared/api/partialUpdate";
import type { AccessChangeTaskDto } from '@/features/access-change-tasks/api/accessChangeTasks.dto';
import type { AccessChangeTask } from '@/features/access-change-tasks/domain/accessChangeTask.types';
import { mapAccessChangeTask } from '@/features/access-change-tasks/domain/accessChangeTask.mapper';

interface CompanySaveResponse extends CompanyDto {
  governedTask: AccessChangeTaskDto | null;
}

export interface CompanySaveResult {
  company: Company;
  task: AccessChangeTask | null;
}

export async function getCompany(): Promise<Company | null> {
  const result = await api.list<CompanyDto>("companies", 1, 10);
  return result.items[0] ? mapCompany(result.items[0]) : null;
}

export async function saveCompany(company: Company, form: CompanyForm, reason = ''): Promise<CompanySaveResult> {
  const payload = mapCompanyFormToPayload(company, form);
  const patch = buildPartialUpdate(
    mapCompanyFormToPayload(company, mapCompanyToForm(company)), payload, company.rowVersion, reason.trim() || null,
  );
  if (!patch) return { company, task: null };
  const result = await api.raw<CompanySaveResponse>(`/api/companies/${company.id}`, {
    method: "PATCH", body: JSON.stringify(patch),
  });
  return { company: mapCompany(result), task: result.governedTask ? mapAccessChangeTask(result.governedTask) : null };
}
