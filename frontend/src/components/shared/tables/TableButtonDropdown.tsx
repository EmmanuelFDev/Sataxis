import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu';
import {
  DropdownListBody,
  DropdownListContainer,
  DropdownListMenuContext,
  DropdownListSearch,
  DropdownListTitle,
  DropdownTriggerButton,
  type HeaderMode,
} from '@/components/ui/DropdownListLayout';
import { MoreHorizontal } from 'lucide-react';
import React, { useState } from 'react';
import { normalizeSearchText } from '@/shared/utils/textSearch';

export type ButtonPermissionPair = {
  component: React.ReactNode;
  permission?: string;
  alwaysShow?: boolean;
};

export interface TableButtonDropdownProps {
  buttons: React.ReactNode[];
  headerMode?: HeaderMode;
  title?: string;
  searchPlaceholder?: string;
  tooltipText?: string;
  triggerSize?: number;
}

const getElementText = (node: React.ReactNode): string => {
  if (!node) return '';
  if (typeof node === 'string' || typeof node === 'number') return String(node);
  if (Array.isArray(node)) return node.map(getElementText).join(' ');
  if (React.isValidElement(node)) {
    const props = node.props as { text?: string; label?: string; children?: React.ReactNode };
    if (props?.text) return String(props.text);
    if (props?.label) return String(props.label);
    if (props?.children) return getElementText(props.children);
  }
  return '';
};

export const TableButtonDropdown: React.FC<TableButtonDropdownProps> = ({
  buttons,
  headerMode = 'title',
  title = '',
  searchPlaceholder = 'Buscar...',
  triggerSize,
}) => {
  const [open, setOpen] = useState(false);
  const [searchQuery, setSearchQuery] = useState('');

  const visibleButtons =
    headerMode === 'search' && searchQuery.trim()
      ? buttons.filter((btn) =>
        normalizeSearchText(getElementText(btn)).includes(normalizeSearchText(searchQuery))
      )
      : buttons;

  return (
    <div
      className="flex justify-center items-center w-full h-full"
      onClick={(e) => e.stopPropagation()}
      onDoubleClick={(e) => e.stopPropagation()}
    >
      {buttons.length === 0 ? (
        <DropdownTriggerButton dimension={triggerSize} disabled className="cursor-default opacity-50">
          <MoreHorizontal size={18} className="w-[18px] h-[18px] shrink-0 text-zinc-500" />
        </DropdownTriggerButton>
      ) : (
        <DropdownMenu
          modal={false}
          open={open}
          onOpenChange={(isOpen) => {
            setOpen(isOpen);
            if (!isOpen) setSearchQuery('');
          }}
        >
          <DropdownMenuTrigger asChild>
            <DropdownTriggerButton dimension={triggerSize} open={open} title="Acciones">
              <MoreHorizontal size={15} className=" shrink-0 text-zinc-600 hover:text-zinc-900 transition-colors" />
            </DropdownTriggerButton>
          </DropdownMenuTrigger>

          <DropdownMenuContent align="end" sideOffset={4} className="p-0 border-none shadow-lg bg-transparent min-w-[100px] w-fit">
            <DropdownListContainer>
              {headerMode === 'title' && title && <DropdownListTitle title={title} />}

              {headerMode === 'search' && (
                <DropdownListSearch
                  value={searchQuery}
                  onChange={setSearchQuery}
                  placeholder={searchPlaceholder}
                />
              )}

              <DropdownListBody>
                {visibleButtons.length === 0 ? (
                  <div className="px-3 py-2 text-xs text-secondary-color text-center">
                    Sin resultados
                  </div>
                ) : (
                  visibleButtons.map((button, index) => (
                    <div
                      key={index}
                      onPointerDown={(event) => event.preventDefault()}
                      onClick={() => setOpen(false)}
                      className="w-full"
                    >
                      <DropdownListMenuContext.Provider value={true}>{button}</DropdownListMenuContext.Provider>
                    </div>
                  ))
                )}
              </DropdownListBody>
            </DropdownListContainer>
          </DropdownMenuContent>
        </DropdownMenu>
      )}
    </div>
  );
};

export default TableButtonDropdown;
