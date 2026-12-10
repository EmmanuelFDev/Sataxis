import type { FormEvent } from "react";
import type { CompanyForm } from "../domain/types/companyTypes";
import { CompanyInfoForm } from "./CompanyInfoForm";

interface CompanyInfoDialogProps {
  form: CompanyForm;
  open: boolean;
  saving: boolean;
  onChange: (field: keyof CompanyForm, value: string) => void;
  onClose: () => void;
  onSubmit: (event: FormEvent) => void;
}

export function CompanyInfoDialog(props: CompanyInfoDialogProps) {
  if (!props.open) return null;

  return (
    <div className="modalBackdrop" role="dialog" aria-modal="true">
      <CompanyInfoForm
        form={props.form}
        onChange={props.onChange}
      />
    </div>
  );
}
