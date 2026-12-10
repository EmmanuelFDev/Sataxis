import { LabeledCheckbox } from '@/components/ui/checkbox';
import { Label } from '@/components/ui/label';
import type { LabItemFormState } from '../../../types/labItem.types';

export interface LabConfigTabProps {
  formData: LabItemFormState;
  setFormData: React.Dispatch<React.SetStateAction<LabItemFormState>>;
  isEditing: boolean;
}

export function LabConfigTab({
  formData,
  setFormData,
  isEditing,
}: LabConfigTabProps) {
  return (
    <div className="flex flex-col gap-3.5 pt-4">
      <Label className="text-[10px] uppercase text-placeholder-color font-semibold tracking-wider mb-0.5">
        Opciones de Notificación
      </Label>
      <LabeledCheckbox
        id="notify-team"
        label="Notificar e-mail al equipo asignado"
        checked={formData.notifyTeam}
        disabled={!isEditing}
        onCheckedChange={(checked) => setFormData((prev) => ({ ...prev, notifyTeam: !!checked }))}
      />

      <LabeledCheckbox
        id="is-critical"
        label="Marcar como tarea crítica de alta prioridad"
        checked={formData.isCritical}
        disabled={!isEditing}
        onCheckedChange={(checked) => setFormData((prev) => ({ ...prev, isCritical: !!checked }))}
      />
    </div>
  );
}
