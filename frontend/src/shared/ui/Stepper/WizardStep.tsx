import { type ReactNode } from 'react';

export interface WizardStepProps {
  /** Identificador único del paso */
  id: string | number;
  /** Título principal del paso */
  title: string;
  /** Subtítulo o descripción secundaria */
  description?: string;
  /** Icono personalizado del paso */
  icon?: ReactNode;
  /** Badge o etiqueta de estado opcional */
  badge?: ReactNode;
  /** Si el paso es opcional */
  optional?: boolean;
  /** Si el paso está completado */
  completed?: boolean;
  /** Contenido JSX del paso */
  children: ReactNode;
}

/**
 * Componente declarativo auxiliar para definir los pasos dentro de `<Wizard>`.
 */
export function WizardStep(_props: WizardStepProps) {
  return null;
}
