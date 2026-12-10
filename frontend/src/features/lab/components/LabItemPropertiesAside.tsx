import { DetailProperties } from '@/shared/ui/SplitLayout/DetailProperties';
import type { LabItemFormState } from '../types/labItem.types';

export interface LabItemPropertiesAsideProps {
  formData: LabItemFormState;
  isEditing?: boolean;
}

export function LabItemPropertiesAside({ formData }: LabItemPropertiesAsideProps) {
  return (
    <DetailProperties>
      <DetailProperties.Section title="Propiedades">
        <DetailProperties.Item
          icon={<span className="w-2 h-2 rounded-full bg-emerald-500 ring-4 ring-emerald-50" />}
        >
          En Revisión
        </DetailProperties.Item>
        <DetailProperties.Item
          icon={
            <svg className="w-3.5 h-3.5 text-placeholder-color" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
              <path d="M12 20V10M18 20V4M6 20v-4" />
            </svg>
          }
        >
          Prioridad {formData.priority}
        </DetailProperties.Item>
        <DetailProperties.Item
          icon={
            <div className="w-4 h-4 rounded-full bg-emerald-600 text-white flex items-center justify-center text-[9px] font-bold">
              ZB
            </div>
          }
        >
          Zara Bauch
        </DetailProperties.Item>
        <DetailProperties.Item
          icon={
            <svg className="w-3.5 h-3.5 text-placeholder-color" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
              <path d="m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3Z" />
            </svg>
          }
        >
          Estimación: S
        </DetailProperties.Item>
        <DetailProperties.Item
          icon={
            <svg className="w-3.5 h-3.5 text-placeholder-color" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
              <path d="M5 3v18l7-5 7 5V3z" />
            </svg>
          }
        >
          Ciclo 70
        </DetailProperties.Item>
      </DetailProperties.Section>

      <DetailProperties.Section title="Etiquetas">
        <div className="flex flex-wrap gap-1.5 items-center">
          <DetailProperties.Pill type="regular" variant="transparent" showIcon glowColor="rose">
            {formData.badge || 'Bug'}
          </DetailProperties.Pill>
          <DetailProperties.Pill type="regular" variant="transparent" showIcon glowColor="slate">
            iOS
          </DetailProperties.Pill>
          <DetailProperties.Pill
            type="regular"
            variant="transparent"
            className="w-5 h-5 rounded-full border border-dashed text-placeholder-color hover:border-gray-500 hover:text-slate-700 flex items-center justify-center text-xs transition-colors cursor-pointer"
          >
            +
          </DetailProperties.Pill>
        </div>
      </DetailProperties.Section>

      <DetailProperties.Section title="Proyecto">
        <div className="flex flex-col gap-1 text-slate-700">
          <div className="flex items-center gap-2 font-medium">
            <span className="text-rose-500">🚩</span>
            <span>Website redesign</span>
          </div>
          <div className="flex items-center gap-2 pl-4 text-slate-500 text-xs">
            <span className="text-slate-300">└</span>
            <span>Design complete</span>
          </div>
        </div>
      </DetailProperties.Section>
    </DetailProperties>
  );
}
