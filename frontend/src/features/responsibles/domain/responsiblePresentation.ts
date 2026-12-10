import type { ResponsiblePerson } from "./types/responsibleTypes";

export function getCanonicalStatus(value?: string): 'Active' | 'Inactive' | 'Disabled' | 'Blocked' | 'None' | null {
  const status = String(value ?? '').trim().toLowerCase();
  if (['active', 'activo', 'activa'].includes(status)) return 'Active';
  if (['inactive', 'inactivo', 'inactiva'].includes(status)) return 'Inactive';
  if (['disabled', 'deshabilitado', 'deshabilitada'].includes(status)) return 'Disabled';
  if (['blocked', 'bloqueado', 'bloqueada'].includes(status)) return 'Blocked';
  if (['none', 'ninguno', 'ninguna'].includes(status)) return 'None';
  return null;
}

export function responsibleStatusLabel(value: string) {
  const canonical = getCanonicalStatus(value);
  const customGender = value && ['activa', 'inactiva', 'deshabilitada', 'bloqueada'].includes(value.trim().toLowerCase());
  return customGender ? value : translateResponsibleValue(canonical ?? value);
}

export function getCanonicalPriority(value?: string): 'None' | 'Low' | 'Medium' | 'High' | 'Critical' | null {
  const priority = String(value ?? '').trim().toLowerCase();
  if (['none', 'ninguno', 'ninguna'].includes(priority)) return 'None';
  if (['low', 'baja', 'bajo'].includes(priority)) return 'Low';
  if (['medium', 'media', 'medio'].includes(priority)) return 'Medium';
  if (['high', 'alta', 'alto'].includes(priority)) return 'High';
  if (['critical', 'critica', 'crítica', 'crítico', 'critico'].includes(priority)) return 'Critical';
  return null;
}

export function responsiblePriorityLabel(value: string) {
  const canonical = getCanonicalPriority(value);
  return canonical === 'None' ? 'Sin prioridad' : canonical ? translateResponsibleValue(canonical) : value;
}

export function responsiblePersonLabel(person: ResponsiblePerson) {
  const full = [person.firstName, person.lastName].filter(Boolean).join(" ").trim();
  const secondary = String(person.email ?? person.employeeNumber ?? "").trim();
  return full && secondary
    ? `${full} - ${secondary}`
    : full || secondary || String(person.id ?? "Identidad");
}

export function translateResponsibleValue(value: string) {
  const translations: Record<string, string> = {
    Active: "Activo",
    Inactive: "Inactivo",
    Disabled: "Deshabilitado",
    Blocked: "Bloqueado",
    Low: "Baja",
    Medium: "Media",
    High: "Alta",
    Critical: "Crítica",
    Open: "Abierto",
    Closed: "Cerrado",
  };

  return translations[value] ?? value;
}
