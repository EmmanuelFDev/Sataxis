import { type ReactNode } from 'react';

export { DialogShell as ApplicationDialogShell, Field as ApplicationField };

function DialogShell({ title, eyebrow, children, onCancel, onSave, saveLabel }: { title: string; eyebrow: string; children: ReactNode; onCancel: () => void; onSave: () => void; saveLabel: string }) { return <div className="modalOverlay enterpriseModalOverlay" role="dialog" aria-modal="true"><section className="enterpriseModal resizableEnterpriseModal premiumCrudModal"><header><div><span className="eyebrow">{eyebrow}</span><h2>{title}</h2></div><button type="button" onClick={onCancel}>×</button></header><div className="premiumModalBody">{children}</div><footer><button type="button" className="ghostButton" onClick={onCancel}>Cancelar</button><button type="button" className="primaryButton" onClick={onSave}>{saveLabel}</button></footer></section></div>; }
function Field({ label, children, wide }: { label: string; children: ReactNode; wide?: boolean }) { return <label className={`field ${wide ? 'wideField' : ''}`}><span>{label}</span>{children}</label>; }
