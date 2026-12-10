import { useEffect, useState } from 'react'
import { Listbox, ListboxOption, ListboxOptions, Transition } from '@headlessui/react'
//import { CheckIcon, ChevronDownIcon, XIcon } from '@heroicons/react/outline'

import React from 'react';
import { normalizeSearchText } from '@/shared/utils/textSearch';

interface Option {
  id: string | number;
  name: string;
}

interface BuscadorSelectProps {
  options: Option[];
  placeholder: string;
  onChange: (value: any) => void;
  value: string | number | string[] | number[];
  multipleSelection: boolean;
  buscador: boolean;
  name: string;
}

const BuscadorSelect: React.FC<BuscadorSelectProps> = ({
  options,
  placeholder,
  onChange,
  value = [],
  name,
  multipleSelection,
  buscador,
}) => {
  const [searchQuery, setSearchQuery] = useState('');

  const handleInputChange = (event: React.ChangeEvent<HTMLInputElement>) => {
    setSearchQuery(event.target.value);
  };

  const filteredOptions = searchQuery
    ? options
      .filter((option) =>
        normalizeSearchText(option.name).includes(normalizeSearchText(searchQuery))
      )
      .sort((a, b) =>
        normalizeSearchText(a.name).indexOf(normalizeSearchText(searchQuery)) <
          normalizeSearchText(b.name).indexOf(normalizeSearchText(searchQuery))
          ? -1
          : 1
      )
    : options;

  const [selectedPerson, setSelectedPerson] = useState<any>();

  useEffect(() => {
    if (multipleSelection) {
      if (Array.isArray(value)) {
        // Convert both value and option.id to strings for comparison
        const selectedOptions = options.filter(option =>
          value.map(String).includes(String(option.id))
        );
        setSelectedPerson(selectedOptions);
      } else {
        setSelectedPerson([]);
      }
    } else {
      const selectedOption = (typeof value === 'string' || typeof value === 'number')
        ? options.find(option => String(option.id) === String(value))
        : undefined;
      setSelectedPerson(selectedOption ? [selectedOption] : []);
    }
  }, []);

  const handleSelectChange = (selectedOptions: Option[]) => {
    setSelectedPerson(selectedOptions);
    // Extract just the IDs from the selected options

    const selectedOptionsArray = Array.isArray(selectedOptions) ? selectedOptions : [selectedOptions];

    // Extract just the IDs from the selected options
    const selectedIds = selectedOptionsArray.map((option) => option.id);

    const event = {
      target: {
        name: name,
        value: selectedIds.length === 1 ? selectedIds[0] : selectedIds, // Return a single ID if there's only one selection
      },
    };

    onChange(event);
  };

  return (
    <Listbox
      as="div"
      className="space-y-1"
      value={selectedPerson as any}
      onChange={handleSelectChange as any}
      multiple={multipleSelection}
    >
      {({ open }) => (
        <>
          <Listbox.Label className="block text-sm leading-5 font-medium text-secondary-color mb-3 mt-3 ml-1">
            {placeholder}
          </Listbox.Label>
          <div className="relative">
            <span className="inline-block w-full rounded-md shadow-sm">
              <Listbox.Button className="min-w-[250px] cursor-default relative w-full rounded-md border border-input-border-soft background-color pl-3 pr-10 py-2 text-left focus:outline-none focus:shadow-outline-blue focus:border-blue-300 transition ease-in-out duration-150 sm:text-sm sm:leading-5">
                <span className="block truncate">
                  {Array.isArray(selectedPerson) && selectedPerson.length === 0
                    ? 'Seleccionar'
                    : Array.isArray(selectedPerson)
                      ? selectedPerson && selectedPerson.map((option) => option.name).join(', ')
                      : selectedPerson && selectedPerson.name}
                </span>
                <span className="absolute inset-y-0 right-0 flex items-center pr-2 pointer-events-none">
                  <svg
                    className="h-5 w-5 text-gray-400"
                    viewBox="0 0 20 20"
                    fill="none"
                    stroke="currentColor"
                  >
                    <path
                      d="M7 7l3-3 3 3m0 6l-3 3-3-3"
                      strokeWidth="1.5"
                      strokeLinecap="round"
                      strokeLinejoin="round"
                    />
                  </svg>
                </span>
              </Listbox.Button>
            </span>
            {filteredOptions &&
              <>
                <Transition
                  as="div"
                  show={open}
                  leave="transition ease-in duration-100"
                  leaveFrom="opacity-100"
                  leaveTo="opacity-0"
                >
                  <div className="absolute mt-1 w-full rounded-md background-color shadow-lg z-50">
                    <ListboxOptions
                      static
                      className="max-h-60 rounded-md py-1 text-IBase leading-6 shadow-xs overflow-auto focus:outline-none sm:text-sm sm:leading-5"
                    >
                      {buscador && (
                        <div className="p-2">
                          <input
                            type="text"
                            className="w-full border border-input-border-soft rounded-md px-3 py-2 focus:outline-none focus:ring focus:ring-slate-300 bg-background text-primary-color"
                            placeholder={"Buscar..."}
                            value={searchQuery}
                            onChange={handleInputChange}
                            onKeyDown={(event) => {
                              if (event.keyCode === 32) {
                                setSearchQuery(`${searchQuery} `);
                              }
                            }}
                          />
                        </div>
                      )}
                      {filteredOptions.map((option, id) => (
                        <ListboxOption key={id} value={option}>
                          {({ selected, active }) => (
                            <div
                              className={`${active
                                ? "text-primary-color bg-muted"
                                : "text-primary-color"
                                } cursor-default select-none relative py-2 pl-8 pr-4`}
                            >
                              <span
                                className={`${selected ? "font-semibold" : "font-normal"
                                  } block truncate`}
                              >
                                {option.name}
                              </span>
                              {selected && (
                                <span
                                  className="text-primary-color absolute inset-y-0 left-0 flex items-center pl-1.5"
                                >
                                  <svg
                                    className="h-5 w-5"
                                    xmlns="http://www.w3.org/2000/svg"
                                    viewBox="0 0 20 20"
                                    fill="currentColor"
                                  >
                                    <path
                                      fillRule="evenodd"
                                      d="M16.707 5.293a1 1 0 010 1.414l-8 8a1 1 0 01-1.414 0l-4-4a1 1 0 011.414-1.414L8 12.586l7.293-7.293a1 1 0 011.414 0z"
                                      clipRule="evenodd"
                                    />
                                  </svg>
                                </span>
                              )}
                            </div>
                          )}
                        </ListboxOption>
                      ))}
                    </ListboxOptions>
                  </div>
                </Transition>
              </>
            }

          </div>
        </>
      )}
    </Listbox>
  );
};

export default BuscadorSelect;
