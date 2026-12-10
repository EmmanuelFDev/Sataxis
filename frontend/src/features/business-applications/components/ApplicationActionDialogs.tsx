import { ApplicationDefinitionDialog } from './ApplicationDefinitionDialog';

type ConfirmState = { title: string; message: string; details?: string[]; confirmLabel?: string; tone?: 'danger' | 'primary'; onConfirm: () => void | Promise<void> };

export function ConfirmModal({ state, onClose }: { state: ConfirmState; onClose: () => void }) {
  return <ApplicationDefinitionDialog title={state.title} onCancel={onClose} saveLabel={state.confirmLabel ?? 'Confirmar'} onSave={async () => { await state.onConfirm(); onClose(); }}>
    <p className="text-sm text-primary-color">{state.message}</p>
    {state.details && <ul className="mt-3 list-disc pl-5 text-sm text-secondary-color">{state.details.map(detail => <li key={detail}>{detail}</li>)}</ul>}
  </ApplicationDefinitionDialog>;
}
