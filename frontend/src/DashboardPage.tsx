import { useCallback, useEffect, useRef, useState } from 'react'
import { ActionCard } from './ActionCard'
import { type AgentRun, type CashSummary, type Client, type Dashboard, messageOf, type Plan, type PlanAction, type Records } from './api'
import { ExecutePlan } from './ExecutePlan'
import { rupiah, shortDate, withMinus } from './format'
import { RecordBook } from './RecordBook'
import { RunLog } from './RunLog'

interface Props {
  client: Client
  onLeave: () => void
}

export function DashboardPage({ client, onLeave }: Props) {
  const [data, setData] = useState<Dashboard | null>(null)
  const [records, setRecords] = useState<Records | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [run, setRun] = useState<{ id: string; isLive: boolean } | null>(null)
  const [isRunning, setIsRunning] = useState(false)
  const [failure, setFailure] = useState<{ message: string; canRetry: boolean } | null>(null)
  const resultRef = useRef<HTMLHeadingElement>(null)
  const logRef = useRef<HTMLHeadingElement>(null)

  const load = useCallback(
    async (signal?: AbortSignal) => {
      try {
        const [next, nextRecords] = await Promise.all([client.getDashboard(signal), client.getRecords(signal)])
        setError(null)
        setData(next)
        setRecords(nextRecords)
        return next
      } catch (reason) {
        if (!signal?.aborted) setError(messageOf(reason))
        return null
      }
    },
    [client],
  )

  const resume = useCallback((dashboard: Dashboard | null) => {
    if (!dashboard?.latestRun) return
    const isLive = dashboard.latestRun.status === 'Running'
    setRun({ id: dashboard.latestRun.id, isLive })
    setIsRunning(isLive)
  }, [])

  useEffect(() => {
    const abort = new AbortController()
    // oxlint-disable-next-line react/set-state-in-effect -- state baru diisi setelah server menjawab.
    void load(abort.signal).then((dashboard) => {
      if (!abort.signal.aborted) resume(dashboard)
    })
    return () => abort.abort()
  }, [load, resume])

  function follow(runId: string) {
    setFailure(null)
    setRun({ id: runId, isLive: true })
    setIsRunning(true)
    // Tombol yang memulai run bisa berada jauh dari log, terutama di layar kecil.
    logRef.current?.focus()
  }

  async function start() {
    setFailure(null)
    setIsRunning(true)
    try {
      follow((await client.startRun()).runId)
    } catch (reason) {
      setIsRunning(false)
      setFailure({ message: messageOf(reason), canRetry: true })
    }
  }

  async function finish(finished: AgentRun) {
    if (finished.message) setFailure({ message: finished.message, canRetry: finished.canRetry })
    if (!run?.isLive) return
    await load()
    setIsRunning(false)
    if (!finished.message) resultRef.current?.focus()
  }

  if (!data || !records) {
    return (
      <main className="page-state">
        {error ? (
          <>
            <h1>Halaman belum bisa dibuka</h1>
            <p role="alert">{error}</p>
            <button type="button" className="button button-main" onClick={() => void load().then(resume)}>
              Coba lagi
            </button>
          </>
        ) : (
          <p role="status">Membuka catatan kas…</p>
        )}
      </main>
    )
  }

  const { goal } = data
  const plan = data.plans.at(0)
  // Data yang ditambah atau dibayar pemilik bisa membuat rencana lama tidak bisa dihitung lagi, atau target mustahil menjadi mungkin.
  const isOutdated = plan !== undefined && (plan.cash === null || (plan.status === 'Infeasible' && plan.cash.status === 'Enough'))
  const paidIds = new Set([...records.invoices, ...records.purchaseOrders].filter((r) => r.status === 'Paid').map((r) => r.id))
  const targetDate = shortDate(goal.targetDate, true)
  const isOnTrack = plan?.status === 'Executed' && plan.cash?.status === 'Enough'
  const cashBefore = plan?.cashBefore ?? data.withoutAction.atTarget
  const earlierPlans = data.plans.slice(1).filter((p) => p.status === 'Executed')
  const card = (action: PlanAction) => (
    <ActionCard
      key={action.id}
      client={client}
      action={action}
      today={data.today}
      isPaid={paidIds.has(action.targetId)}
      isLocked={isRunning || (isOutdated && plan.status === 'Proposed')}
      onChanged={load}
      onRunStarted={follow}
    />
  )

  return (
    <>
      <header className="top">
        <p className="brand">KaZ</p>
        <p>{data.businessName}, data fiktif</p>
        <button type="button" className="button button-plain" onClick={onLeave}>
          Keluar
        </button>
      </header>

      <main className="desk">
        <article className="sheet">
          <header className="sheet-head">
            <h1>{goal.description}</h1>
            <dl>
              <div>
                <dt>Tanggal target</dt>
                <dd>{targetDate}</dd>
              </div>
              <div>
                <dt>Batas minimum kas</dt>
                <dd>{rupiah(goal.minimumCash)}</dd>
              </div>
            </dl>
          </header>

          <Result data={data} plan={isOutdated ? undefined : plan} headingRef={resultRef} />
        </article>

        <aside className="copy" aria-labelledby="log-title">
          <h2 id="log-title" tabIndex={-1} ref={logRef}>
            Langkah agen
          </h2>
          {!run && !isRunning && <p>Agen membaca piutang, PO, dan aturan Anda, lalu mencoba beberapa cara. Langkahnya muncul di sini.</p>}
          {run && (
            <RunLog
              key={run.id}
              client={client}
              runId={run.id}
              isLive={run.isLive}
              onFinished={(finished) => void finish(finished)}
              onLost={(message) => {
                setIsRunning(false)
                setFailure({ message, canRetry: true })
              }}
            />
          )}
          {failure && !isRunning && (
            <div className="notice" role="alert">
              <h3>Rencana belum jadi</h3>
              <p>{failure.message}</p>
            </div>
          )}
          {error && (
            <p className="notice" role="alert">
              {error}
            </p>
          )}
          {isOutdated && !isRunning && (
            <p className="notice" role="status">
              Data berubah sejak rencana versi {plan.version} dibuat, jadi rencana itu tidak berlaku lagi. Susun ulang rencana.
            </p>
          )}
          {!isOnTrack && (
            <button
              type="button"
              className={plan && !failure && !isOutdated ? 'button' : 'button button-main'}
              onClick={() => void start()}
              disabled={isRunning || failure?.canRetry === false}
            >
              {startLabel(isRunning, failure !== null, plan)}
            </button>
          )}
        </aside>

        {plan && plan.actions.length > 0 && (
          <section className="sheet sheet-actions" aria-labelledby="actions-title">
            <h2 id="actions-title">Aksi di rencana versi {plan.version}</h2>
            <p className="ledger-line">
              <span>
                Kas {shortDate(goal.targetDate)} {plan.cashBefore === null ? 'tanpa tindakan' : 'dengan aksi yang sudah dijalankan'}
              </span>
              <span className={cashBefore >= goal.minimumCash ? 'amount' : 'amount is-short'}>{rupiah(cashBefore)}</span>
            </p>
            <ul className="actions">{plan.actions.map(card)}</ul>
            {plan.cash && (
              <p className="ledger-line ledger-total">
                <span>Jumlah kas {shortDate(goal.targetDate)}</span>
                <span className={plan.cash.status === 'Enough' ? 'amount' : 'amount is-short'}>
                  {rupiah(plan.cash.atTarget)}
                </span>
              </p>
            )}
            {plan.actions.some((a) => a.isOptional) && (
              <p className="small">Opsional: target tetap tercapai tanpa aksi itu, selama aksi lain berjalan.</p>
            )}
            {!isOutdated && (plan.status === 'Proposed' || plan.status === 'Executed') && (
              <ExecutePlan key={plan.id} client={client} plan={plan} isLocked={isRunning} onChanged={load} />
            )}
          </section>
        )}

        {earlierPlans.map((earlier) => (
          <section key={earlier.id} className="sheet sheet-actions" aria-labelledby={`sent-${earlier.id}`}>
            <h2 id={`sent-${earlier.id}`}>Aksi yang sudah dijalankan dari rencana versi {earlier.version}</h2>
            <ul className="actions">{earlier.actions.map(card)}</ul>
          </section>
        ))}

        <RecordBook
          client={client}
          records={records}
          today={data.today}
          isLocked={isRunning}
          onChanged={async () => {
            // Kegagalan lama belum tentu berlaku untuk data yang baru.
            setFailure(null)
            await load()
          }}
        />
      </main>
    </>
  )
}

