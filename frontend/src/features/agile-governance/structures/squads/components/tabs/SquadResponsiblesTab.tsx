import type { Dispatch, SetStateAction } from 'react';
import { AgilePersonPicker } from '@/features/agile-governance/shared/components/AgilePersonPicker';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { SquadFormValues } from '../../domain/squad.types';

export function SquadResponsiblesTab({
  values,
  setValues,
  isEditing,
  errors,
}: {
  values: SquadFormValues;
  setValues: Dispatch<SetStateAction<SquadFormValues>>;
  isEditing: boolean;
  errors: Record<string, string>;
}) {
  return (
    <FormLayout>
      <FormLayout.Grid cols={2}>
        <FormLayout.Item label="Dueño del Producto" required error={errors.productOwner}>
          <AgilePersonPicker
            value={values.productOwner}
            onChange={productOwner => setValues(previous => ({ ...previous, productOwner }))}
            disabled={!isEditing}
            error={errors.productOwner}
            placeholder="Seleccionar dueño del producto"
          />
        </FormLayout.Item>
        <FormLayout.Item label="Líder técnico" required error={errors.technicalLead}>
          <AgilePersonPicker
            value={values.technicalLead}
            onChange={technicalLead => setValues(previous => ({ ...previous, technicalLead }))}
            disabled={!isEditing}
            error={errors.technicalLead}
            placeholder="Seleccionar líder técnico"
          />
        </FormLayout.Item>
        <FormLayout.Item label="Responsable funcional" error={errors.functionalOwner}>
          <AgilePersonPicker
            value={values.functionalOwner}
            onChange={functionalOwner => setValues(previous => ({ ...previous, functionalOwner }))}
            disabled={!isEditing}
            error={errors.functionalOwner}
            placeholder="Seleccionar responsable funcional"
          />
        </FormLayout.Item>
      </FormLayout.Grid>
    </FormLayout>
  );
}
