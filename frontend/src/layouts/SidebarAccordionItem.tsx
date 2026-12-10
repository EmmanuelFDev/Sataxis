import React from 'react';
import { NavLink } from 'react-router-dom';
import { cn } from '@/lib/utils';
import { MenuIcon, type IconName, type MenuGroup } from './Sidebar';
import type { MenuSubgroup } from '@/config/navigationMenu';

export interface SidebarAccordionItemProps {
  group: MenuGroup;
  isActiveGroup: boolean;
  isOpen: boolean;
  currentLinkTo: string;
  kbSelectedId?: string | null;
  openSubgroupKeys: string[];
  menuSearchActive: boolean;
  toggleGroup: (group: MenuGroup) => void;
  toggleSubgroup: (subgroup: MenuSubgroup) => void;
  keepMenuPosition: (group: MenuGroup, subgroup?: MenuSubgroup) => void;
  /** Si es true muestra una línea guía vertical sutil tipo Tailwind a la izquierda del subnivel */
  showGuideLine?: boolean;
}

export interface SidebarRowProps {
  icon: IconName | React.ReactNode;
  children?: React.ReactNode;
  label?: string;
  to?: string;
  end?: boolean;
  isActive?: boolean;
  isOpen?: boolean;
  hasChildren?: boolean;
  rightAccessory?: React.ReactNode;
  onClick?: () => void;
  className?: string;
  disableHover?: boolean;
}

const SmallTriangleIcon = ({ isOpen, size = 14 }: { isOpen?: boolean; size?: number }) => (
  <span
    className={`sidebarTriangle shrink-0 ml-1 text-placeholder-color ${isOpen ? 'open' : 'closed'}`}
    aria-hidden="true"
    style={{ fontSize: size }}
  >
    ▸
  </span>
);

export function SidebarRow({
  icon,
  children,
  label,
  to,
  end,
  isActive,
  isOpen,
  hasChildren,
  rightAccessory,
  onClick,
  className = '',
  disableHover = false,
}: SidebarRowProps) {
  const isStringIcon = typeof icon === 'string';
  const displayLabel = label ?? (typeof children === 'string' ? children : undefined);

  const innerContent = (
    <>
      <div className="flex items-center gap-2 min-w-0 flex-1 h-full">
        {Boolean(icon) && (
          isStringIcon ? (
            <MenuIcon name={icon as IconName} size={14} className="shrink-0 opacity-80" />
          ) : (
            icon
          )
        )}
        {typeof children === 'string' ? (
          <span className="truncate tracking-tight text-[13px]">{children}</span>
        ) : (
          children
        )}
      </div>
      {hasChildren && <SmallTriangleIcon size={14} isOpen={isOpen} />}
      {rightAccessory}
    </>
  );

  const hoverClass = disableHover ? 'noHover cursor-default' : '';

  if (to) {
    return (
      <NavLink
        to={to}
        end={end ?? to === '/'}
        title={displayLabel}
        onClick={onClick}
        className={({ isActive: linkActive }) =>
          cn(
            'sidebarRow',
            (typeof isActive === 'boolean' ? isActive : linkActive) ? 'active' : '',
            hoverClass,
            className
          )
        }
      >
        {innerContent}
      </NavLink>
    );
  }

  if (onClick) {
    return (
      <button
        type="button"
        onClick={(e) => {
          e.currentTarget.blur();
          onClick();
        }}
        title={displayLabel}
        aria-expanded={hasChildren ? isOpen : undefined}
        className={cn('sidebarRow', isActive ? 'active' : '', hoverClass, className)}
      >
        {innerContent}
      </button>
    );
  }

  return (
    <div
      title={displayLabel}
      className={cn('sidebarRow noHover cursor-default', isActive ? 'active' : '', className)}
    >
      {innerContent}
    </div>
  );
}

