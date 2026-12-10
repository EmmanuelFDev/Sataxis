import type { Dispatch, SetStateAction } from 'react';
import { Input } from '@/components/ui/input';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { Textarea } from '@/components/ui/textarea';
import { FormLayout } from '@/shared/ui/FormLayout';
import type {
  OrganizationUnitStatus,
  OrganizationUnitTypeFormState,
} from '../../../types/organizationUnitType.types';

export interface OrganizationUnitTypeGeneralTabProps {
  formData: OrganizationUnitTypeFormState;
  setFormData: Dispatch<SetStateAction<OrganizationUnitTypeFormState>>;
  isEditing: boolean;
  canChangeStatus?: boolean;
  errors?: Record<string, string>;
  reasonPolicy?: { mode: 'Hidden' | 'Optional' | 'Required'; requiredByApproval: boolean } | null;
}

export function OrganizationUnitTypeGeneralTab({
  formData,
  setFormData,
  isEditing,
  canChangeStatus = true,
  errors = {},
  reasonPolicy,
}: OrganizationUnitTypeGeneralTabProps) {
  return (
    <FormLayout>
      <FormLayout.Grid cols={2}>
        {/* Nombre */}
        <FormLayout.Item
          label="Nombre"
          required
          htmlFor="out-name"
          error={errors.name}
        >
          <Input
            id="out-name"
            type="text"
            disabled={!isEditing}
            value={formData.name}
            error={Boolean(errors.name)}
            onChange={(e) =>
              setFormData((prev) => ({ ...prev, name: e.target.value }))
            }
            placeholder="Ej: Departamento, División, Área..."
          />
        </FormLayout.Item>

        {/* Código interno */}
        <FormLayout.Item
          label="Código interno"
          required
          htmlFor="out-code"
          error={errors.code}
        >
          <Input
            id="out-code"
            type="text"
            disabled={!isEditing}
            value={formData.code}
            error={Boolean(errors.code)}
            onChange={(e) =>
              setFormData((prev) => ({ ...prev, code: e.target.value }))
            }
            placeholder="Ej: DEPT, DIV, SEC..."
          />
        </FormLayout.Item>
      </FormLayout.Grid>

      <FormLayout.Grid cols={2}>
        {/* Estado */}
        <FormLayout.Item
          label="Estado"
          htmlFor="out-status"
          error={errors.status}
        >
          <CustomSelect
            name="status"
            disabled={!isEditing || !canChangeStatus}
            value={formData.status}
            size="full"
            error={errors.status}
            options={[
              { value: 'Active', label: 'Activo' },
              { value: 'Inactive', label: 'Inactivo' },
            ]}
            onChange={(e) =>
              setFormData((prev) => ({
                ...prev,
                status: e.target.value as OrganizationUnitStatus,
              }))
            }
          />
        </FormLayout.Item>
      </FormLayout.Grid>

      {/* Descripción */}
      <FormLayout.Item
        label="Descripción"
        htmlFor="out-description"
        error={errors.description}
      >
        <Textarea
          id="out-description"
          rows={4}
          disabled={!isEditing}
          value={formData.description}
          error={Boolean(errors.description)}
          onChange={(e) =>
            setFormData((prev) => ({ ...prev, description: e.target.value }))
          }
          placeholder="Descripción detallada del tipo de unidad organizativa..."
        />
      </FormLayout.Item>
      {isEditing && reasonPolicy === null && <p className="text-sm text-secondary-color">No se pudo consultar la regla de Motivo. No se puede guardar hasta resolverlo.</p>}
    </FormLayout>
  );
}
