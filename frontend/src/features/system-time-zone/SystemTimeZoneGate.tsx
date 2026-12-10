import type { ReactNode } from 'react';
import { Loader } from '@/components/ui/Loaders/Loader';
import { useSystemTimeZone } from '../../services/systemTimeZone';

export function SystemTimeZoneGate({ children }: { children: ReactNode }) {
  const query = useSystemTimeZone();

  if (query.isPending) {
    return <Loader type="loader-1" wrapperClassName="min-h-screen" />;
  }

  if (query.isError || !query.data) {
    const message = query.error instanceof Error ? query.error.message : 'La zona horaria general no está disponible.';
    return (
      <div className="flex items-center justify-center min-h-screen w-full p-4">
        <div className="errorBanner max-w-md text-center">
          No se puede iniciar SATAxis: {message}
        </div>
      </div>
    );
  }

  return <>{children}</>;
}
