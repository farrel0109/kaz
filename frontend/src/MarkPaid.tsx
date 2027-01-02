import { type FormEvent, useId, useState } from 'react'
import { Amount } from './Form'
import { BAD_AMOUNT, readForm } from './formData'
import { parseRupiah, rupiah } from './format'
import { useSend } from './useSend'

interface Props {
  isPaid: boolean
  name: string
  question: string
  partialQuestion: string
  effect: string
  remaining: number
  onPay: (amount: number) => Promise<unknown>
  onChanged: () => Promise<unknown>
}

/** Mencatat pembayaran penuh atau sebagian setelah konfirmasi pemilik. Server menolak permintaan kedua untuk sisa yang sama. */
export function MarkPaid({ isPaid, name, question, partialQuestion, effect, remaining, onPay, onChanged }: Props) {
  const id = useId()
  const [step, setStep] = useState<'closed' | 'full' | 'partial'>('closed')
  const [saved, setSaved] = useState<string | null>(null)
  const { isSending, error, setError, send } = useSend()

  function open(next: typeof step) {
    setError(null)
    setSaved(null)
    setStep(next)
  }

  const pay = (amount: number) =>
    void send(async () => {
      try {
        await onPay(amount)
        setSaved(amount === remaining ? 'Lunas' : `${rupiah(amount)} tercatat.`)
        setStep('closed')
      } finally {
        // Jika ditolak, mungkin sudah dicatat lewat tab lain.
        await onChanged()
      }
    })

  function payPart(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const amount = parseRupiah(readForm(event.currentTarget).text('amount'))
    if (amount === null) return setError(BAD_AMOUNT)
    if (amount === 0 || amount > remaining) return setError(`Isi lebih dari Rp0 dan paling banyak sisanya, ${rupiah(remaining)}.`)
    pay(amount)
  }

  const cancel = (
    <button type="button" className="button button-plain" disabled={isSending} onClick={() => open('closed')}>
      Batal
    </button>
  )

  if (isPaid)
    return (
      <p className="state state-yes decide" tabIndex={-1} ref={saved ? focusOnMount : undefined}>
        Lunas
      </p>
    )

  return (
    <>
      {step === 'closed' && (
        <>
          {saved && (
            <p role="status" tabIndex={-1} ref={focusOnMount}>
              {saved}
            </p>
          )}
          <div className="buttons decide">
            <button type="button" className="button" aria-label={`Sudah dibayar, ${name}`} onClick={() => open('full')}>
              Sudah dibayar
            </button>
          </div>
        </>
      )}
      {step === 'full' && (
        <div className="slip" role="group" aria-labelledby={`${id}-question`}>
          <h4 id={`${id}-question`} tabIndex={-1} ref={focusOnMount}>
            {question}
          </h4>
          <p>{effect}</p>
          <div className="buttons">
            <button type="button" className="button button-main" disabled={isSending} onClick={() => pay(remaining)}>
              {isSending ? 'Mencatat…' : 'Ya, sudah dibayar'}
            </button>
            <button type="button" className="button" disabled={isSending} onClick={() => open('partial')}>
              Baru sebagian
            </button>
            {cancel}
          </div>
        </div>
      )}
      {step === 'partial' && (
        <form className="slip" onSubmit={payPart} aria-labelledby={`${id}-question`}>
          <h4 id={`${id}-question`} tabIndex={-1} ref={focusOnMount}>
            {partialQuestion}
          </h4>
          <p>{effect} Sisanya tetap dihitung.</p>
          <div className="fields">
            <Amount label="Yang dibayar (Rp)" hint={`Sisa sekarang ${rupiah(remaining)}.`} />
          </div>
          <div className="buttons">
            <button type="submit" className="button button-main" disabled={isSending}>
              {isSending ? 'Mencatat…' : 'Catat pembayaran'}
            </button>
            {cancel}
          </div>
        </form>
      )}
      <p className="notice" role="alert" hidden={!error}>
        {error}
      </p>
    </>
  )
}

/** Tombolnya hilang setelah ditekan, jadi fokus keyboard dipindahkan ke penggantinya. */
const focusOnMount = (element: HTMLElement | null) => element?.focus()
