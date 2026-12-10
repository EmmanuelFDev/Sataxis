import type { ReactNode } from 'react';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useContext } from 'react';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';

export interface FullscreenFormHeaderProps {
  title: ReactNode;
  description?: ReactNode;
  icon: ReactNode;
}

/** Conserva el contexto visual del formulario cuando el detalle ocupa toda la pantalla. */
export function FullscreenFormHeader({
  title,
  description,
  icon,
}: FullscreenFormHeaderProps) {
  const layout = useContext(SplitLayoutContext);
  if (!layout || !layout.isNavigatedView && !layout.isMaximized) return null;

  return (
    <div className="mb-2 shrink-0">
      <PageHeader
        BorderBottom={false}
        className="px-4"
        title={title}
        description={description}
        icon={(
          <IconBadge
            icon={icon}
            textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
            bgColor="bg-[#e4eafd]"
            className="shrink-0 rounded-lg"
          />
        )}
      />
    </div>
  );
}
