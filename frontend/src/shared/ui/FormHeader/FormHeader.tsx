import { type ReactNode } from 'react';
import { cn } from '@/lib/utils';
import { Title, Subtitle, type TitleProps, type SubtitleProps } from '../Typography';

export interface FormHeaderProps {
  title?: ReactNode;
  subtitle?: ReactNode;
  description?: ReactNode;
  actions?: ReactNode;
  className?: string;
  titleClassName?: string;
  subtitleClassName?: string;
  titleAs?: TitleProps['as'];
  subtitleAs?: SubtitleProps['as'];
  titleSize?: TitleProps['size'];
  subtitleSize?: SubtitleProps['size'];
}

/**
 * Componente reutilizable para duplas de Título y Subtítulo en formularios, selectores y secciones.
 * Garantiza selección de texto y copiado habilitado incluso en contenedores con select-none o deshabilitados.
 */
export function FormHeader({
  title,
  subtitle,
  description,
  actions,
  className,
  titleClassName,
  subtitleClassName,
  titleAs = 'h3',
  subtitleAs = 'p',
  titleSize = 'sm',
  subtitleSize = 'sm',
}: FormHeaderProps) {
  const effectiveSubtitle = subtitle ?? description;
  if (!title && !effectiveSubtitle) return null;

  return (
    <div
      className={cn('flex flex-col gap-0.5 select-text cursor-text pointer-events-auto', className)}
      style={{ userSelect: 'text', WebkitUserSelect: 'text' }}
    >
      {title && (
        <div className="flex items-center justify-between gap-2 select-text cursor-text pointer-events-auto">
          <Title
            as={titleAs}
            size={titleSize}
            className={cn('select-text cursor-text', titleClassName)}
          >
            {title}
          </Title>
          {actions && <div className="shrink-0">{actions}</div>}
        </div>
      )}
      {effectiveSubtitle && (
        <Subtitle
          as={subtitleAs}
          size={subtitleSize}
          className={cn('select-text cursor-text', subtitleClassName)}
        >
          {effectiveSubtitle}
        </Subtitle>
      )}
    </div>
  );
}

export default FormHeader;