export function SidebarAccordionItem({
  group,
  isOpen,
  currentLinkTo,
  kbSelectedId,
  openSubgroupKeys,
  menuSearchActive,
  toggleGroup,
  toggleSubgroup,
  keepMenuPosition,
}: SidebarAccordionItemProps) {
  const hasChildren = Boolean(group.links && group.links.length > 0);

  // Direct item without children (e.g. Tablero ejecutivo / Inicio)
  if (!hasChildren && group.to) {
    const isKbSelected = kbSelectedId === group.to;
    const isDirectActive = currentLinkTo === group.to;
    return (
      <div className="group/section mb-0.5">
        <SidebarRow
          icon={group.icon}
          to={group.to}
          end={group.to === '/'}
          isActive={isDirectActive}
          className={cn(
            'font-medium',
            isDirectActive ? 'text-primary-color' : 'text-secondary-color hover:text-primary-color',
            isKbSelected ? 'sidebarRowKbSelected' : ''
          )}
          onClick={() => keepMenuPosition(group)}
        >
          {group.title}
        </SidebarRow>
      </div>
    );
  }

  const isGroupKbSelected = kbSelectedId === group.title;

  // Accordion section with children (No icon on the left for group header!)
  return (
    <div className="group/section mb-1 ">
      <SidebarRow
        isOpen={isOpen}
        hasChildren={true}
        className={cn(
          'transition-colors font-medium text-secondary-color hover:text-primary-color',
          isGroupKbSelected ? 'sidebarRowKbSelected' : ''
        )}
        onClick={() => toggleGroup(group)}
        icon={undefined}
      >
        {group.title}
      </SidebarRow>

      {isOpen && group.links && (
        <div className="sidebarSubMenu">
          {group.links.map((item) => {
            if ('links' in item) {
              const isSubgroupOpen = menuSearchActive || openSubgroupKeys.includes(item.key);
              const hasActiveChild = item.links.some((link) => currentLinkTo === link.to);
              return (
                <div key={item.key}>
                  <SidebarRow
                    icon={item.icon}
                    label={item.label}
                    hasChildren
                    isOpen={isSubgroupOpen}
                    onClick={() => toggleSubgroup(item)}
                    className={cn('sidebarSubRow font-medium',
                      hasActiveChild ? 'text-primary-color font-medium' : 'text-secondary-color hover:text-primary-color',
                      kbSelectedId === item.key ? 'sidebarRowKbSelected' : '')}
                  >
                    {item.label}
                  </SidebarRow>
                  {isSubgroupOpen && (
                    <div className="sidebarSubMenu sidebarNestedMenu">
                      {item.links.map((link) => (
                        <SidebarRow
                          key={link.to}
                          icon={link.icon}
                          to={link.to}
                          end={link.to === '/'}
                          isActive={currentLinkTo === link.to}
                          className={cn('sidebarSubRow font-medium',
                            currentLinkTo === link.to ? 'text-primary-color font-semibold' : 'text-secondary-color hover:text-primary-color',
                            kbSelectedId === link.to ? 'sidebarRowKbSelected' : '')}
                          onClick={() => keepMenuPosition(group, item)}
                        >
                          {link.label}
                        </SidebarRow>
                      ))}
                    </div>
                  )}
                </div>
              );
            }
            const isLinkKbSelected = kbSelectedId === item.to;
            const isLinkActive = currentLinkTo === item.to;
            return (
              <SidebarRow
                key={item.to}
                icon={item.icon}
                to={item.to}
                end={item.to === '/'}
                isActive={isLinkActive}
                className={cn(
                  'sidebarSubRow font-medium',
                  isLinkActive
                    ? 'text-primary-color font-semibold'
                    : 'text-secondary-color hover:text-primary-color',
                  isLinkKbSelected ? 'sidebarRowKbSelected' : ''
                )}
                onClick={() => keepMenuPosition(group)}
              >
                {item.label}
              </SidebarRow>
            );
          })}
        </div>
      )}
    </div>
  );
}

export default SidebarAccordionItem;
