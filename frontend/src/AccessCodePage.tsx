import { useEffect, useState } from 'react'
import { loginWithCode } from './api'
import { useSend } from './useSend'

/** Kode hanya ditampilkan di sini. Server hanya menyimpan hash-nya, jadi kode yang hilang tidak bisa dikembalikan. */
export function AccessCodePage({ code, onOpen }: { code: string; onOpen: (token: string) => void }) {
  const [copied, setCopied] = useState<string | null>(null)
  const { isSending, error, send } = useSend()

  useEffect(() => {
    const warn = (event: BeforeUnloadEvent) => event.preventDefault()
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [])

  const copy = () =>
    navigator.clipboard.writeText(code).then(
      () => setCopied('Kode tersalin.'),
      () => setCopied('Browser tidak mengizinkan salin otomatis. Salin kodenya dengan tangan.'),
    )

  return (
    <main className="page-state">
      <h1 tabIndex={-1} ref={focusOnMount}>
        Simpan kode akses ini sekarang
      </h1>
      <p className="access-code">{code}</p>
      <p className="measure">
        Kode ini satu-satunya cara membuka usaha Anda lagi, dan hanya ditampilkan sekali. Jika hilang, kode dan datanya tidak bisa
        dikembalikan. Siapa pun yang tahu kode ini bisa membuka catatan Anda.
      </p>
      <div className="buttons">
        <button type="button" className="button" onClick={() => void copy()}>
          Salin kode
        </button>
        <button type="button" className="button button-main" disabled={isSending} onClick={() => void send(async () => onOpen(await loginWithCode(code)))}>
          {isSending ? 'Membuka…' : 'Sudah saya simpan, buka usaha saya'}
        </button>
      </div>
      <p role="status">{copied}</p>
      <p className="notice" role="alert" hidden={!error}>
        {error}
      </p>
    </main>
  )
}

const focusOnMount = (element: HTMLElement | null) => element?.focus()
