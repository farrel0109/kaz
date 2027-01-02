import { type FormEvent, type ReactNode, useId } from 'react'
import { parseRupiah, plainNumber } from './format'

interface SlipProps {
  title: string
  heading?: 'h2' | 'h3' | 'h4'
  save: string
  sending?: string
  isDangerous?: boolean
  isSending: boolean
  error: string | null
  onSubmit: (event: FormEvent<HTMLFormElement>) => void
  onCancel?: () => void
  children: ReactNode
}

export function Slip({ title, heading: Heading = 'h4', save, sending = 'Menyimpan…', isDangerous, isSending, error, onSubmit, onCancel, children }: SlipProps) {
  const id = useId()
  return (
    <form className="slip" onSubmit={onSubmit} aria-labelledby={id}>
      <Heading id={id}>{title}</Heading>
      <div className="fields">{children}</div>
      <p className="notice" role="alert" hidden={!error}>
        {error}
      </p>
      <div className="buttons">
        <button type="submit" className={isDangerous ? 'button button-reject' : 'button button-main'} disabled={isSending}>
          {isSending ? sending : save}
        </button>
        {onCancel && (
          <button type="button" className="button button-plain" disabled={isSending} onClick={onCancel}>
            Batal
          </button>
        )}
      </div>
    </form>
  )
}

/** Kelompok isian di dalam formulir yang panjang. */
export function Group({ title, children }: { title: string; children: ReactNode }) {
  return (
    <fieldset className="group">
      <legend>{title}</legend>
      <div className="fields">{children}</div>
    </fieldset>
  )
}

interface FieldProps {
  label: string
  hint?: string
  /** Satuan ditulis di dalam kotak isian. Pembaca layar membacanya bersama label. */
  unit?: 'Rp' | 'hari'
  /** Selebar formulir, tidak berbagi baris dengan isian lain. */
  isWide?: boolean
  children: (id: string, hintId: string | undefined) => ReactNode
}

export function Field({ label, hint, unit, isWide, children }: FieldProps) {
  const id = useId()
  const hintId = hint && `${id}-hint`
  return (
    <div className={isWide ? 'field is-wide' : 'field'}>
      <label htmlFor={id}>
        {label}
        {unit && <span className="sr-only"> ({unit})</span>}
      </label>
      {unit ? (
        <div className={`unit unit-${unit.toLowerCase()}`}>
          {children(id, hintId)}
          <span aria-hidden="true">{unit}</span>
        </div>
      ) : (
        children(id, hintId)
      )}
      {hint && (
        <p id={hintId} className="small">
          {hint}
        </p>
      )}
    </div>
  )
}

interface AmountProps {
  label?: string
  name?: string
  hint?: string
  initial?: number
}

export function Amount({ label = 'Nominal', name = 'amount', hint, initial }: AmountProps) {
  return (
    <Field label={label} hint={hint} unit="Rp">
      {(id, hintId) => (
        <input
          id={id}
          aria-describedby={hintId}
          name={name}
          inputMode="numeric"
          placeholder="Misalnya 7.000.000"
          defaultValue={initial === undefined ? undefined : plainNumber(initial)}
          autoComplete="off"
          required
          onBlur={(event) => {
            const amount = parseRupiah(event.target.value)
            if (amount !== null) event.target.value = plainNumber(amount)
          }}
        />
      )}
    </Field>
  )
}

export function Check({ name, label, required }: { name: string; label: string; required?: boolean }) {
  return (
    <label className="check">
      <input type="checkbox" name={name} required={required} />
      <span>{label}</span>
    </label>
  )
}

interface ChoiceProps<T extends string> {
  label: string
  name: string
  options: [value: T, label: string, note?: string][]
  initial: T
  onPick?: (value: T) => void
  autoFocus?: boolean
}

/** Pilihan yang sedikit langsung terlihat semua, tanpa membuka daftar. */
export function Choice<T extends string>({ label, name, options, initial, onPick, autoFocus }: ChoiceProps<T>) {
  return (
    <fieldset className="field is-wide">
      <legend>{label}</legend>
      <div className="choice">
        {options.map(([value, text, note]) => (
          <label key={value}>
            <input
              type="radio"
              name={name}
              value={value}
              defaultChecked={value === initial}
              autoFocus={autoFocus && value === initial}
              onChange={() => onPick?.(value)}
            />
            {text}
            {note && <span className="small">{note}</span>}
          </label>
        ))}
      </div>
    </fieldset>
  )
}
