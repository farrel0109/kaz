import type { FormEvent } from 'react'
import type { Client, Goal } from './api'
import { Amount, Field, Slip } from './Form'
import { BAD_AMOUNT, NAME_LENGTH, readForm } from './formData'
import { parseRupiah } from './format'
import { useSend } from './useSend'

interface FieldsProps {
  goal?: Goal
  /** Kosong di form usaha baru, karena hari ini tergantung zona waktu yang dipilih. Server tetap memeriksanya. */
  today?: string
}

export function GoalFields({ goal, today }: FieldsProps) {
  return (
    <>
      <Field label="Target" hint="Untuk apa kasnya harus cukup?" isWide>
        {(id, hintId) => (
          <input
            id={id}
            aria-describedby={hintId}
            name="description"
            maxLength={NAME_LENGTH}
            placeholder="Misalnya: gaji karyawan"
            defaultValue={goal?.description}
            required
          />
        )}
      </Field>
      <Field label="Tanggal target">
        {(id) => <input id={id} name="targetDate" type="date" min={today} defaultValue={goal?.targetDate} required />}
      </Field>
      <Amount label="Batas minimum kas" name="minimumCash" hint="Kas pada tanggal target tidak boleh di bawah ini. Boleh 0." initial={goal?.minimumCash} />
    </>
  )
}

interface Props {
  client: Client
  today: string
  /** Target yang sedang berjalan. Kosong jika membuat target baru. */
  goal?: Goal
  onSaved: () => Promise<unknown>
  onCancel?: () => void
}

export function GoalForm({ client, today, goal, onSaved, onCancel }: Props) {
  const { isSending, error, setError, send } = useSend()

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const { text } = readForm(event.currentTarget)
    const minimumCash = parseRupiah(text('minimumCash'))
    if (minimumCash === null) return setError(BAD_AMOUNT)
    void send(async () => {
      await client.setGoal({ description: text('description'), targetDate: text('targetDate'), minimumCash })
      await onSaved()
    })
  }

  return (
    <Slip title={goal ? 'Ubah target' : 'Target berikutnya'} heading="h2" save="Simpan target" {...{ isSending, error, onCancel }} onSubmit={save}>
      <GoalFields goal={goal} today={today} />
      {goal && <p className="small">Rencana yang belum dijalankan batal, termasuk persetujuannya. Agen memeriksa ulang setelah ini.</p>}
    </Slip>
  )
}
