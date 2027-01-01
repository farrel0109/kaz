import { type FormEvent, useState } from 'react'
import type { Client, SupplierRequest } from './api'
import { Field, Slip } from './Form'
import { readForm } from './formData'
import { useSend } from './useSend'

interface Props {
  client: Client
  request: SupplierRequest
  supplierName: string
  today: string
  onChanged: () => Promise<unknown>
}

/** Pemilik mencatat jawaban supplier. Jawabannya hanya bisa dicatat sekali. */
export function SupplierAnswer({ client, request, supplierName, today, onChanged }: Props) {
  const [answer, setAnswer] = useState<'agreed' | 'refused' | null>(null)
  const { isSending, error, setError, send } = useSend()
  const isHalf = request.type === 'PARTIAL_PAY_PO'

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const { text } = readForm(event.currentTarget)
    void send(async () => {
      try {
        if (answer === 'agreed') await client.supplierAgreed(request.actionId, text('date'))
        else await client.supplierRefused(request.actionId)
      } finally {
        // Jika ditolak, mungkin sudah dicatat lewat tab lain.
        await onChanged()
      }
    })
  }

  const open = (next: typeof answer) => {
    setError(null)
    setAnswer(next)
  }

  if (answer === null)
    return (
      <div className="buttons" role="group" aria-label={`Jawaban ${supplierName}`}>
        <button type="button" className="button" onClick={() => open('agreed')}>
          Supplier setuju
        </button>
        <button type="button" className="button button-reject" onClick={() => open('refused')}>
          Supplier menolak
        </button>
      </div>
    )

  const shared = { isSending, error, onSubmit: save, onCancel: () => open(null) }
  return answer === 'agreed' ? (
    <Slip title={isHalf ? `${supplierName} setuju dibayar separuh` : `${supplierName} setuju pembayaran mundur`} save="Simpan kesepakatan" {...shared}>
      <Field
        label={isHalf ? 'Sisanya dibayar tanggal' : 'PO dibayar tanggal'}
        hint={`${isHalf ? 'Separuh pertama tetap pada tanggal semula. ' : ''}Tanggal ini menjadi jadwal PO dan dihitung pasti, juga untuk target berikutnya.`}
      >
        {(fieldId, hintId) => (
          <input
            id={fieldId}
            aria-describedby={hintId}
            name="date"
            type="date"
            min={today}
            defaultValue={request.date < today ? today : request.date}
            autoFocus
            required
          />
        )}
      </Field>
    </Slip>
  ) : (
    <Slip title={`${supplierName} menolak?`} save="Ya, supplier menolak" isDangerous {...shared}>
      <p>
        Aksi ini tidak dihitung lagi dan tidak diajukan ulang untuk target ini. Kas langsung diperiksa ulang. Tidak bisa dibatalkan.
      </p>
    </Slip>
  )
}
