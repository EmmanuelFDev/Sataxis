import type { SapRow } from "../types/personTypes";

export function validateIdentityImportRows(rows: SapRow[]) {
  const missing = rows.findIndex(
    (row) =>
      !row.legajo ||
      !row.nombre ||
      !row.apellido ||
      !row.email ||
      !row.empresa ||
      !row.unidadOrganizativa ||
      !row.posicion,
  );

  if (missing >= 0) {
    throw new Error(
      `La fila ${missing + 1} no tiene los campos mínimos de Identidad. Revisá el mapeo antes de importar.`,
    );
  }
}
