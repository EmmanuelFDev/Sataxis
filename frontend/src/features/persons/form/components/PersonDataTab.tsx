import { useResourcePermission } from '@/features/auth/AuthContext';
import React, { useContext } from 'react';
import { format, parseISO } from 'date-fns';
import { DatePicker } from '@/components/ui/DatePicker';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import { FormLayout } from '@/shared/ui/FormLayout';
import { DetailPanelFooter } from '@/shared/ui/SplitLayout/DetailPanelFooter';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import type { PersonFormValues } from '../domain/personFormTypes';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import {
  type GovernedOperationSummary,
} from '@/shared/governed-operations/governedOperationSchema';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { CostCenterSelect } from '@/features/cost-centers/components/CostCenterSelect';
import { systemLocalDateTimeToUtc, useSystemTimeZone, utcToSystemDateTimeInput } from '@/services/systemTimeZone';
import { canonicalPersonStatus, formatPersonStatus, PERSON_STATUS_OPTIONS } from '../domain/personPresentation';
import { usePersonPermissions } from '../../domain/usePersonPermissions';

export interface PersonDataTabProps {
  formData: PersonFormValues;
  setFormData: React.Dispatch<React.SetStateAction<PersonFormValues>>;
  isEditing: boolean;
  isCreate: boolean;
  errors?: Record<string, string>;
  onSave?: () => Promise<boolean | void> | boolean | void;
  onCancel?: () => void;
  isSaving?: boolean;
  saveLabel?: string;
  cancelLabel?: string;
  showFooter?: boolean;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}

