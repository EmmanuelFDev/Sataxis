import { Link, useNavigate } from 'react-router-dom';
import { accessRemediationTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import type { AccessSynchronizationPrerequisite } from './accessSynchronizationPrerequisite';

export function AccessSynchronizationPrerequisites({ items = [], beforeNavigate }: {
  items?: readonly AccessSynchronizationPrerequisite[];
  beforeNavigate?: () => boolean | Promise<boolean>;
}) {
  const navigate = useNavigate();
  if (items.length === 0) return null;
  return <section aria-label="Consultas bloqueantes" className="space-y-2 text-sm">
    <h4 className="font-medium text-primary-color">Consultas bloqueantes</h4>
    <ul className="space-y-2">
      {items.map(item => {
        const target = accessRemediationTaskNavigation(item.taskId);
        return <li key={item.taskId} className="space-y-1">
          <Link to={target.to} state={target.state} className="text-primary-color underline" onClick={async event => {
            if (!beforeNavigate || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || event.button !== 0) return;
            event.preventDefault();
            if (await beforeNavigate()) navigate(target.to, { state: target.state });
          }}>{item.taskNumber}</Link>
          {item.message && <p className="text-secondary-color">{item.message}</p>}
        </li>;
      })}
    </ul>
  </section>;
}
