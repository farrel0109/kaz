import type { FormEvent } from 'react'
import { createBusiness, loginWithCode, type TimeZone } from './api'
import { Amount, Check, Field, Slip } from './Form'
import { BAD_AMOUNT, NAME_LENGTH, readForm } from './formData'
import { parseRupiah } from './format'
import { GoalFields } from './GoalForm'
import { useSend } from './useSend'

const zones: Record<TimeZone, string> = {
  WIB: 'WIB, misalnya Jakarta',
  WITA: 'WITA, misalnya Makassar',
  WIT: 'WIT, misalnya Jayapura',
}

export function NewBusinessForm({ onCreated, onCancel }: { onCreated: (code: string) => void; onCancel: () => void }) {
  const { isSending, error, setError, send } = useSend()

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const { text, isChecked } = readForm(event.currentTarget)
    const currentCash = parseRupiah(text('currentCash'))
    const minimumCash = parseRupiah(text('minimumCash'))
    if (currentCash === null || minimumCash === null) return setError(BAD_AMOUNT)
    void send(async () =>
      onCreated(
        await createBusiness({
          name: text('name'),
          timeZone: text('timeZone') as TimeZone,
          currentCash,
          goal: { description: text('description'), targetDate: text('targetDate'), minimumCash },
          usesAliases: isChecked('usesAliases'),
        }),
      ),
    )
  }

  return (
    <Slip title="Mulai untuk usaha saya" heading="h2" save="Buat usaha" sending="Membuat…" {...{ isSending, error, onCancel }} onSubmit={save}>
      <Field label="Nama usaha" hint="Pakai nama samaran, misalnya Grosir A.">
        {(id, hintId) => <input id={id} aria-describedby={hintId} name="name" maxLength={NAME_LENGTH} autoComplete="off" required autoFocus />}
      </Field>
      <Field label="Zona waktu">
        {(id) => (
          <select id={id} name="timeZone">
            {Object.entries(zones).map(([value, label]) => (
              <option key={value} value={value}>
                {label}
              </option>
            ))}
          </select>
        )}
      </Field>
      <Amount label="Saldo kas sekarang (Rp)" name="currentCash" hint="Boleh 0." />
      <GoalFields />
      <Check name="usesAliases" label="Saya memakai nama samaran, bukan data pribadi asli" required />
    </Slip>
  )
}

export function LoginForm({ onOpen, onCancel }: { onOpen: (token: string) => void; onCancel: () => void }) {
  const { isSending, error, send } = useSend()

  function login(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const { text } = readForm(event.currentTarget)
    void send(async () => onOpen(await loginWithCode(text('code'))))
  }

  return (
    <Slip title="Masuk dengan kode" heading="h2" save="Buka usaha saya" sending="Memeriksa…" {...{ isSending, error, onCancel }} onSubmit={login}>
      <Field label="Kode akses" hint="Kode 20 karakter yang Anda simpan saat membuat usaha.">
        {(id, hintId) => (
          <input
            id={id}
            aria-describedby={hintId}
            name="code"
            className="code-input"
            maxLength={40}
            autoComplete="off"
            autoCapitalize="characters"
            spellCheck={false}
            placeholder="XXXXX-XXXXX-XXXXX-XXXXX"
            required
            autoFocus
          />
        )}
      </Field>
    </Slip>
  )
}
