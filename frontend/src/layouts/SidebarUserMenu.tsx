import { useRef, useState } from 'react';
import { ChevronsUpDown, Info, LogOut } from 'lucide-react';
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu';
import { AboutSATAxisDialog } from './AboutSATAxisDialog';

function getInitials(name: string) {
  const names = name.trim().split(/\s+/);
  return (names.length > 1 ? names[0][0] + names[1][0] : names[0].slice(0, 2)).toUpperCase();
}

export function SidebarUserMenu({ name, email, logout }: { name: string; email?: string; logout: () => void }) {
  const [aboutOpen, setAboutOpen] = useState(false);
  const trigger = useRef<HTMLButtonElement>(null);
  const openingAbout = useRef(false);

  return <>
    <DropdownMenu modal={false}>
      <DropdownMenuTrigger asChild>
        <button ref={trigger} type="button" aria-label="Menú de usuario"
          className="flex min-w-0 w-full items-center gap-2.5 rounded-md px-1.5 py-1 text-left outline-none transition-colors hover:bg-muted focus-visible:ring-2 focus-visible:ring-ring data-[state=open]:bg-muted">
          <span aria-hidden="true" className="sidebarUserAvatar shrink-0">{getInitials(name)}</span>
          <span className="flex min-w-0 flex-1 flex-col">
            <span className="truncate text-sm font-semibold leading-tight text-primary-color" title={name}>{name}</span>
            {email && <span className="truncate text-xs leading-tight text-secondary-color" title={email}>{email}</span>}
          </span>
          <ChevronsUpDown className="size-3.5 shrink-0 text-secondary-color" aria-hidden="true" />
        </button>
      </DropdownMenuTrigger>
      <DropdownMenuContent side="top" align="start" sideOffset={6} className="min-w-48 rounded-lg"
        onCloseAutoFocus={event => {
          if (openingAbout.current) {
            event.preventDefault();
            openingAbout.current = false;
          }
        }}>
        <DropdownMenuItem className="gap-2 py-2" onSelect={() => {
          openingAbout.current = true;
          setAboutOpen(true);
        }}>
          <Info className="size-4" aria-hidden="true" /> Acerca de SATAxis
        </DropdownMenuItem>
        <DropdownMenuSeparator />
        <DropdownMenuItem className="gap-2 py-2" onSelect={logout}>
          <LogOut className="size-4" aria-hidden="true" /> Cerrar sesión
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
    {aboutOpen && <AboutSATAxisDialog onClose={() => {
      setAboutOpen(false);
      trigger.current?.focus();
    }} />}
  </>;
}
