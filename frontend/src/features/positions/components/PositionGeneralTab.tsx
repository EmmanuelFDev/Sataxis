import React from 'react';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { PersonSelect } from '@/features/persons/selectors/PersonSelect';
import { FormLayout } from '@/shared/ui/FormLayout';
import { POSITION_STATUS_OPTIONS } from '../constants';
import { translatePositionLevel } from '../domain/positionLaborRolePresentation';
import type { PositionFormValues } from '../domain/types/positionTypes';

export interface PositionGeneralTabProps {
  formData: PositionFormValues;
  setFormData: React.Dispatch<React.SetStateAction<PositionFormValues>>;
  isEditing: boolean;
  isCreate: boolean;
  canEditAttributes?: boolean;
  canActivate?: boolean;
  canDeactivate?: boolean;
  baselineStatus?: string;
  errors?: Record<string, string>;
  reasonPolicy?: { mode: 'Hidden' | 'Optional' | 'Required'; requiredByApproval: boolean } | null;
}

const CRITICALITY_OPTIONS = [
  { value: 'Low', label: 'Baja' },
  { value: 'Medium', label: 'Media' },
  { value: 'High', label: 'Alta' },
  { value: 'Critical', label: 'Crítica' },
];

const STATUS_OPTIONS = POSITION_STATUS_OPTIONS.map((value) => ({
  value,
  label: translatePositionLevel(value),
}));

export function PositionGeneralTab({
  formData,
  setFormData,
  isEditing,
  canEditAttributes = true,
  canActivate = true,
  canDeactivate = true,
  baselineStatus,
  errors = {},
  reasonPolicy,
}: PositionGeneralTabProps) {
  return (
    <FormLayout className="pt-2">
      <FormLayout.Grid cols={2}>
        <FormLayout.Item
          label="Nombre"
          required
          htmlFor="position-name"
          error={errors.name}
        >
          <Input
            id="position-name"
            disabled={!isEditing || !canEditAttributes}
            value={formData.name}
            error={Boolean(errors.name)}
            maxLength={180}
            onChange={(event) =>
              setFormData((current) => ({
                ...current,
                name: event.target.value,
              }))
            }
            placeholder="Ej: Analista de Seguridad Senior"
          />
        </FormLayout.Item>

        <FormLayout.Item
          label="Código"
          required
          htmlFor="position-code"
          error={errors.code}
        >
          <Input
            id="position-code"
            disabled={!isEditing || !canEditAttributes}
            value={formData.code}
            error={Boolean(errors.code)}
            maxLength={64}
            onChange={(event) =>
              setFormData((current) => ({
                ...current,
                code: event.target.value,
              }))
            }
            placeholder="Ej: POS-ANALISTA-SEG"
          />
        </FormLayout.Item>
      </FormLayout.Grid>

      <FormLayout.Grid cols={2}>
        <FormLayout.Item
          label="Criticidad"
          required
          htmlFor="position-criticality"
          error={errors.criticality}
        >
          <CustomSelect
            name="criticality"
            disabled={!isEditing || !canEditAttributes}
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
          htmlFor="position-status"
          error={errors.status}
        >
          <CustomSelect
            name="status"
            disabled={!isEditing || !(canActivate || canDeactivate)}
            value={formData.status}
            size="full"
            error={errors.status}
            options={STATUS_OPTIONS.filter(option => option.value === formData.status || option.value === baselineStatus
              || (option.value === 'Active' ? canActivate : canDeactivate))}
            onChange={(e) =>
              setFormData((current) => ({
                ...current,
                status: String(e.target.value || 'Active'),
              }))
            }
          />
        </FormLayout.Item>
      </FormLayout.Grid>

      <FormLayout.Grid cols={2}>
        <FormLayout.Item label="Responsable" htmlFor="position-responsible" error={errors.responsiblePersonId}>
          <PersonSelect
            id="position-responsible"
            disabled={!isEditing || !canEditAttributes}
            value={formData.responsiblePersonId ?? ''}
            selectedLabel={formData.responsiblePersonName ?? undefined}
            error={errors.responsiblePersonId}
            onChange={(personId, person) => setFormData(current => ({
              ...current,
              responsiblePersonId: personId || null,
              responsiblePersonName: person?.fullName ?? null,
            }))}
          />
        </FormLayout.Item>
      </FormLayout.Grid>

      <FormLayout.Item
        label="Descripción"
        htmlFor="position-description"
        error={errors.description}
      >
        <Textarea
          id="position-description"
          disabled={!isEditing || !canEditAttributes}
          value={formData.description}
          error={Boolean(errors.description)}
          rows={3}
          onChange={(event) =>
            setFormData((current) => ({
              ...current,
              description: event.target.value,
            }))
          }
          placeholder="Descripción operativa del cargo..."
        />
      </FormLayout.Item>
      {isEditing && reasonPolicy === null && <p className="text-sm text-secondary-color">No se pudo consultar la regla de Motivo. No se puede guardar hasta resolverlo.</p>}

    </FormLayout>
  );
}
