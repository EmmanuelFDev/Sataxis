import * as React from "react"
import {
  DayPicker,
  getDefaultClassNames,
  type DayButton,
  type Locale,
} from "react-day-picker"
import { es } from "react-day-picker/locale"

import { cn } from "@/lib/utils"
import { Button, buttonVariants } from "@/components/ui/button"
import { ChevronLeft, ChevronRight, ChevronDown } from "lucide-react"

export type CalendarSize = "sm" | "md" | "lg" | "full"

interface CalendarContextValue {
  size: CalendarSize
}

const CalendarContext = React.createContext<CalendarContextValue>({ size: "md" })

const SIZE_PRESETS: Record<
  CalendarSize,
  {
    root: string
    month: string
    caption: string
    captionText: string
    navButton: string
    navIcon: string
    weekday: string
    week: string
    dayCell: string
    dayButton: string
  }
> = {
  sm: {
    root: "w-[248px] p-2",
    month: "gap-2",
    caption: "h-7 px-6",
    captionText: "text-xs font-semibold text-primary-color",
    navButton: "h-6 w-6 p-0 rounded-md",
    navIcon: "size-3.5",
    weekday: "h-7 text-[11px] font-semibold text-secondary-color",
    week: "my-0.5",
    dayCell: "h-8 p-0 flex-1 flex items-center justify-center",
    dayButton: "h-8 w-8 text-xs rounded-md font-medium",
  },
  md: {
    root: "w-[272px] p-2.5",
    month: "gap-2",
    caption: "h-8 px-6",
    captionText: "text-sm font-semibold text-primary-color",
    navButton: "h-7 w-7 p-0 rounded-md",
    navIcon: "size-4",
    weekday: "h-8 text-xs font-semibold text-secondary-color",
    week: "my-0.5",
    dayCell: "h-9 p-0 flex-1 flex items-center justify-center",
    dayButton: "h-9 w-9 text-xs font-medium rounded-lg",
  },
  lg: {
    root: "w-full max-w-[380px] mx-auto p-3",
    month: "gap-3 w-full",
    caption: "h-10 px-8",
    captionText: "text-base font-bold text-primary-color",
    navButton: "h-9 w-9 p-0 rounded-lg",
    navIcon: "size-4.5",
    weekday: "h-9 text-xs font-semibold text-secondary-color",
    week: "my-1 w-full",
    dayCell: "h-12 p-0 flex-1 flex items-center justify-center",
    dayButton: "h-11 w-11 text-sm rounded-xl font-medium",
  },
  full: {
    root: "w-full p-2 sm:p-3",
    month: "gap-3 w-full",
    caption: "h-9 px-6",
    captionText: "text-sm font-semibold text-primary-color",
    navButton: "h-8 w-8 p-0 rounded-lg",
    navIcon: "size-4",
    weekday: "h-8 text-xs font-semibold text-secondary-color",
    week: "my-1 w-full",
    dayCell: "h-11 sm:h-12 p-0 flex-1 flex items-center justify-center",
    dayButton: "h-10 sm:h-11 w-10 sm:w-11 aspect-square text-xs sm:text-sm rounded-lg font-medium",
  },
}

export type CalendarProps = React.ComponentProps<typeof DayPicker> & {
  buttonVariant?: React.ComponentProps<typeof Button>["variant"]
  size?: CalendarSize
}

