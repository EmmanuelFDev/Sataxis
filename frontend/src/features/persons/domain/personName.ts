export interface PersonNameSource {
  visibleName?: string | null;
  fullName?: string | null;
  displayName?: string | null;
  firstName?: string | null;
  lastName?: string | null;
}

export function resolvePersonVisibleName(person?: PersonNameSource | null): string {
  if (!person) return '';
  if (person.visibleName?.trim()) return person.visibleName.trim();
  if (person.fullName?.trim()) return person.fullName.replace(/,\s*/g, ' ').trim();
  if (person.displayName?.trim()) return person.displayName.trim();
  return [person.firstName, person.lastName]
    .filter((value): value is string => Boolean(value?.trim()))
    .join(' ')
    .trim();
}
