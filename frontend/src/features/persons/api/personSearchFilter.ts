type PersonTextField = 'EmployeeNumber' | 'FirstName' | 'LastName' | 'Email';

interface PersonTextFilter {
  field: PersonTextField | `Person.${PersonTextField}`;
  operator: 'CONTAINS';
  value: string;
}

interface PersonSearchGroup {
  operator: 'AND' | 'OR';
  filters: PersonTextFilter[];
  groups: PersonSearchGroup[];
}

// Las mismas condiciones de Persona se resuelven en SQL también desde una asignación.
export function personSearchGroups(search: string, prefix: '' | 'Person.' = ''): PersonSearchGroup[] {
  const text = search.trim();
  if (!text) return [];
  const filter = (field: PersonTextField, value: string): PersonTextFilter => ({
    field: prefix === 'Person.' ? `Person.${field}` : field, operator: 'CONTAINS', value,
  });
  const words = text.split(/\s+/);
  const groups: PersonSearchGroup[] = [];
  for (let split = 1; split < words.length; split += 1) {
    const first = words.slice(0, split).join(' ');
    const last = words.slice(split).join(' ');
    groups.push(
      { operator: 'AND', filters: [filter('FirstName', first), filter('LastName', last)], groups: [] },
      { operator: 'AND', filters: [filter('LastName', first), filter('FirstName', last)], groups: [] },
    );
  }
  const fields: PersonTextField[] = ['EmployeeNumber', 'FirstName', 'LastName', 'Email'];
  return [{ operator: 'OR', filters: fields.map(field => filter(field, text)), groups }];
}