function Calendar({
  className,
  classNames,
  showOutsideDays = true,
  captionLayout = "label",
  buttonVariant = "ghost",
  locale = es,
  formatters,
  components,
  size = "md",
  ...props
}: CalendarProps) {
  const preset = SIZE_PRESETS[size] || SIZE_PRESETS.md
  const defaultClassNames = getDefaultClassNames()

  return (
    <CalendarContext.Provider value={{ size }}>
      <DayPicker
        showOutsideDays={showOutsideDays}
        className={cn(
          "group/calendar bg-white rounded-xl select-none in-data-[slot=card-content]:bg-transparent in-data-[slot=popover-content]:bg-transparent",
          preset.root,
          String.raw`rtl:**:[.rdp-button\_next>svg]:rotate-180`,
          String.raw`rtl:**:[.rdp-button\_previous>svg]:rotate-180`,
          className
        )}
        captionLayout={captionLayout}
        locale={{ ...locale, labels: { ...es.labels, ...locale.labels } }}
        formatters={{
          formatMonthDropdown: (date) =>
            date.toLocaleString(locale?.code, { month: "short" }),
          ...formatters,
        }}
        classNames={{
          root: cn(size === "full" ? "w-full" : "w-fit", defaultClassNames.root),
          months: cn(
            "relative flex flex-col md:flex-row",
            size === "full" ? "w-full" : "",
            preset.month,
            defaultClassNames.months
          ),
          month: cn(
            "flex flex-col",
            size === "full" ? "w-full" : "",
            preset.month,
            defaultClassNames.month
          ),
          nav: cn(
            "absolute inset-x-0 top-0 flex w-full items-center justify-between gap-1 z-10",
            defaultClassNames.nav
          ),
          button_previous: cn(
            buttonVariants({ variant: buttonVariant }),
            "select-none aria-disabled:opacity-50 hover:bg-slate-100",
            preset.navButton,
            defaultClassNames.button_previous
          ),
          button_next: cn(
            buttonVariants({ variant: buttonVariant }),
            "select-none aria-disabled:opacity-50 hover:bg-slate-100",
            preset.navButton,
            defaultClassNames.button_next
          ),
          month_caption: cn(
            "flex w-full items-center justify-center",
            preset.caption,
            defaultClassNames.month_caption
          ),
          dropdowns: cn(
            "flex h-7 w-full items-center justify-center gap-1.5 text-sm font-medium",
            defaultClassNames.dropdowns
          ),
          dropdown_root: cn(
            "relative rounded-(--cell-radius)",
            defaultClassNames.dropdown_root
          ),
          dropdown: cn(
            "absolute inset-0 bg-popover opacity-0",
            defaultClassNames.dropdown
          ),
          caption_label: cn(
            "select-none text-slate-800",
            preset.captionText,
            defaultClassNames.caption_label
          ),
          month_grid: cn(
            "border-collapse",
            size === "full" ? "w-full table-fixed" : "w-full table-fixed",
            defaultClassNames.month_grid
          ),
          weekdays: cn("flex w-full justify-between", defaultClassNames.weekdays),
          weekday: cn(
            "flex-1 flex items-center justify-center text-center text-muted-foreground select-none",
            preset.weekday,
            defaultClassNames.weekday
          ),
          week: cn("flex w-full justify-between", preset.week, defaultClassNames.week),
          week_number_header: cn(
            "w-8 select-none",
            defaultClassNames.week_number_header
          ),
          week_number: cn(
            "text-[0.75rem] text-muted-foreground select-none",
            defaultClassNames.week_number
          ),
          day: cn(
            "group/day relative flex-1 text-center select-none flex items-center justify-center p-0",
            preset.dayCell,
            defaultClassNames.day
          ),
          range_start: cn(
            "day-range-start bg-slate-100 rounded-l-lg",
            defaultClassNames.range_start
          ),
          range_middle: cn("day-range-middle bg-slate-100 !rounded-none", defaultClassNames.range_middle),
          range_end: cn(
            "day-range-end bg-slate-100 rounded-r-lg",
            defaultClassNames.range_end
          ),
          today: cn("text-foreground", defaultClassNames.today),
          outside: cn(
            "text-muted-foreground opacity-40 aria-selected:text-muted-foreground",
            defaultClassNames.outside
          ),
          disabled: cn(
            "text-muted-foreground opacity-50",
            defaultClassNames.disabled
          ),
          hidden: cn("invisible", defaultClassNames.hidden),
          ...classNames,
        }}
        components={{
          Root: ({ className, rootRef, ...props }) => {
            return (
              <div
                data-slot="calendar"
                ref={rootRef}
                className={cn(className)}
                {...props}
              />
            )
          },
          Chevron: ({ className, orientation, ...props }) => {
            if (orientation === "left") {
              return (
                <ChevronLeft className={cn(preset.navIcon, className)} {...props} />
              )
            }

            if (orientation === "right") {
              return (
                <ChevronRight className={cn(preset.navIcon, className)} {...props} />
              )
            }

            return (
              <ChevronDown className={cn(preset.navIcon, className)} {...props} />
            )
          },
          DayButton: ({ ...props }) => (
            <CalendarDayButton locale={locale} {...props} />
          ),
          WeekNumber: ({ children, ...props }) => {
            return (
              <td {...props}>
                <div className="flex size-(--cell-size) items-center justify-center text-center">
                  {children}
                </div>
              </td>
            )
          },
          ...components,
        }}
        {...props}
      />
    </CalendarContext.Provider>
  )
}

function CalendarDayButton({
  className,
  day,
  modifiers,
  locale,
  ...props
}: React.ComponentProps<typeof DayButton> & { locale?: Partial<Locale> }) {
  const { size } = React.useContext(CalendarContext)
  const preset = SIZE_PRESETS[size] || SIZE_PRESETS.md
  const defaultClassNames = getDefaultClassNames()

  const ref = React.useRef<HTMLButtonElement>(null)
  React.useEffect(() => {
    if (modifiers.focused) ref.current?.focus()
  }, [modifiers.focused])

  const isToday = modifiers.today && !modifiers.selected
  const isSelectedSingle =
    modifiers.selected &&
    !modifiers.range_start &&
    !modifiers.range_end &&
    !modifiers.range_middle

  return (
    <button
      ref={ref}
      type="button"
      data-day={day.date.toLocaleDateString(locale?.code)}
      data-today={isToday}
      data-selected-single={isSelectedSingle}
      data-range-start={modifiers.range_start}
      data-range-end={modifiers.range_end}
      data-range-middle={modifiers.range_middle}
      className={cn(
        "relative isolate  z-10 flex items-center justify-center p-0 font-normal border-0 leading-none outline-none hover:bg-slate-100 focus:outline-none focus:ring-0 focus-visible:outline-none focus-visible:ring-0 transition-colors cursor-pointer",
        preset.dayButton,
        "data-[today=true]:bg-slate-100 data-[today=true]:text-slate-900 data-[today=true]:font-bold",
        "data-[range-start=true]:bg-slate-900 data-[range-start=true]:text-white data-[range-start=true]:rounded-lg data-[range-start=true]:font-semibold data-[range-start=true]:shadow-xs",
        "data-[range-end=true]:bg-slate-900 data-[range-end=true]:text-white data-[range-end=true]:rounded-lg data-[range-end=true]:font-semibold data-[range-end=true]:shadow-xs",
        "data-[range-middle=true]:bg-transparent data-[range-middle=true]:text-slate-900 data-[range-middle=true]:!rounded-none data-[range-middle=true]:font-medium",
        "data-[selected-single=true]:bg-slate-900 data-[selected-single=true]:text-white data-[selected-single=true]:font-semibold data-[selected-single=true]:rounded-lg data-[selected-single=true]:shadow-xs",
        " [&>span]:text-xs [&>span]:opacity-70",
        defaultClassNames.day,
        className
      )}
      {...props}
    />
  )
}

export { Calendar, CalendarDayButton }
