import {
  accessModelEntityLabel,
  accessModelStateLabel,
} from "../domain/accessModelPresentation";
import type { AccessModelRow } from "../domain/types/accessModelTypes";

interface AccessModelTableProps {
  loading: boolean;
  rows: AccessModelRow[];
}

export function AccessModelTable({ loading, rows }: AccessModelTableProps) {
  if (loading) return <p>Cargando modelo de accesos...</p>;

  return (
    <div className="tableScroll">
      <table>
        <thead>
          <tr>
            <th>Plataforma Técnica</th>
            <th>Aplicación</th>
            <th>Rol / perfil</th>
            <th>Permisos del rol</th>
            <th>Criticidad</th>
            <th>Estado</th>
          </tr>
        </thead>
        <tbody>
          {rows.length === 0 && (
            <tr>
              <td colSpan={6} className="emptyCell">
                No hay roles para mostrar. Importá o definí el modelo de roles y
                permisos para construir el modelo esperado.
              </td>
            </tr>
          )}
          {rows.map((row) => (
            <tr key={row.role.id}>
              <td>{row.technicalPlatform}</td>
              <td>{row.application}</td>
              <td>
                <strong>{accessModelEntityLabel(row.role.id, row.role.code, row.role.name)}</strong>
                <small className="mutedSmall">{row.role.code}</small>
              </td>
              <td>
                <div className="permissionChipList">
                  {row.permissions.length === 0 ? (
                    <span className="stateChip no">Sin permisos</span>
                  ) : row.permissions.slice(0, 10).map((permission) => (
                    <span key={permission.id} className="permissionChip">
                      {accessModelEntityLabel(permission.id, permission.code, permission.name)}
                    </span>
                  ))}
                  {row.permissions.length > 10 && (
                    <span className="permissionChip more">
                      +{row.permissions.length - 10}
                    </span>
                  )}
                </div>
              </td>
              <td>
                <span className="stateChip risk">
                  {accessModelStateLabel(row.role.criticality)}
                </span>
              </td>
              <td>
                <span className="stateChip status">
                  {accessModelStateLabel(row.role.status)}
                </span>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
