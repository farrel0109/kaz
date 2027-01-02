import { type FormEvent, useId, useRef, useState } from 'react'
import { type Client, messageOf, type PlanAction, type ReplyProposal } from './api'
import { shortDate } from './format'

interface Props {
  client: Client
  action: PlanAction
  today: string
  isLocked: boolean
  onChanged: () => Promise<unknown>
  onRunStarted: (runId: string) => void
}

/** Balasan ditempel pemilik. Tanggal dari agen hanya usulan sampai pemilik menyimpannya. */
export function CustomerReply({ client, action, today, isLocked, onChanged, onRunStarted }: Props) {
  const id = useId()
  const [step, setStep] = useState<'closed' | 'writing' | ReplyProposal>('closed')
  const [isSending, setIsSending] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [saved, setSaved] = useState<string | null>(null)
  const savedRef = useRef<HTMLParagraphElement>(null)

  async function send(work: () => Promise<void>) {
    setIsSending(true)
    setError(null)
    try {
      await work()
    } catch (reason) {
      setError(messageOf(reason))
    } finally {
      setIsSending(false)
    }
  }

  function read(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const text = String(new FormData(event.currentTarget).get('reply')).trim()
    if (!text) return setError('Tempel dulu isi balasannya.')
    void send(async () => setStep(await client.readReply(action.id, text)))
  }

  function confirm(event: FormEvent<HTMLFormElement>, proposal: ReplyProposal) {
    event.preventDefault()
    const promisedDate = String(new FormData(event.currentTarget).get('promisedDate'))
    void send(async () => {
      const { runId, message } = await client.confirmPromise(proposal.id, promisedDate)
      setStep('closed')
      setSaved(`Janji ${shortDate(promisedDate, true)} tersimpan. ${message ?? 'Target tidak lagi tercapai, jadi agen menyusun rencana lanjutan.'}`)
      await onChanged()
      if (runId) onRunStarted(runId)
      else savedRef.current?.focus()
    })
  }

  return (
    <>
      <p role="status" tabIndex={-1} ref={savedRef} hidden={!saved}>
        {saved}
      </p>

      {step === 'closed' && (
        <div className="buttons">
          <button
            type="button"
            className="button"
            aria-label={`Catat balasan ${action.targetName}`}
            disabled={isLocked}
            onClick={() => {
              setSaved(null)
              setStep('writing')
            }}
          >
            Catat balasan
          </button>
        </div>
      )}

      {step === 'writing' && (
        <form className="slip" onSubmit={read}>
          <div className="field">
            <label htmlFor={`${id}-reply`}>Apa balasan {action.targetName}?</label>
            <textarea
              id={`${id}-reply`}
              name="reply"
              rows={3}
              maxLength={1000}
              placeholder="Tempel balasannya di sini, misalnya: baru bisa tanggal 28"
              readOnly={isSending}
              autoFocus
            />
          </div>
          <div className="buttons">
            <button type="submit" className="button button-main" disabled={isSending || isLocked}>
              {isSending ? 'Membaca balasan…' : 'Baca balasan'}
            </button>
            <button type="button" className="button button-plain" disabled={isSending} onClick={() => setStep('closed')}>
              Batal
            </button>
          </div>
        </form>
      )}

      {typeof step === 'object' && (
        <form className="slip" onSubmit={(event) => confirm(event, step)} aria-labelledby={`${id}-promise`}>
          <h4 id={`${id}-promise`} tabIndex={-1} ref={focusOnMount}>
            {step.promisedDate
              ? `${action.targetName} berjanji membayar ${shortDate(step.promisedDate, true)}`
              : 'Tanggal janji belum ditemukan'}
          </h4>
          <p>
            {step.promisedDate
              ? 'Periksa tanggalnya. Kas baru dihitung ulang setelah Anda menyimpan.'
              : step.fromLlm
                ? 'Balasan ini tidak menyebut waktu bayar yang jelas. Isi tanggalnya jika Anda sudah tahu.'
                : 'Agen tidak bisa membaca tanggalnya. Isi sendiri tanggal janjinya.'}
          </p>
          <div className="field">
            <label htmlFor={`${id}-date`}>Tanggal janji bayar</label>
            <input id={`${id}-date`} name="promisedDate" type="date" min={today} defaultValue={step.promisedDate ?? ''} required />
          </div>
          <div className="buttons">
            <button type="submit" className="button button-main" disabled={isSending || isLocked}>
              {isSending ? 'Menyimpan…' : 'Simpan janji bayar'}
            </button>
            <button type="button" className="button button-plain" disabled={isSending} onClick={() => setStep('closed')}>
              Batal
            </button>
          </div>
        </form>
      )}

      <p className="notice" role="alert" hidden={!error}>
        {error}
      </p>
    </>
  )
}

const focusOnMount = (element: HTMLElement | null) => element?.focus()
