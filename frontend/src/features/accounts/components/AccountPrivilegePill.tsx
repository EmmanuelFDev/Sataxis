import { Shield, ShieldCheck } from 'lucide-react';
import { Pill } from '@/shared/ui/Pill/Pill';

interface AccountPrivilegePillProps {
  isPrivileged: boolean;
}

export function AccountPrivilegePill({ isPrivileged }: AccountPrivilegePillProps) {
  return (
    <Pill
      variant={isPrivileged ? 'blue' : 'slate'}
      size="xs"
      className="w-fit gap-1.5"
    >
      {isPrivileged
        ? <ShieldCheck className="size-3 text-blue-600" aria-hidden="true" />
        : <Shield className="size-3 text-slate-500" aria-hidden="true" />}
      {isPrivileged ? 'Privilegiada' : 'Sin privilegios'}
    </Pill>
  );
}
