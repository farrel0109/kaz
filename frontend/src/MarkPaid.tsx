import { useId, useState } from 'react'
import { useSend } from './useSend'

interface Props {
  isPaid: boolean
  isLocked: boolean
  name: string
  question: string
  effect: string
  onPay: () => Promise<unknown>
  onChanged: () => Promise<unknown>
}

/** Mencatat pembayaran setelah konfirmasi pemilik. Server menolak permintaan kedua untuk tagihan yang sama. */
export function MarkPaid({ isPaid, isLocked, name, question, effect, onPay, onChanged }: Props) {
  const id = useId()
  const [isAsking, setIsAsking] = useState(false)
  const [hasJustPaid, setHasJustPaid] = useState(false)
  const { isSending, error, send } = useSend()

  const pay = () =>
    void send(async () => {
      try {
        await onPay()
        setHasJustPaid(true)
        setIsAsking(false)
      } finally {
        // Jika ditolak, mungkin sudah dicatat lewat tab lain.
        await onChanged()
      }
    })

  if (isPaid)
    return (
      <p className="state state-yes decide" tabIndex={-1} ref={hasJustPaid ? focusOnMount : undefined}>
        Lunas
      </p>
    )

  return (
    <>
      {isAsking ? (
        <div className="slip" role="group" aria-labelledby={`${id}-question`}>
          <h5 id={`${id}-question`} tabIndex={-1} ref={focusOnMount}>
            {question}
          </h5>
          <p>{effect}</p>
          <div className="buttons">
            <button type="button" className="button button-main" disabled={isSending || isLocked} onClick={pay}>
              {isSending ? 'Mencatat…' : 'Ya, sudah dibayar'}
            </button>
            <button type="button" className="button button-plain" disabled={isSending} onClick={() => setIsAsking(false)}>
              Batal
            </button>
          </div>
        </div>
      ) : (
        <div className="buttons decide">
          <button
            type="button"
            className="button"
            aria-label={`Sudah dibayar, ${name}`}
            disabled={isLocked}
            onClick={() => setIsAsking(true)}
          >
            Sudah dibayar
          </button>
        </div>
      )}
      <p className="notice" role="alert" hidden={!error}>
        {error}
      </p>
    </>
  )
}

/** Tombolnya hilang setelah ditekan, jadi fokus keyboard dipindahkan ke penggantinya. */
const focusOnMount = (element: HTMLElement | null) => element?.focus()
