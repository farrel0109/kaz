import { type FormEvent, useId, useState } from 'react'
import { type Client, messageOf, type PlanAction, type RuleProposal } from './api'
import { CustomerReply } from './CustomerReply'
import { actionDate, actionState, actionTitle, ruleText, shortDate, signedRupiah, whatsAppLink } from './format'
import { SupplierAnswer } from './SupplierAnswer'

interface Props {
  client: Client
  action: PlanAction
  today: string
  /** Tagihan atau PO-nya sudah dicatat dibayar, jadi uangnya sudah ada di kas nyata. */
  isPaid: boolean
  isLocked: boolean
  onChanged: () => Promise<unknown>
  onRunStarted: (runId: string) => void
}

export function ActionCard({ client, action, today, isPaid, isLocked, onChanged, onRunStarted }: Props) {
  const id = useId()
  const [isAsking, setIsAsking] = useState(false)
  const [isSending, setIsSending] = useState(false)
  const [proposal, setProposal] = useState<RuleProposal | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [hasJustApproved, setHasJustApproved] = useState(false)
  const isRejected = action.status === 'REJECTED'
  const isExecuted = action.status === 'EXECUTED'
  const isApproved = action.status === 'APPROVED'
  const isRefused = action.supplierAnswer === 'Refused'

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

  function reject(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const reason = String(new FormData(event.currentTarget).get('reason')).trim()
    if (!reason) return setError('Tulis alasannya dulu, supaya agen tahu apa yang harus dihindari.')
    void send(async () => {
      try {
        setProposal(await client.reject(action.id, reason))
        setIsAsking(false)
      } finally {
        // Penolakan bisa sudah tersimpan walaupun jawabannya gagal sampai.
        void onChanged()
      }
    })
  }

  const approve = (contentHash: string) =>
    void send(async () => {
      try {
        await client.approve(action.id, contentHash)
        setHasJustApproved(true)
      } finally {
        // Jika ditolak server, isi kartu mungkin sudah berubah dan harus dibaca lagi.
        await onChanged()
      }
    })

  function confirmRule(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!proposal) return
    const validUntil = String(new FormData(event.currentTarget).get('validUntil'))
    void send(async () => {
      const { runId } = await client.confirmRule(action.id, {
        ruleType: proposal.ruleType,
        reason: proposal.reason,
        validUntil,
      })
      setProposal(null)
      onRunStarted(runId)
    })
  }

  const skipRule = () =>
    void send(async () => {
      const { runId } = await client.startRun()
      setProposal(null)
      onRunStarted(runId)
    })

  return (
    <li className={isRejected ? 'action is-rejected' : 'action'}>
      <div className="action-head">
        <h3 id={`${id}-title`}>{actionTitle(action)}</h3>
        <p className="amount">{signedRupiah(isPaid ? 0 : action.cashImpact)}</p>
      </div>

      <ul className="facts">
        <li className={!isPaid && !action.supplierAnswer && action.certainty === 'Uncertain' ? 'tag tag-uncertain' : 'tag'}>
          {isPaid ? 'Sudah dibayar' : actionState(action)}
        </li>
        {action.isOptional && !isPaid && <li className="tag tag-optional">Opsional</li>}
        <li>{isPaid ? 'Sudah tercatat di kas nyata' : actionDate(action)}</li>
        {action.supplierAnswer === 'Agreed' && !isPaid && <li>Sudah masuk jadwal PO</li>}
        {action.stockDaysLeft !== null && !action.stockWarning && <li>Sisa stok {action.stockDaysLeft} hari</li>}
      </ul>
      {action.stockWarning && !isRejected && !isRefused && !isPaid && <p className="stock-warning">{action.stockWarning}</p>}
      {action.reason && !isPaid && <p className="reason">{action.reason}</p>}

      {action.message && !isRejected && (
        <details className="message">
          <summary>{isExecuted ? 'Pesan di kotak uji' : 'Baca draf pesan'}</summary>
          <p>{action.message}</p>
        </details>
      )}

      {isExecuted && <p className="state state-yes decide">Sudah dijalankan</p>}
      {isExecuted && !isPaid && (
        <div className="follow-up">
          {!action.supplierAnswer && action.message && (
            <a
              className="button"
              href={whatsAppLink(action.message)}
              target="_blank"
              rel="noopener noreferrer"
              aria-label={`Buka di WhatsApp, ${actionTitle(action)} (tab baru)`}
            >
              Buka di WhatsApp
            </a>
          )}
          {action.type === 'COLLECT_INVOICE' && (
            <CustomerReply
              client={client}
              action={action}
              today={today}
              isLocked={isLocked}
              onChanged={onChanged}
              onRunStarted={onRunStarted}
            />
          )}
          {!action.supplierAnswer && action.type !== 'COLLECT_INVOICE' && (
            <SupplierAnswer
              client={client}
              request={{ actionId: action.id, type: action.type, date: action.date }}
              supplierName={action.targetName}
              today={today}
              onChanged={onChanged}
            />
          )}
        </div>
      )}

      {isRejected && <p className="state state-no decide">Ditolak</p>}
      {!isRejected && !isExecuted && (isApproved || !isAsking) && (
        <div className="buttons decide">
          {isApproved && (
            <p className="state state-yes" tabIndex={-1} ref={hasJustApproved ? focusOnMount : undefined}>
              Disetujui
            </p>
          )}
          {!isAsking && (
            <button
              type="button"
              className="button button-reject"
              aria-describedby={`${id}-title`}
              disabled={isLocked || isSending}
              onClick={() => setIsAsking(true)}
            >
              Tolak
            </button>
          )}
          {!isAsking && action.status === 'PENDING' && action.contentHash && (
            <button
              type="button"
              className="button button-main"
              aria-describedby={`${id}-title`}
              disabled={isLocked || isSending}
              onClick={() => approve(action.contentHash!)}
            >
              {isSending ? 'Menyimpan…' : 'Setuju'}
            </button>
          )}
        </div>
      )}

      {!isRejected && !isExecuted && isAsking && (
        <form className="slip" onSubmit={reject}>
          <div className="field">
            <label htmlFor={`${id}-reason`}>Kenapa aksi ini ditolak?</label>
            <textarea
              id={`${id}-reason`}
              name="reason"
              rows={2}
              maxLength={500}
              placeholder="Misalnya: pelanggan lama, jangan ditagih dulu"
              readOnly={isSending}
              autoFocus
            />
          </div>
          <div className="buttons">
            <button type="submit" className="button button-reject" disabled={isSending || isLocked}>
              {isSending ? 'Menyimpan penolakan…' : 'Tolak aksi ini'}
            </button>
            <button type="button" className="button button-plain" disabled={isSending} onClick={() => setIsAsking(false)}>
              Batal
            </button>
          </div>
        </form>
      )}

      {proposal && (
        <form className="slip" onSubmit={confirmRule} aria-labelledby={`${id}-rule`}>
          <h4 id={`${id}-rule`} tabIndex={-1} ref={focusOnMount}>
            Usulan aturan: {ruleText(proposal.ruleType, action.targetName)} sampai {shortDate(proposal.validUntil, true)}
          </h4>
          <p>
            Alasan Anda: {proposal.reason}
            {!proposal.fromLlm && ' (Layanan AI tidak menjawab, jadi ini usulan bawaan.)'}
          </p>
          <div className="field">
            <label htmlFor={`${id}-until`}>Berlaku sampai</label>
            <input id={`${id}-until`} name="validUntil" type="date" min={today} defaultValue={proposal.validUntil} required />
          </div>
          <div className="buttons">
            <button type="submit" className="button button-main" disabled={isSending || isLocked}>
              Simpan aturan dan susun rencana baru
            </button>
            <button type="button" className="button button-plain" disabled={isSending || isLocked} onClick={skipRule}>
              Susun rencana baru tanpa aturan
            </button>
          </div>
        </form>
      )}

      <p className="notice" role="alert" hidden={!error}>
        {error}
      </p>
    </li>
  )
}

/** Tombol atau formulir hilang setelah dikirim, jadi fokus keyboard dipindahkan ke hasilnya. */
const focusOnMount = (element: HTMLElement | null) => element?.focus()
