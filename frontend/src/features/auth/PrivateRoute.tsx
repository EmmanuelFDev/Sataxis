import type { ReactNode } from 'react';
import { Navigate, useLocation } from 'react-router-dom';
import type { LoginRouteState } from './loginReturnPath';
import { LoadingFallBack } from '@/components/ui/Loaders/LoadingFallBack';
import { Drawer, DrawerContent, DrawerDescription, DrawerHeader, DrawerTitle } from '@/components/ui/drawer';
import { LoginPage } from '@/features/login/pages/LoginPage';
import { useAuth } from './AuthContext';

export function PrivateRoute({ children }: { children: ReactNode }) {
  const { currentSysUser, loading, sessionExpired } = useAuth();
  const location = useLocation();
  if (loading) return <LoadingFallBack />;
  if (!currentSysUser) return <Navigate to="/login" state={{ returnTo: location.pathname + location.search + location.hash } satisfies LoginRouteState} replace />;

  return <>
    <div hidden={sessionExpired}>{children}</div>
    {sessionExpired && <Drawer open onOpenChange={(_open, details) => details.cancel()}>
      <DrawerContent resizable={false} className="!inset-0 !h-dvh !w-full !max-w-none !rounded-none !border-0 !p-0 !transform-none">
        <DrawerHeader className="sr-only">
          <DrawerTitle>Sesión vencida</DrawerTitle>
          <DrawerDescription>Volvé a ingresar con el mismo usuario para continuar con el borrador conservado.</DrawerDescription>
        </DrawerHeader>
        <LoginPage recoverSession />
      </DrawerContent>
    </Drawer>}
  </>;
}
