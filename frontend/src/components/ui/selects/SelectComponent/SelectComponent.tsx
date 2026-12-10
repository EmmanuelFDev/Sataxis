import BuscadorSelect from "./Components/BuscadorSelect/BuscadorSelect";


interface Option {
  id: string | number;
  name: string;
}

interface SelectComponentProps {
  value: string | number | string[] | number[];
  error?: string;
  name: string;
  bug?: boolean;
  label?: string;
  multiple?: boolean;
  options: Option[];
  isForm?: boolean;
  buscador?: boolean;
  onChange: (value: any) => void;
  returnArray?: boolean;
  close?: any;
  closeID?: string;
  setPage?: any;
  infiniteScroll?: boolean;
  isLoading?: boolean;
  setListItems?: any;
  required?: boolean;
}

export const SelectComponent = ({ value, error = '', name, label, options, isForm = true, buscador = false, multiple = false, onChange, required = false }: SelectComponentProps) => {
  return (
    <>
      {label &&
        <div className={`no-select  ${isForm ? 'input-tag' : 'input-tagname'}`}>
          <div className={`${required ? 'required' : null}`}>{label}:</div>
        </div>
      }
      <BuscadorSelect placeholder='' options={options} name={name} onChange={(value: any) => onChange(value)} value={value} multipleSelection={multiple} buscador={buscador} />
      <div className="w-full">
        <p className="ml-0 mt-1 pl-1 relative err-msg">{error}</p>
      </div>
    </>
  )
}
