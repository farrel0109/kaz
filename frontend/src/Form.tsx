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

interface FieldProps {
  label: string
  hint?: string
  children: (id: string, hintId: string | undefined) => ReactNode
}

export function Field({ label, hint, children }: FieldProps) {
  const id = useId()
  const hintId = hint && `${id}-hint`
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      {children(id, hintId)}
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

export function Amount({ label = 'Nominal (Rp)', name = 'amount', hint, initial }: AmountProps) {
  return (
    <Field label={label} hint={hint}>
      {(id, hintId) => (
        <input
          id={id}
          aria-describedby={hintId}
          name={name}
          inputMode="numeric"
          placeholder="7.000.000"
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
      {label}
    </label>
  )
}
