import { useEffect, useRef } from 'react'

interface Props {
  isDemo: boolean
  onLeave: () => void
  onClose: () => void
}

/** Di HP tombol Keluar bersebelahan dengan menu lain, jadi sesi baru ditutup setelah pemilik memastikan. */
export function LeaveDialog({ isDemo, onLeave, onClose }: Props) {
  const dialogRef = useRef<HTMLDialogElement>(null)
  const stayRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    dialogRef.current?.showModal()
    stayRef.current?.focus()
  }, [])

  // Saat ditutup lewat close(), browser mengembalikan fokus ke tombol Keluar. Tombol Escape juga berakhir di sini.
  return (
    <dialog ref={dialogRef} className="slip leave-dialog" aria-labelledby="leave-title" aria-describedby="leave-text" onClose={onClose}>
      <h2 id="leave-title">{isDemo ? 'Keluar dari demo?' : 'Keluar dari usaha ini?'}</h2>
      <p id="leave-text">
        {isDemo
          ? 'Rencana dan catatan di demo ini tidak bisa dibuka lagi. Demo berikutnya mulai dari awal.'
          : 'Untuk masuk lagi, Anda perlu kode akses. Pastikan kodenya sudah disimpan, karena tidak bisa dipulihkan.'}
      </p>
      <div className="buttons">
        <button type="button" className="button button-reject" onClick={onLeave}>
          Ya, keluar
        </button>
        <button type="button" className="button button-plain" ref={stayRef} onClick={() => dialogRef.current?.close()}>
          Batal
        </button>
      </div>
    </dialog>
  )
}