export function PersonDataTab({
  formData,
  setFormData,
  isEditing,
  isCreate,
  errors = {},
  onSave,
  onCancel,
  isSaving = false,
  saveLabel = 'Guardar cambios',
  cancelLabel,
  showFooter = true,
  governedOperations = [],
  pendingOperations,
}: PersonDataTabProps) {
  const splitCtx = useContext(SplitLayoutContext);
  const permissions = usePersonPermissions();
  const canEditData = isEditing && (isCreate || permissions.update);
  const canChangeCostCenter = useResourcePermission('CostCenter.UpdateMembership');
  const status = canonicalPersonStatus(formData.employmentStatus);
  const { data: timeZone } = useSystemTimeZone(!isCreate && status === 'Terminated');
  const zone = timeZone?.ianaId ?? 'UTC';
  const unknownStatusValue = formData.employmentStatus || '__empty';
  const knownStatusOptions = PERSON_STATUS_OPTIONS.filter(option => isCreate ? option.value !== 'Terminated'
    : option.value === status || (option.value === 'Active' ? permissions.activate : permissions.deactivate));
  const statusOptions = status ? knownStatusOptions : [
    ...knownStatusOptions,
    { value: unknownStatusValue, label: formatPersonStatus(formData.employmentStatus) },
  ];

  const effectiveCancelLabel = cancelLabel ?? (isEditing ? 'Cancelar' : 'Cerrar');
  const handleCancel = () => {
    if (onCancel) {
      onCancel();
    } else if (splitCtx?.onCloseDetail) {
      splitCtx.onCloseDetail();
    }
  };

  return (
    <div className="flex flex-1 flex-col justify-between min-h-full -m-3">
      <div className="flex flex-1 flex-col gap-5 p-3">
        <FormLayout className="pt-0">


          <FormLayout.Grid cols={2}>
            <FormLayout.Item
              label="Nombre"
              required
              htmlFor="person-firstName"
              error={errors.firstName}
            >
              <Input
                id="person-firstName"
                disabled={!canEditData}
                value={formData.firstName}
                error={Boolean(errors.firstName)}
                maxLength={256}
                onChange={(event) =>
                  setFormData((current) => ({
                    ...current,
                    firstName: event.target.value,
                  }))
                }
                placeholder="Nombre de la identidad"
              />
            </FormLayout.Item>

            <FormLayout.Item
              label="Apellido"
              required
              htmlFor="person-lastName"
              error={errors.lastName}
            >
              <Input
                id="person-lastName"
                disabled={!canEditData}
                value={formData.lastName}
                error={Boolean(errors.lastName)}
                maxLength={256}
                onChange={(event) =>
                  setFormData((current) => ({
                    ...current,
                    lastName: event.target.value,
                  }))
                }
                placeholder="Apellido de la identidad"
              />
            </FormLayout.Item>
          </FormLayout.Grid>


          <FormLayout.Grid cols={2}>
            <FormLayout.Item
              label="Legajo / ID empleado"
              required
              htmlFor="person-employeeNumber"
              error={errors.employeeNumber}
            >
              <Input
                id="person-employeeNumber"
                disabled={!canEditData}
                value={formData.employeeNumber}
                error={Boolean(errors.employeeNumber)}
                maxLength={50}
                onChange={(event) =>
                  setFormData((current) => ({
                    ...current,
                    employeeNumber: event.target.value,
                  }))
                }
                placeholder="Ej: LEG-1029"
              />
            </FormLayout.Item>

            <FormLayout.Item
              label="Correo electrónico"
              required
              htmlFor="person-email"
              error={errors.email}
            >
              <Input
                id="person-email"
                type="email"
                disabled={!canEditData}
                value={formData.email}
                error={Boolean(errors.email)}
                maxLength={320}
                onChange={(event) =>
                  setFormData((current) => ({
                    ...current,
                    email: event.target.value,
                  }))
                }
                placeholder="usuario@empresa.com"
              />
            </FormLayout.Item>
          </FormLayout.Grid>

          <FormLayout.Grid cols={2}>

            <FormLayout.Item
              label="Documento"
              htmlFor="person-documentNumber"
              error={errors.documentNumber}
            >
              <Input
                id="person-documentNumber"
                disabled={!canEditData}
                value={formData.documentNumber}
                maxLength={30}
                onChange={(event) =>
                  setFormData((current) => ({
                    ...current,
                    documentNumber: event.target.value,
                  }))
                }
                placeholder="Ej: 35.123.456"
              />
            </FormLayout.Item>

            <FormLayout.Item
              label="Estado"
              htmlFor="person-employmentStatus"
              error={errors.employmentStatus}
            >
              <CustomSelect
                name="employmentStatus"
                disabled={!isEditing || (!isCreate && !permissions.activate && !permissions.deactivate)}
                value={status ?? unknownStatusValue}
                size="full"
                error={errors.employmentStatus}
                options={statusOptions}
                onChange={(event) => {
                  const value = canonicalPersonStatus(event.target.value);
                  if (value) setFormData(current => ({ ...current, employmentStatus: value }));
                }}
              />
            </FormLayout.Item>
          </FormLayout.Grid>

          {!isCreate && status === 'Terminated' && (
            <FormLayout.Grid cols={2}>
              <FormLayout.Item label="Fecha de baja" htmlFor="person-terminationDate" error={errors.terminationDate}>
                <DatePicker
                  id="person-terminationDate"
                  disabled={!timeZone || !(canEditData || (isEditing && permissions.deactivate))}
                  value={formData.terminationDate ? parseISO(utcToSystemDateTimeInput(formData.terminationDate, zone).slice(0, 10)) : undefined}
                  toDate={parseISO(utcToSystemDateTimeInput(new Date(), zone).slice(0, 10))}
                  formatPattern="dd/MM/yyyy"
                  placeholder="Elegir fecha de baja"
                  error={Boolean(errors.terminationDate)}
                  onChange={date => {
                    const terminationDate = date ? systemLocalDateTimeToUtc(`${format(date, 'yyyy-MM-dd')}T00:00`, zone) : '';
                    setFormData(current => ({ ...current, terminationDate }));
                  }}
                />
              </FormLayout.Item>
            </FormLayout.Grid>
          )}

          <FormLayout.Grid cols={2}>
            <FormLayout.Item
              label="Origen"
              htmlFor="person-source"
              error={errors.source}
            >
              <Input
                id="person-source"
                disabled={true}
                value={formData.source}
                maxLength={50}
                onChange={(event) =>
                  setFormData((current) => ({
                    ...current,
                    source: event.target.value,
                  }))
                }
                placeholder="Manual"
              />
            </FormLayout.Item>

            <FormLayout.Item
              label="Centro de costo principal"
              htmlFor="person-costCenterId"
              error={errors.costCenterId}
            >
              <CostCenterSelect
                value={formData.costCenterId}
                onChange={costCenterId => setFormData(current => ({ ...current, costCenterId }))}
                disabled={!canEditData || !canChangeCostCenter}
                error={errors.costCenterId}
              />
            </FormLayout.Item>
          </FormLayout.Grid>

          <FormLayout.Item
            label="Notas"
            htmlFor="person-notes"
            error={errors.notes}
          >
            <Textarea
              id="person-notes"
              disabled={!canEditData}
              value={formData.notes}
              rows={3}
              onChange={(event) =>
                setFormData((current) => ({
                  ...current,
                  notes: event.target.value,
                }))
              }
              placeholder="Información adicional relevante de la identidad..."
            />
          </FormLayout.Item>
        </FormLayout>

        <OperationalAlerts
          governedOperations={governedOperations}
          pendingOperations={pendingOperations}
        />
      </div>

      {showFooter && (
        <DetailPanelFooter
          onSave={onSave ? () => void onSave() : undefined}
          onCancel={handleCancel}
          cancelLabel={effectiveCancelLabel}
          saveLabel={saveLabel}
          showSave={isEditing}
          isSaving={isSaving}
          className="mt-auto shrink-0"
        />
      )}
    </div>
  );
}

export default PersonDataTab;
