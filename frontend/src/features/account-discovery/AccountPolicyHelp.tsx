import { CircleHelp } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { Accordion } from '@/shared/ui/Accordion/Accordion';

export function AccountPolicyHelp() {
  const sectionClassName = 'rounded-md shadow-none [&>div]:p-2';
  return <UiTooltip interactive variant="themed" side="bottom" align="end" triggerClassName="absolute right-0 top-0 size-6" text={
    <div aria-label="Guía de políticas de nombres de cuenta" className="w-[min(28rem,90vw)] max-h-[65vh] overflow-auto sataxis-custom-scrollbar p-3 text-primary-color flex flex-col gap-2 select-text">
      <p className="font-semibold">Cómo escribir la regla</p>
      <p>{'Combine texto fijo con {{variables}} o {{funciones}}. Los nombres de variables y funciones no distinguen mayúsculas.'}</p>
      <Accordion title="Variables" defaultOpen={false} hideNumber className={sectionClassName}>
        <p><code>EmployeeNumber</code>: número de legajo.</p>
        <p><code>FirstName</code>: nombre. <code>LastName</code>: apellido.</p>
        <p><code>Email</code>: correo electrónico.</p>
        <p><code>MainAccountName</code>: nombre exacto de la Cuenta principal vigente, incluso inactiva. No usa otra Cuenta ni una principal anterior. Si falta, tiene conflicto o un cambio relevante pendiente, se bloquea el descubrimiento dependiente.</p>
      </Accordion>
      <Accordion title="Funciones" defaultOpen={false} hideNumber className={sectionClassName}>
        <p><code>Left(texto,n)</code> / <code>Right(texto,n)</code>: primeros / últimos n caracteres.</p>
        <p><code>PadLeft(texto,n,"0")</code> / <code>PadRight(texto,n,"0")</code>: completar hasta n caracteres a izquierda / derecha. El relleno debe ser un solo carácter.</p>
        <p><code>Lower(texto)</code> / <code>Upper(texto)</code>: minúsculas / mayúsculas.</p>
        <p><code>Trim(texto)</code>: quitar espacios de los extremos.</p>
        <p><code>RemoveDiacritics(texto)</code>: quitar marcas diacríticas, como tildes.</p>
        <p><code>Replace(texto,"buscar","reemplazo")</code>: reemplazo literal, respetando mayúsculas.</p>
        <p><code>Len(texto)</code>: cantidad de caracteres; sólo como argumento numérico de otra función.</p>
        <p><code>Regex("patrón")</code>: expresión regular nativa de .NET, válida por sí misma. Escriba los valores de Identidad fuera de Regex; se tratan como texto literal.</p>
        <p>Puede anidar funciones. Los argumentos de texto fijo llevan comillas dobles.</p>
      </Accordion>
      <Accordion title="Ejemplos" defaultOpen={false} hideNumber className={sectionClassName}>
        <p><code>{'{{EmployeeNumber}}'}</code>: igual al legajo.</p>
        <p><code>{'*{{EmployeeNumber}}*'}</code>: contiene el legajo.</p>
        <p><code>{'X{{EmployeeNumber}}'}</code>: X seguida del legajo.</p>
        <p><code>{'?{{EmployeeNumber}}'}</code>: un carácter seguido del legajo.</p>
        <p><code>{'{{Left(FirstName,1)}}{{LastName}}'}</code>: inicial del nombre y apellido.</p>
        <p><code>{'nova\\{{Left(FirstName,1)}}{{LastName}}'}</code>: incluye el dominio.</p>
        <p><code>{'{{LastName}}{{Right(FirstName,3)}}'}</code>: apellido y últimas tres letras del nombre.</p>
        <p><code>{'{{PadLeft(EmployeeNumber,6,"0")}}'}</code>: legajo completado con ceros.</p>
        <p><code>{'{{Lower(Left(FirstName,1))}}{{Lower(LastName)}}'}</code>: funciones anidadas.</p>
        <p><code>{'{{Regex("[a-z]")}}{{LastName}}'}</code>: una letra del patrón y el apellido.</p>
      </Accordion>
      <Accordion title="Reglas de comparación" defaultOpen={false} hideNumber className={sectionClassName}>
        <p>{'Se compara el nombre completo, incluido el dominio. Use al menos una variable. Fuera de {{…}}, * representa cualquier texto (también vacío), ? un carácter y _ un guion bajo literal.'}</p>
        <p>El flag de mayúsculas controla la comparación de las Cuentas; Regex puede cambiarlo dentro de su fragmento con opciones inline. La comparación ignora los acentos, pero distingue ñ de n. Conserva los nombres originales, los espacios y los separadores.</p>
        <p>Un dato faltante o un límite de evaluación produce error, nunca un valor vacío. Una coincidencia con una sola Identidad atribuye la Cuenta; varias Identidades producen ambigüedad. Las Cuentas locales conocidas se siguen verificando.</p>
        <p>«Probar expresión» muestra valores y coincidencias de ejemplo. No lee el Conector ni asigna titulares.</p>
      </Accordion>
    </div>
  }>
    <Button type="button" variant="ghost" size="icon" className="size-6" aria-label="Ayuda de la regla de nombres de cuenta"><CircleHelp /></Button>
  </UiTooltip>;
}
