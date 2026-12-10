import React from 'react';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { LaborRoleFormValues } from '../domain/laborRoleTypes';
import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';

export interface LaborRoleGeneralTabProps {
  formData: LaborRoleFormValues;
  setFormData: React.Dispatch<React.SetStateAction<LaborRoleFormValues>>;
  isEditing: boolean;
  isCreate: boolean;
  errors?: Record<string, string>;
}

const CRITICALITY_OPTIONS = [
  { value: 'Low', label: 'Baja' },
  { value: 'Medium', label: 'Media' },
  { value: 'High', label: 'Alta' },
  { value: 'Critical', label: 'Crítica' },
];

const STATUS_OPTIONS = [
  { value: 'Active', label: 'Activo' },
  { value: 'Inactive', label: 'Inactivo' },
];

export function LaborRoleGeneralTab({
  formData,
  setFormData,
  isEditing,
  isCreate,
  errors = {},
}: LaborRoleGeneralTabProps) {
  const permissions = useCatalogPermissions('LaborRole');
  const statusOptions = STATUS_OPTIONS.filter(option => isCreate || option.value === formData.status
    || (option.value === 'Active' ? permissions.activate : permissions.deactivate));
  return (
    <FormLayout className="pt-0">
      <FormLayout.Grid cols={2}>
        <FormLayout.Item
          label="Nombre"
          required
          htmlFor="labor-role-name"
          error={errors.name}
        >
          <Input
            id="labor-role-name"
            disabled={!isEditing}
            value={formData.name}
            error={Boolean(errors.name)}
            maxLength={100}
            onChange={(event) =>
              setFormData((current) => ({
                ...current,
                name: event.target.value,
              }))
            }
            placeholder="Ej: Administrador de Base de Datos"
          />
        </FormLayout.Item>

        <FormLayout.Item
          label="Código"
          required
          htmlFor="labor-role-code"
          error={errors.code}
        >
          <Input
            id="labor-role-code"
            disabled={!isEditing}
            value={formData.code}
            error={Boolean(errors.code)}
            maxLength={50}
            onChange={(event) =>
              setFormData((current) => ({
                ...current,
                code: event.target.value,
              }))
            }
            placeholder="Ej: ROL-AUDITOR"
          />
        </FormLayout.Item>
      </FormLayout.Grid>

      <FormLayout.Grid cols={2}>
        <FormLayout.Item
          label="Criticidad"
          required
          htmlFor="labor-role-criticality"
          error={errors.criticality}
        >
          <CustomSelect
            name="criticality"
            disabled={!isEditing}
            value={formData.criticality}
            size="full"
            error={errors.criticality}
            options={CRITICALITY_OPTIONS}
            onChange={(e) =>
              setFormData((current) => ({
                ...current,
                criticality: String(e.target.value || 'Medium'),
              }))
            }
          />
        </FormLayout.Item>

        <FormLayout.Item
          label="Estado"
          required
          htmlFor="labor-role-status"
          error={errors.status}
        >
          <CustomSelect
            name="status"
            disabled={!isEditing || statusOptions.length < 2}
            value={formData.status}
            size="full"
            error={errors.status}
            options={statusOptions}
            onChange={(e) =>
              setFormData((current) => ({
                ...current,
                status: String(e.target.value || 'Active'),
              }))
            }
          />
        </FormLayout.Item>
      </FormLayout.Grid>

      <FormLayout.Item
        label="Descripción"
        htmlFor="labor-role-description"
        error={errors.description}
      >
        <Textarea
          id="labor-role-description"
          disabled={!isEditing}
          value={formData.description}
          error={Boolean(errors.description)}
          rows={3}
          onChange={(event) =>
            setFormData((current) => ({
              ...current,
              description: event.target.value,
            }))
          }
          placeholder="Descripción de responsabilidades y alcance funcional del rol laboral..."
        />
      </FormLayout.Item>
    </FormLayout>
  );
}
