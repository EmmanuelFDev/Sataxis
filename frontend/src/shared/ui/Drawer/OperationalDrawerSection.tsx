import type { LabelAccordionProps } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { LabelAccordion } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { cn } from '@/lib/utils';

/**
 * Sección canónica del cuerpo de un drawer operativo.
 * El espaciado y el separador pertenecen a la sección, no al gap de su contenedor.
 */
export function OperationalDrawerSection({ className, ...props }: LabelAccordionProps) {
  return <div
    data-operational-drawer-section="true"
    className={cn(
      'border-b border-soft py-5 first:pt-0 last:border-b-0 last:pb-0',
      className,
    )}
  >
    <LabelAccordion {...props} />
  </div>;
}

export default OperationalDrawerSection;
