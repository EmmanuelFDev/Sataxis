import { LabeledCheckbox } from '@/components/ui/checkbox';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { Textarea } from '@/components/ui/textarea';
import { FormLayout } from '@/shared/ui/FormLayout';
import { ThinkingState } from '@/shared/ui/ThinkingState';
import type { LabItemFormState, LabItemPriority } from '../../../types/labItem.types';

export interface LabDetailsTabProps {
  formData: LabItemFormState;
  setFormData: React.Dispatch<React.SetStateAction<LabItemFormState>>;
  isEditing: boolean;
}

export function LabDetailsTab({
  formData,
  setFormData,
  isEditing,
}: LabDetailsTabProps) {
  return (
    <FormLayout>
      <FormLayout.Item label="Descripción" htmlFor="task-desc">
        <Textarea
          id="task-desc"
          rows={3}
          value={formData.description}
          disabled={!isEditing}
          onChange={(e) => setFormData((prev) => ({ ...prev, description: e.target.value }))}
          placeholder="Describe los requerimientos..."
        />
      </FormLayout.Item>

      <FormLayout.Grid cols={2}>
        <FormLayout.Item label="Prioridad" htmlFor="task-priority">
          <CustomSelect
            name="priority"
            value={formData.priority}
            disabled={!isEditing}
            size="full"
            options={[
              { value: 'Alta', label: 'Alta' },
              { value: 'Media', label: 'Media' },
              { value: 'Baja', label: 'Baja' },
            ]}
            onChange={(e) => setFormData((prev) => ({ ...prev, priority: e.target.value as LabItemPriority }))}
          />
        </FormLayout.Item>

        <FormLayout.Item label="Categoría" htmlFor="task-category">
          <CustomSelect
            name="badge"
            value={formData.badge}
            disabled={!isEditing}
            size="full"
            options={[
              { value: 'Bug', label: 'Bug' },
              { value: 'Feature', label: 'Feature' },
              { value: 'Security', label: 'Security' },
            ]}
            onChange={(e) => setFormData((prev) => ({ ...prev, badge: e.target.value }))}
          />
        </FormLayout.Item>
      </FormLayout.Grid>

      <FormLayout.Item label="Opciones Adicionales">
        <div className="flex flex-col gap-2 pt-1">
          <LabeledCheckbox
            id="task-notify"
            label="Notificar al equipo asignado al guardar cambios"
            checked={formData.notifyTeam}
            disabled={!isEditing}
            onCheckedChange={(checked) => setFormData((prev) => ({ ...prev, notifyTeam: !!checked }))}
          />
          <LabeledCheckbox
            id="task-critical"
            label="Marcar como tarea crítica de alta prioridad"
            checked={formData.isCritical}
            disabled={!isEditing}
            onCheckedChange={(checked) => setFormData((prev) => ({ ...prev, isCritical: !!checked }))}
          />
        </div>
      </FormLayout.Item>

      <section className="mt-3 pt-3 border-t border-soft flex flex-col gap-2.5">
        <div className="flex flex-col gap-0.5">
          <FormLayout.Title>AI Trace de Diagnóstico</FormLayout.Title>
          <FormLayout.Subtitle>Validación automatizada de identidades y reglas SoD</FormLayout.Subtitle>
        </div>
        <ThinkingState
          variant="Steps"
          doneLabel="Análisis de identidad completado"
          rows={[
            { primary: 'Verificación de cuentas Active Directory' },
            { primary: 'Validación de políticas de segregación SoD', secondary: 'Sin conflictos' },
          ]}
        />
      </section>
    </FormLayout>
  );
}
