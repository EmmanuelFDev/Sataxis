import type { CompanyForm } from "../types/companyTypes";

export function getCompanyValidationMessage(form: CompanyForm) {
  return form.name.trim() ? null : "El nombre de la empresa es obligatorio.";
}
