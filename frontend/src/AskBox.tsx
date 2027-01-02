import { type FormEvent, useEffect, useId, useRef, useState } from 'react'
import { ApiError, type ChatAnswer, type Client, type Records } from './api'
import { Field, Slip } from './Form'
import { ruleText, shortDate, withMinus } from './format'
import type { PageId } from './pages'
import { useSend } from './useSend'

interface Props {
  client: Client
  records: Records
  today: string
  isDemo: boolean
  isRunning: boolean
  onChanged: () => Promise<unknown>
  onRunStarted: (runId: string) => void
  onOpenPage: (page: PageId) => void
}

const pageNames: Record<PageId, string> = { ringkasan: 'Ringkasan', kas: 'Kas harian', rencana: 'Rencana', catatan: 'Catatan usaha' }

/** Tanya KaZ. Jawabannya selalu ditampilkan sebagai teks biasa, jadi HTML dan tautan dari LLM tidak pernah menjadi elemen halaman. */
export function AskBox({ client, records, today, isDemo, isRunning, onChanged, onRunStarted, onOpenPage }: Props) {
  const id = useId()
  const [limits, setLimits] = useState<{ maxLength: number; remaining: number } | null>(null)
  const [text, setText] = useState('')
  const [asked, setAsked] = useState('')
  const [answer, setAnswer] = useState<ChatAnswer | null>(null)
  const [saved, setSaved] = useState<string | null>(null)
  const question = useSend()
  const rule = useSend()
  const answerRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    const abort = new AbortController()
    // Sisa jatah hanya keterangan. Server tetap memeriksa batasnya.
    client.getChatLimits(abort.signal).then(setLimits, () => {})
    return () => abort.abort()
  }, [client])

  const isUsedUp = limits?.remaining === 0
  const isLocked = isRunning || isUsedUp || question.isSending || rule.isSending

  function ask(next: string) {
    const clean = next.trim()
    if (!clean || isLocked) return
    setAsked(clean)
    setAnswer(null)
    setSaved(null)
    rule.setError(null)
    void question.send(async () => {
      try {
        const reply = await client.ask(clean)
        setAnswer(reply)
        setText('')
        setLimits((l) => l && { ...l, remaining: reply.remaining })
      } catch (reason) {
        // Pertanyaan yang gagal di layanan AI tetap memakai jatah, jadi sisanya dibaca ulang.
        if (reason instanceof ApiError && reason.status >= 429) void client.getChatLimits().then(setLimits, () => {})
        throw reason
      }
    })
  }

  function saveRule(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!answer?.rule) return
    const { partyId, ruleType } = answer.rule
    const validUntil = String(new FormData(event.currentTarget).get('validUntil'))
    void rule.send(async () => {
      const result = await client.saveRule({ partyId, ruleType, validUntil })
      setAnswer(null)
      setSaved(result.message)
      await onChanged()
      if (result.runId) onRunStarted(result.runId)
      else answerRef.current?.focus()
    })
  }

  return (
    <section className="panel ask" aria-labelledby={`${id}-title`}>
      <div>
        <h2 id={`${id}-title`}>Tanya KaZ</h2>
        <p className="small measure">Setiap pertanyaan berdiri sendiri, karena riwayatnya tidak disimpan. Tanya KaZ tidak bisa mengubah data.</p>
      </div>

      <ul className="examples" aria-label="Contoh pertanyaan">
        {examples(records).map((example) => (
          <li key={example}>
            <button type="button" className="button" disabled={isLocked} onClick={() => ask(example)}>
              {example}
            </button>
          </li>
        ))}
      </ul>

      <form
        className="slip"
        onSubmit={(event) => {
          event.preventDefault()
          ask(text)
        }}
      >
        <label htmlFor={`${id}-text`}>Pertanyaan tentang kas, tagihan, atau PO</label>
        <div className="ask-line">
          <input
            id={`${id}-text`}
            value={text}
            maxLength={limits?.maxLength}
            autoComplete="off"
            required
            disabled={isRunning || isUsedUp}
            aria-describedby={`${id}-state`}
            onChange={(event) => setText(event.target.value)}
          />
          <button type="submit" className="button button-main" disabled={isLocked}>
            Tanya
          </button>
        </div>
        <p id={`${id}-state`} className="small">
          {isRunning
            ? 'Agen sedang menyusun rencana. Tanya KaZ bisa dipakai lagi setelah selesai.'
            : limits &&
              (isUsedUp
                ? `Jatah pertanyaan ${isDemo ? 'sesi demo ini' : 'hari ini'} sudah habis.`
                : `Sisa ${limits.remaining} pertanyaan ${isDemo ? 'di sesi demo ini' : 'hari ini'}.`)}
        </p>
      </form>

      <div className="answer" role="status" tabIndex={-1} ref={answerRef}>
        {question.isSending && <p className="working">Membaca catatan usaha</p>}
        {saved && <p>{saved}</p>}
        {answer && (
          <>
            <p className="small asked">{asked}</p>
            <p className="measure">{withMinus(answer.text)}</p>
            {answer.kind === 'Summary' && (
              <p className="small">Jawaban AI tidak lolos pemeriksaan, jadi ini ringkasan langsung dari catatan Anda.</p>
            )}
            {(answer.sources.length > 0 || answer.isSimulation) && (
              <p className="small">
                {answer.sources.length > 0 && `Alat yang dipakai: ${answer.sources.join(', ')}.`}
                {answer.isSimulation && ' Hanya simulasi, data Anda tidak berubah.'}
              </p>
            )}
          </>
        )}
      </div>

      {answer?.page && answer.page !== 'ringkasan' && (
        <button type="button" className="button" onClick={() => onOpenPage(answer.page!)}>
          Buka {pageNames[answer.page]}
        </button>
      )}

      {answer?.rule && (
        <Slip
          title={`Usulan aturan: ${ruleText(answer.rule.ruleType, answer.rule.partyName)} sampai ${shortDate(answer.rule.validUntil, true)}`}
          heading="h4"
          save="Simpan aturan"
          isSending={rule.isSending}
          error={rule.error}
          onSubmit={saveRule}
          onCancel={() => setAnswer(null)}
        >
          <Field label="Berlaku sampai" hint="Jika target jadi tidak tercapai, agen menyusun rencana baru.">
            {(fieldId, hintId) => (
              <input id={fieldId} aria-describedby={hintId} name="validUntil" type="date" min={today} defaultValue={answer.rule!.validUntil} required />
            )}
          </Field>
        </Slip>
      )}

      <p className="notice" role="alert" hidden={!question.error}>
        {question.error}
      </p>
    </section>
  )
}

/** Satu contoh untuk setiap kemampuan: membaca, simulasi, dan usulan aturan. Namanya diambil dari catatan usaha ini. */
function examples({ invoices, purchaseOrders }: Records) {
  const customer = invoices.find((i) => i.status === 'Open')?.customerName
  const supplier = purchaseOrders.find((p) => p.status === 'Open')?.supplierName
  return [
    'Apakah kas cukup pada tanggal target?',
    customer ? `Bagaimana kalau ${customer} tidak jadi membayar?` : 'Bagaimana kalau ada uang keluar 1 juta besok?',
    customer ? `Jangan tagih ${customer} sampai akhir bulan` : supplier ? `Jangan tunda PO ${supplier}` : 'PO mana yang dibayar lebih dulu?',
  ]
}