function startLabel(isRunning: boolean, hasFailed: boolean, plan: Plan | undefined) {
  if (isRunning) return 'Agen sedang bekerja…'
  if (hasFailed) return 'Coba lagi'
  if (!plan) return 'Susun rencana'
  if (plan.status === 'Executed') return 'Susun rencana lanjutan'
  return plan.status === 'Rejected' ? 'Susun rencana baru' : 'Susun ulang rencana'
}

function resultTitle(plan: Plan | undefined, date: string) {
  if (!plan?.cash) return `Kas ${date} tanpa tindakan`
  if (plan.status === 'Infeasible') return `Kas terbaik yang mungkin pada ${date}`
  if (plan.status === 'Rejected') return `Kas ${date} tanpa aksi yang Anda tolak`
  return `Kas ${date} dengan rencana versi ${plan.version}`
}

interface ResultProps {
  data: Dashboard
  plan: Plan | undefined
  headingRef: React.RefObject<HTMLHeadingElement | null>
}

function Result({ data, plan, headingRef }: ResultProps) {
  const cash: CashSummary = plan?.cash ?? data.withoutAction
  const isEnough = cash.status === 'Enough'
  const isInfeasible = plan?.status === 'Infeasible'
  return (
    <section className="result" aria-labelledby="result-title">
      <div className="result-main">
        <h2 id="result-title" tabIndex={-1} ref={headingRef}>
          {resultTitle(plan, shortDate(data.goal.targetDate, true))}
        </h2>
        <p className={isEnough ? 'big-number' : 'big-number is-short'}>{rupiah(cash.atTarget)}</p>
        <p className="status-text">{withMinus(cash.statusText)}</p>
        {isInfeasible && (
          <p>
            Rencana ini tidak punya aksi untuk diputuskan. Pertimbangkan tanggal target lain, batas minimum yang lebih rendah, atau
            tambahan dana.
          </p>
        )}
      </div>

      <dl className="result-side">
        <div>
          <dt>Kas hari ini, {shortDate(data.today)}</dt>
          <dd>{rupiah(data.currentCash)}</dd>
        </div>
        {plan?.cash && (
          <div>
            <dt>Tanpa tindakan, {shortDate(data.goal.targetDate)}</dt>
            <dd className={data.withoutAction.status === 'Enough' ? undefined : 'is-short'}>
              {rupiah(data.withoutAction.atTarget)}
            </dd>
          </div>
        )}
      </dl>

      {plan && (
        <ul className="warnings" aria-label="Peringatan">
          <li className={cash.isLowestAfterTargetBelowMinimum ? 'is-short' : undefined}>
            {cash.isLowestAfterTargetBelowMinimum ? 'Setelah target, kas turun sampai ' : 'Titik terendah setelah target '}
            {rupiah(cash.lowestAfterTarget)} pada {shortDate(cash.lowestAfterTargetDate)}.
          </li>
          {cash.warnings.map((warning) => (
            <li key={warning}>{withMinus(warning)}</li>
          ))}
        </ul>
      )}
    </section>
  )
}
