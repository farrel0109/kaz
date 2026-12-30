import { useRef, useState } from 'react'
import { type Client, messageOf, type Plan } from './api'

interface Props {
  client: Client
  plan: Plan
  isLocked: boolean
  onChanged: () => Promise<unknown>
}

/** Eksekusi ditahan sampai semua aksi disetujui. Pemeriksaan yang sebenarnya tetap di server. */
export function ExecutePlan({ client, plan, isLocked, onChanged }: Props) {
  const [isSending, setIsSending] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const titleRef = useRef<HTMLHeadingElement>(null)
  const total = plan.actions.length
  const approved = plan.actions.filter((a) => a.status === 'APPROVED').length
  const isExecuted = plan.status === 'Executed'

  async function execute() {
    setIsSending(true)
    setError(null)
    try {
      await client.execute(plan.id)
      titleRef.current?.focus()
    } catch (reason) {
      setError(messageOf(reason))
    } finally {
      // Server bisa membatalkan persetujuan jika datanya berubah, jadi kartunya selalu dibaca lagi.
      await onChanged()
      setIsSending(false)
    }
  }

  return (
    <div className="execute">
      <h3 tabIndex={-1} ref={titleRef}>
        {isExecuted ? `${total} pesan masuk ke kotak uji` : `${approved} dari ${total} aksi disetujui`}
      </h3>
      <p>
        {isExecuted
          ? 'Kas belum berubah. Hasilnya menunggu pelanggan membayar dan supplier menyetujui. Jika pelanggan membalas, catat di kartunya.'
          : 'Pesan hanya disimpan di kotak uji KaZ, tidak ada email yang keluar.'}
      </p>
      {!isExecuted && (
        <button
          type="button"
          className="button button-main"
          disabled={isLocked || isSending || approved < total}
          onClick={() => void execute()}
        >
          {isSending ? 'Menjalankan…' : 'Jalankan rencana'}
        </button>
      )}
      <p className="notice" role="alert" hidden={!error}>
        {error}
      </p>
    </div>
  )
}
