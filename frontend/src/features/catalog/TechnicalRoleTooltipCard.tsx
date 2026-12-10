import React, { useState } from 'react';
import { cn } from '@/lib/utils';
import CriticidadIndicator from '@/shared/ui/Pill/CriticidadIndicator';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import type { TechnicalAccessItem } from './technicalAccessTypes';
import { technicalAccessDestinationsLabel } from './technicalAccessDestinations';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';

export interface TechnicalRoleTooltipCardProps {
  item: TechnicalAccessItem;
}

export const TechnicalRoleTooltipCard: React.FC<TechnicalRoleTooltipCardProps> = ({ item }) => {
  const [isExpanded, setIsExpanded] = useState(false);
  const initial = item.name.trim().charAt(0).toUpperCase() || 'R';
  const hasMetadata = Boolean(
    item.applicationName ||
    item.technicalPlatformName ||
    item.connectorName ||
    item.criticality
  );
  const isLongDescription = Boolean(
    item.description && (item.description.length > 180 || item.description.split('\n').length > 5)
  );

  return (
    <div className="w-[320px] max-w-[320px] min-w-0 flex flex-col p-3 gap-2.5 bg-white  text-primary-color select-none">
      {/* Header estilo row */}
      <div className="flex items-start justify-between gap-2 min-w-0">
        <div className="flex items-center gap-2 min-w-0 flex-1">
          {/* Avatar idéntico al SelectorItemRow */}
          <div className="w-6 h-6 rounded-full text-white shrink-0 overflow-hidden flex items-center justify-center bg-gray-800 shadow-2xs text-sm font-semibold">
            {initial}
          </div>

          <div className="flex flex-col min-w-0 flex-1">
            <div className="flex items-center gap-1.5 min-w-0">
              <span className="text-xs font-semibold text-primary-color truncate">
                {item.name}
              </span>
            </div>
            {item.connectorName && (
              <span className="font-mono text-[10.5px] text-secondary-color truncate">
                {item.connectorName}
              </span>
            )}
          </div>
        </div>

        {/* Badge de estado en el header */}
        {item.status && (
          <div className="shrink-0">
            <StatusIndicatorPill value={item.status} />
          </div>
        )}
      </div>

      {/* Descripción con truncado a 5 líneas por defecto */}
      {item.description ? (
        <div className="rounded-lg bg-slate-50 /40 border border-soft px-2.5 py-1.5 text-xs text-secondary-color leading-relaxed whitespace-normal break-words">
          <p
            title={item.description}
            style={
              !isExpanded && isLongDescription
                ? {
                  display: '-webkit-box',
                  WebkitLineClamp: 5,
                  WebkitBoxOrient: 'vertical',
                  overflow: 'hidden',
                }
                : undefined
            }
            className={cn(
              "m-0",
              !isExpanded && isLongDescription && "line-clamp-5",
              isExpanded && "max-h-[220px] overflow-y-auto thin-scrollbar"
            )}
          >
            {item.description}
          </p>
          {isLongDescription && (
            <button
              type="button"
              onClick={(e) => {
                e.stopPropagation();
                setIsExpanded((prev) => !prev);
              }}
              className="text-[11px] font-medium text-primary-color hover:underline mt-1.5 cursor-pointer block select-none"
            >
              {isExpanded ? 'Ver menos' : 'Ver más'}
            </button>
          )}
        </div>
      ) : null}

      {/* Propiedades explícitas de Rol Técnico */}
      {item.materializationMode === 'LogicalContainer' && <CellTextStack
        primary="Contenedor global" secondary={technicalAccessDestinationsLabel(item)}
      />}
      {hasMetadata && (
        <div className="rounded-xl border border-soft bg-slate-50/50 overflow-hidden text-sm">
          {item.applicationName && (
            <div className="flex items-center justify-between px-2.5 py-1.5 gap-2 min-w-0">
              <span className="text-secondary-color shrink-0 font-medium">Aplicación</span>
              <span className="text-primary-color font-medium truncate text-right min-w-0">{item.applicationName}</span>
            </div>
          )}

          {item.technicalPlatformName && (
            <div className="flex items-center justify-between px-2.5 py-1.5 gap-2 min-w-0">
              <span className="text-secondary-color shrink-0 font-medium">Plataforma</span>
              <span className="text-primary-color font-medium truncate text-right min-w-0">{item.technicalPlatformName}</span>
            </div>
          )}

          {item.connectorName && (
            <div className="flex items-center justify-between px-2.5 py-1.5 gap-2 min-w-0">
              <span className="text-secondary-color shrink-0 font-medium">Código</span>
              <span className="text-primary-color font-medium truncate text-right min-w-0">{item.code}</span>
            </div>
          )}

          {item.criticality && (
            <div className="flex items-center justify-between px-2.5 py-1.5 gap-2 min-w-0">
              <span className="text-secondary-color shrink-0 font-medium">Criticidad</span>
              <span className="text-primary-color font-medium truncate text-right shrink-0">
                <CriticidadIndicator value={item.criticality} />
              </span>
            </div>
          )}
        </div>
      )}
    </div>
  );
};

export default TechnicalRoleTooltipCard;
