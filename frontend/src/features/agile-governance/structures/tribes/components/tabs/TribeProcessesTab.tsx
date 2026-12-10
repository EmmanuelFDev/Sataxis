import type { Dispatch, SetStateAction } from 'react';
import { BusinessProcessDualListSelector } from '@/features/business-processes/components/BusinessProcessDualListSelector';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import type { TribeFormValues } from '../../domain/tribe.types';

export function TribeProcessesTab({
  values,
  setValues,
  isEditing,
}: {
  values: TribeFormValues;
  setValues: Dispatch<SetStateAction<TribeFormValues>>;
  isEditing: boolean;
}) {
  return (
    <AssignmentSectionLayout
      title="Procesos de negocio"
      subtitle="Vincula los procesos de negocio atendidos por esta Tribe."
      className="h-full min-h-0 flex-1 overflow-hidden"
    >
      <div className="flex min-h-0 flex-1 flex-col">
        <BusinessProcessDualListSelector
          label=""
          subtitle={undefined}
          selectedIds={values.businessProcessIds}
          onSelectionChange={businessProcessIds => setValues(previous => ({
            ...previous,
            businessProcessIds,
          }))}
          disabled={!isEditing}
          maxHeight="auto"
          minHeight="auto"
        />
      </div>
    </AssignmentSectionLayout>
  );
}
