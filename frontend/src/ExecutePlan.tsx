import { useEffect, useRef, useState } from 'react'
import { type Client, messageOf, type Plan } from './api'

interface Props {
  client: Client
  plan: Plan
  isLocked: boolean
  onChanged: () => Promise<unknown>
}

/** Eksekusi ditahan sampai semua aksi disetujui. Pemeriksaan yang sebenarnya tetap di server.
    Baris progresnya menempel di bawah layar selama aksinya dibaca, supaya langkah berikutnya selalu terlihat. */
export function ExecutePlan({ client, plan, isLocked, onChanged }: Props) {
  const [isSending, setIsSending] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const titleRef = useRef<HTMLHeadingElement>(null)
  const total = plan.actions.length
  const approved = plan.actions.filter((a) => a.status === 'APPROVED').length
  const isExecuted = plan.status === 'Executed'

  // Setelah dijalankan, kabarnya pindah ke atas daftar aksi. Fokus dipindahkan setelah posisinya berubah.
  const hasJustRun = useRef(false)
  useEffect(() => {
    if (isExecuted && hasJustRun.current) titleRef.current?.focus()
  }, [isExecuted])

  async function execute() {
    setIsSending(true)
    setError(null)
    try {
      await client.execute(plan.id)
      hasJustRun.current = true
    } catch (reason) {
      setError(messageOf(reason))
    } finally {
      // Server bisa membatalkan persetujuan jika datanya berubah, jadi kartunya selalu dibaca lagi.
      await onChanged()
      setIsSending(false)
    }
  }

  const failure = (
    <p className="notice" role="alert" hidden={!error}>
      {error}
    </p>
  )

  if (isExecuted)
    return (
      <div className="executed">
        <h3 tabIndex={-1} ref={titleRef}>
          {total} pesan siap di kotak uji
        </h3>
        <p className="measure">
          KaZ tidak mengirim pesan. Buka pesannya di WhatsApp, lalu pilih penerima dan kirim sendiri. Jika pelanggan membalas, catat di
          kartunya. Kas nyata baru berubah setelah Anda menekan "Sudah dibayar" di Catatan usaha.
        </p>
        {failure}
      </div>
    )

  return (
    <>
      <div className={approved === total ? 'execute-bar is-ready' : 'execute-bar'}>
        <div className="progress" aria-hidden="true">
          {plan.actions.map((action) => (
            <i key={action.id} className={action.status === 'APPROVED' ? 'is-done' : undefined} />
          ))}
        </div>
        <div>
          <h3>
            {approved} dari {total} aksi disetujui
          </h3>
          <p className="small">{approved < total ? `Setujui ${total - approved} aksi lagi untuk menjalankan.` : 'Rencana siap dijalankan.'}</p>
        </div>
        <button
          type="button"
          className="button button-main"
          disabled={isLocked || isSending || approved < total}
          onClick={() => void execute()}
        >
          {isSending ? 'Menjalankan…' : 'Jalankan rencana'}
        </button>
        {failure}
      </div>
      <p className="small measure">
        Pesan hanya disimpan di kotak uji KaZ. Setelah itu Anda bisa membukanya di WhatsApp dan mengirimnya sendiri.
      </p>
    </>
  )
}
