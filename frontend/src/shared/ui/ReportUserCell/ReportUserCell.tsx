import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';

export const reportUserColumnKeys = new Set(['usuario', 'solicitante', 'solicitado_por', 'autor_motivo', 'decisor', 'designado']);

export function SystemUserCell({ username, personName, accountDisplayName, layout = 'stacked' }: {
  username: string;
  personName?: string;
  accountDisplayName?: string;
  layout?: 'stacked' | 'inline';
}) {
  const accountLabel = accountDisplayName?.trim();
  const visibleName = personName?.trim()
    || (accountLabel && accountLabel.toLowerCase() !== username.trim().toLowerCase() ? accountLabel : undefined);
  if (layout === 'inline') {
    return (
      <span className="min-w-0 break-words text-sm font-normal text-primary-color">
        {username}{visibleName ? ` (${visibleName})` : ''}
      </span>
    );
  }

  return (
    <CellTextStack primary={username} secondary={visibleName}
      primaryClassName="text-sm font-normal text-primary-color" wrap />
  );
}

export function ReportUserCell({ value }: { value: string }) {
  const users = value.split(/\n\s*\n/).filter(user => user.trim());
  return (
    <div className="flex min-w-0 flex-col gap-1 select-text cursor-text">
      {users.map((user, index) => {
        const [username, ...name] = user.split('\n');
        return (
          <SystemUserCell
            key={`${index}:${username}`}
            username={username}
            personName={name.join(' ').trim() || undefined}
          />
        );
      })}
    </div>
  );
}
