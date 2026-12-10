export function ApprovalRejectionNotice({ sourceType }: { sourceType: string }) {
  return <p className="m-0 text-sm text-secondary-color">{sourceType === 'Model'
    ? 'Rechazar cancela toda la solicitud y no se aplicará ningún cambio.'
    : 'Rechazar cancela esta operación de acceso.'}</p>;
}
