import { Input } from "@/components/ui/input";
import { Textarea } from "@/components/ui/textarea";
import { FormLayout } from "@/shared/ui/FormLayout";
import { Tab, Tabs } from "@/shared/ui/Tabs/Tabs";
import type { CompanyForm as CompanyFormValues } from "../domain/types/companyTypes";

export interface CompanyInfoFormProps {
  form: CompanyFormValues;
  errors?: Record<string, string>;
  onChange: (field: keyof CompanyFormValues, value: string) => void;
  reason?: string;
  reasonError?: string;
  reasonPolicy?: { mode: 'Hidden' | 'Optional' | 'Required'; requiredByApproval: boolean } | null;
  showReasonPolicyWarning?: boolean;
  onReasonChange?: (reason: string) => void;
}

export function CompanyInfoForm({
  form,
  errors = {},
  onChange,
  reasonPolicy,
  showReasonPolicyWarning = false,
}: CompanyInfoFormProps) {
  return (
    <Tabs defaultValue="datos" alwaysShowHeader>
      <Tab name="datos" label="Datos generales">
        <FormLayout className="pt-0">
          <FormLayout.Grid cols={2}>
            <FormLayout.Item
              label="Nombre"
              required
              htmlFor="company-name"
              error={errors.name}
            >
              <Input
                id="company-name"
                value={form.name}
                onChange={(event) => onChange("name", event.target.value)}
                placeholder="Nombre de la empresa"
                required
                error={errors.name}
                className="disabled:cursor-default"
              />
            </FormLayout.Item>

            <FormLayout.Item
              label="Razón social"
              htmlFor="company-legalName"
              error={errors.legalName}
            >
              <Input
                id="company-legalName"
                value={form.legalName}
                onChange={(event) => onChange("legalName", event.target.value)}
                placeholder="Razón social (opcional)"
                error={errors.legalName}
                className="disabled:cursor-default"
              />
            </FormLayout.Item>
          </FormLayout.Grid>

          <FormLayout.Item
            label="CUIT / Identificación fiscal"
            htmlFor="company-taxId"
            error={errors.taxId}
          >
            <Input
              id="company-taxId"
              value={form.taxId}
              onChange={(event) => onChange("taxId", event.target.value)}
              placeholder="XX-XXXXXXXX-X"
              error={errors.taxId}
              className="disabled:cursor-default"
            />
          </FormLayout.Item>
          <FormLayout.Item
            label="Notas / descripción"
            htmlFor="company-description"
            error={errors.description}
          >
            <Textarea
              id="company-description"
              rows={4}
              value={form.description}
              onChange={(event) => onChange("description", event.target.value)}
              placeholder="Domicilio, país, responsables, área dueña del proceso u observaciones generales."
              error={errors.description}
              className="disabled:cursor-default"
            />
          </FormLayout.Item>
          {showReasonPolicyWarning && reasonPolicy === null && <p className="text-sm text-secondary-color">No se pudo consultar la regla de Motivo. No se puede guardar hasta resolverlo.</p>}
        </FormLayout>
      </Tab>
    </Tabs>
  );
}

export default CompanyInfoForm;
